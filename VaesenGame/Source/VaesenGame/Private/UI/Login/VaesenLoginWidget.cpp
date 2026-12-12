#include "UI/Login/VaesenLoginWidget.h"

#include "Components/Button.h"
#include "Components/EditableTextBox.h"
#include "Components/TextBlock.h"
#include "Core/VaesenSettings.h"
#include "Kismet/GameplayStatics.h"
#include "Misc/ConfigCacheIni.h"
#include "Online/VaesenApiSubsystem.h"
#include "Sound/SoundBase.h"
#include "UI/Login/VaesenLoginProgressWidget.h"
#include "UI/Login/VaesenTermsWidget.h"
#include "UI/Nexus/VaesenOrnateButton.h"
#include "UI/Loading/VaesenLoadingScreenSubsystem.h"

namespace VaesenLogin
{
	/** Kept in the per-user GameUserSettings.ini so restarts start with the username filled in. Never the password. */
	const TCHAR* ConfigSection = TEXT("Vaesen.Login");
	const TCHAR* LastUsernameKey = TEXT("LastUsername");

	/** Over the login screen. */
	constexpr int32 TermsZOrder = 10;
}

void UVaesenLoginWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();

	// Normally caught by the Widget Blueprint compiler; guards against a stale or broken Blueprint.
	if (!HasRequiredWidgets())
	{
		UE_LOG(LogVaesenApi, Warning, TEXT("%s needs UsernameTextBox, PasswordTextBox and LoginButton (or LoginOrnateButton) to log in."), *GetClass()->GetName());
		return;
	}

	if (LoginButton)
	{
		LoginButton->OnClicked.AddDynamic(this, &UVaesenLoginWidget::HandleLoginClicked);
	}
	if (LoginOrnateButton)
	{
		LoginOrnateButton->OnClicked.AddDynamic(this, &UVaesenLoginWidget::HandleLoginClicked);
	}
	PasswordTextBox->OnTextCommitted.AddDynamic(this, &UVaesenLoginWidget::HandlePasswordCommitted);
	if (LoginProgress)
	{
		LoginProgress->OnCancel.AddUObject(this, &UVaesenLoginWidget::HandleLoginCancelled);
	}
}

void UVaesenLoginWidget::NativeConstruct()
{
	Super::NativeConstruct();
	if (!HasRequiredWidgets())
	{
		return;
	}

	FString LastUsername;
	GConfig->GetString(VaesenLogin::ConfigSection, VaesenLogin::LastUsernameKey, LastUsername, GGameUserSettingsIni);
	UsernameTextBox->SetText(FText::FromString(LastUsername));
	UsernameTextBox->SetHintText(NSLOCTEXT("VaesenLogin", "EmailHint", "E-mail address"));
	PasswordTextBox->SetText(FText::GetEmpty());
	if (LoginProgress)
	{
		LoginProgress->SetVisibility(ESlateVisibility::Collapsed);
	}
	SetStatus(FText::GetEmpty());

	// Start typing where it's needed.
	if (LastUsername.IsEmpty())
	{
		UsernameTextBox->SetKeyboardFocus();
	}
	else
	{
		PasswordTextBox->SetKeyboardFocus();
	}
}

bool UVaesenLoginWidget::HasRequiredWidgets() const
{
	return UsernameTextBox && PasswordTextBox && (LoginButton || LoginOrnateButton);
}

void UVaesenLoginWidget::HandlePasswordCommitted(const FText& Text, ETextCommit::Type CommitMethod)
{
	if (CommitMethod == ETextCommit::OnEnter)
	{
		HandleLoginClicked();
	}
}

void UVaesenLoginWidget::HandleLoginClicked()
{
	UVaesenApiSubsystem* Api = GetGameInstance()->GetSubsystem<UVaesenApiSubsystem>();
	if (!Api || bLoggingIn || !HasRequiredWidgets())
	{
		return;
	}

	if (USoundBase* ClickSound = UVaesenSettings::Get()->LoginButtonSound.LoadSynchronous())
	{
		// Persist across the level change, or opening Character Select would cut the sound off.
		UGameplayStatics::SpawnSound2D(this, ClickSound, 1.f, 1.f, 0.f, nullptr, /*bPersistAcrossLevelTransition*/ true);
	}

	const FString Username = UsernameTextBox->GetText().ToString().TrimStartAndEnd();
	const FString Password = PasswordTextBox->GetText().ToString();

	bLoggingIn = true;
	SetFormEnabled(false);
	SetStatus(FText::GetEmpty());
	if (LoginProgress)
	{
		LoginProgress->SetMessage(FText::GetEmpty());
		LoginProgress->SetVisibility(ESlateVisibility::Visible);
	}

	const TWeakObjectPtr<UVaesenLoginWidget> WeakThis(this);
	Api->Login(Username, Password,
		[WeakThis](const FText& Message)
		{
			if (UVaesenLoginWidget* This = WeakThis.Get())
			{
				if (This->LoginProgress)
				{
					This->LoginProgress->SetMessage(Message);
				}
				else
				{
					This->SetStatus(Message);
				}
			}
		},
		[WeakThis, Username](bool bSuccess, const FString& Error)
		{
			UVaesenLoginWidget* This = WeakThis.Get();
			if (!This)
			{
				return;
			}

			if (bSuccess)
			{
				GConfig->SetString(VaesenLogin::ConfigSection, VaesenLogin::LastUsernameKey, *Username, GGameUserSettingsIni);
				GConfig->Flush(false, GGameUserSettingsIni);
				This->ContinueAfterLogin();
				return;
			}

			This->ShowLoginError(Error);
		});
}

void UVaesenLoginWidget::ShowLoginError(const FString& Error)
{
	// Keep the box up with the error; Cancel returns to the form.
	if (LoginProgress)
	{
		LoginProgress->SetMessage(FText::FromString(Error));
	}
	else
	{
		// Without the progress box there's no Cancel: show the error and give the form back.
		SetStatus(FText::FromString(Error));
		HandleLoginCancelled();
	}
}

void UVaesenLoginWidget::ContinueAfterLogin()
{
	UVaesenApiSubsystem* const Api = GetGameInstance()->GetSubsystem<UVaesenApiSubsystem>();
	if (!Api || !HasRequiredWidgets())
	{
		return;
	}

	bLoggingIn = true;
	SetFormEnabled(false);
	if (LoginProgress)
	{
		LoginProgress->SetMessage(NSLOCTEXT("VaesenLogin", "CheckingTerms", "Checking the terms..."));
		LoginProgress->SetVisibility(ESlateVisibility::Visible);
	}

	Api->GetPendingTerms([WeakThis = TWeakObjectPtr<UVaesenLoginWidget>(this)](bool bSuccess, const TArray<FVaesenPlayTerms>& Pending, const FString& Error)
	{
		UVaesenLoginWidget* const This = WeakThis.Get();
		if (!This || !This->bLoggingIn)
		{
			return; // Cancelled meanwhile.
		}

		if (!bSuccess)
		{
			This->ShowLoginError(Error);
		}
		else if (Pending.IsEmpty())
		{
			This->OpenCharacterSelect();
		}
		else
		{
			This->ShowTerms(Pending);
		}
	});
}

void UVaesenLoginWidget::ShowTerms(const TArray<FVaesenPlayTerms>& Terms)
{
	const TSubclassOf<UVaesenTermsWidget> TermsClass = UVaesenSettings::Get()->TermsWidget.LoadSynchronous();
	if (!TermsClass)
	{
		// The API won't let the player in without, so there is no point in going on.
		UE_LOG(LogVaesenApi, Error, TEXT("There are terms to accept, but no Terms Widget is set (Project Settings > Game > Vaesen)."));
		ShowLoginError(TEXT("There are new terms to accept, which this version of the game can't show. Update the game."));
		return;
	}

	if (LoginProgress)
	{
		LoginProgress->SetVisibility(ESlateVisibility::Collapsed);
	}

	CloseTerms();
	TermsWidget = CreateWidget<UVaesenTermsWidget>(GetOwningPlayer(), TermsClass);
	TermsWidget->OnAccepted.AddUObject(this, &UVaesenLoginWidget::HandleTermsAccepted);
	TermsWidget->OnDeclined.AddUObject(this, &UVaesenLoginWidget::HandleTermsDeclined);
	TermsWidget->AddToViewport(VaesenLogin::TermsZOrder);
	TermsWidget->SetTerms(Terms);
}

void UVaesenLoginWidget::HandleTermsAccepted()
{
	CloseTerms();
	OpenCharacterSelect();
}

void UVaesenLoginWidget::HandleTermsDeclined()
{
	CloseTerms();
	HandleLoginCancelled();
	SetStatus(NSLOCTEXT("VaesenLogin", "TermsDeclined", "You need to accept the terms to play."));
}

void UVaesenLoginWidget::CloseTerms()
{
	if (TermsWidget)
	{
		TermsWidget->RemoveFromParent();
		TermsWidget = nullptr;
	}
}

void UVaesenLoginWidget::OpenCharacterSelect()
{
	GetGameInstance()->GetSubsystem<UVaesenLoadingScreenSubsystem>()->TravelToMap(UVaesenSettings::Get()->CharacterSelectMap, /*bShowLoadingScreen*/ false);
}

void UVaesenLoginWidget::HandleLoginCancelled()
{
	// Logout rather than CancelLogin: the account may be in already, with the terms left to accept.
	if (UVaesenApiSubsystem* Api = GetGameInstance()->GetSubsystem<UVaesenApiSubsystem>())
	{
		Api->Logout();
	}

	bLoggingIn = false;
	if (LoginProgress)
	{
		LoginProgress->SetVisibility(ESlateVisibility::Collapsed);
	}
	SetFormEnabled(true);
	PasswordTextBox->SetKeyboardFocus();
}

void UVaesenLoginWidget::SetFormEnabled(bool bEnabled)
{
	UsernameTextBox->SetIsEnabled(bEnabled);
	PasswordTextBox->SetIsEnabled(bEnabled);
	if (LoginButton)
	{
		LoginButton->SetIsEnabled(bEnabled);
	}
	if (LoginOrnateButton)
	{
		LoginOrnateButton->SetIsEnabled(bEnabled);
	}
}

void UVaesenLoginWidget::SetStatus(const FText& Message)
{
	if (StatusText)
	{
		StatusText->SetText(Message);
	}
}

