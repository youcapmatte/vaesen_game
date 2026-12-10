#include "UI/Login/VaesenTermsWidget.h"

#include "Blueprint/WidgetTree.h"
#include "Components/Button.h"
#include "Components/ScrollBox.h"
#include "Components/ScrollBoxSlot.h"
#include "Components/TextBlock.h"
#include "Online/VaesenApiSubsystem.h"
#include "UI/Widgets/VaesenTextBlock.h"

#define LOCTEXT_NAMESPACE "VaesenTerms"

namespace VaesenTerms
{
	/** Before this, the text may not have wrapped yet, and it would look as if there were nothing to scroll. */
	constexpr float LayoutTime = 0.3f;

	/** How close to the end counts as the end. */
	constexpr float EndTolerance = 4.0f;

	/** Space under a title, its version line and its text; and to the right, for the scroll bar. */
	constexpr float TitleSpacing = 2.0f;
	constexpr float VersionSpacing = 12.0f;
	constexpr float SectionSpacing = 32.0f;
	constexpr float ScrollBarSpacing = 16.0f;

	constexpr float LineStep = 60.0f;
}

void UVaesenTermsWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	SetIsFocusable(true);

	if (AcceptButton)
	{
		AcceptButton->OnClicked.AddDynamic(this, &UVaesenTermsWidget::HandleAcceptClicked);
	}
	if (DeclineButton)
	{
		DeclineButton->OnClicked.AddDynamic(this, &UVaesenTermsWidget::HandleDeclineClicked);
	}
	if (!TermsScrollBox || !AcceptButton)
	{
		UE_LOG(LogVaesenApi, Warning, TEXT("%s needs TermsScrollBox and AcceptButton to show the terms."), *GetClass()->GetName());
	}
	UpdateControls();
}

void UVaesenTermsWidget::SetTerms(const TArray<FVaesenPlayTerms>& InTerms)
{
	Terms = InTerms;
	TimeShown = 0.0f;
	WrapWidth = 0.0f;
	bReachedEnd = false;
	bSending = false;
	SetStatus(FText::GetEmpty());
	UpdateControls();

	if (!TermsScrollBox)
	{
		return;
	}

	const auto AddText = [this](const FText& Text, EVaesenTextRole Role, float Bottom)
	{
		UVaesenTextBlock* const Block = WidgetTree->ConstructWidget<UVaesenTextBlock>();
		Block->Role = Role;
		Block->SetText(Text);
		if (UScrollBoxSlot* const BlockSlot = Cast<UScrollBoxSlot>(TermsScrollBox->AddChild(Block)))
		{
			BlockSlot->SetPadding(FMargin(0.0f, 0.0f, VaesenTerms::ScrollBarSpacing, Bottom));
			BlockSlot->SetHorizontalAlignment(HAlign_Fill);
		}
	};

	TermsScrollBox->ClearChildren();
	for (int32 Index = 0; Index < Terms.Num(); ++Index)
	{
		const FVaesenPlayTerms& Section = Terms[Index];
		AddText(FText::FromString(Section.Title), EVaesenTextRole::Heading, VaesenTerms::TitleSpacing);
		AddText(Section.IsUpdate
				? FText::Format(LOCTEXT("UpdatedVersion", "Version {0}, changed since you last accepted"), Section.Number)
				: FText::Format(LOCTEXT("Version", "Version {0}"), Section.Number),
			EVaesenTextRole::Label, VaesenTerms::VersionSpacing);
		AddText(FText::FromString(Section.Text), EVaesenTextRole::Body, Index + 1 < Terms.Num() ? VaesenTerms::SectionSpacing : 0.0f);
	}
	TermsScrollBox->ScrollToStart();
	SetKeyboardFocus();
}

void UVaesenTermsWidget::NativeTick(const FGeometry& MyGeometry, float InDeltaTime)
{
	Super::NativeTick(MyGeometry, InDeltaTime);
	if (bReachedEnd || Terms.IsEmpty() || !TermsScrollBox)
	{
		return;
	}

	const float Width = static_cast<float>(TermsScrollBox->GetCachedGeometry().GetLocalSize().X);
	if (Width <= 0.0f)
	{
		return; // Not laid out yet.
	}
	if (!FMath::IsNearlyEqual(Width, WrapWidth, 1.0f))
	{
		WrapText(Width);
		return;
	}

	TimeShown += InDeltaTime;
	if (TimeShown >= VaesenTerms::LayoutTime
		&& TermsScrollBox->GetScrollOffset() >= TermsScrollBox->GetScrollOffsetOfEnd() - VaesenTerms::EndTolerance)
	{
		bReachedEnd = true;
		UpdateControls();
	}
}

void UVaesenTermsWidget::WrapText(float Width)
{
	// At a given width, not with Auto Wrap: that wraps a text only once it is seen, so the end would move away as the
	// player gets there.
	WrapWidth = Width;
	TimeShown = 0.0f;
	for (UWidget* const Child : TermsScrollBox->GetAllChildren())
	{
		if (UTextBlock* const Block = Cast<UTextBlock>(Child))
		{
			Block->SetWrapTextAt(Width - 2.0f * VaesenTerms::ScrollBarSpacing);
		}
	}
}

FReply UVaesenTermsWidget::NativeOnKeyDown(const FGeometry& InGeometry, const FKeyEvent& InKeyEvent)
{
	if (TermsScrollBox)
	{
		const float Page = static_cast<float>(TermsScrollBox->GetCachedGeometry().GetLocalSize().Y) * 0.9f;
		const FKey Key = InKeyEvent.GetKey();
		const float Step =
			Key == EKeys::Down ? VaesenTerms::LineStep :
			Key == EKeys::Up ? -VaesenTerms::LineStep :
			Key == EKeys::PageDown || Key == EKeys::SpaceBar ? Page :
			Key == EKeys::PageUp ? -Page : 0.0f;
		if (Step != 0.0f)
		{
			TermsScrollBox->SetScrollOffset(FMath::Clamp(TermsScrollBox->GetScrollOffset() + Step, 0.0f, TermsScrollBox->GetScrollOffsetOfEnd()));
			return FReply::Handled();
		}
	}
	return Super::NativeOnKeyDown(InGeometry, InKeyEvent);
}

void UVaesenTermsWidget::HandleAcceptClicked()
{
	UVaesenApiSubsystem* const Api = GetGameInstance()->GetSubsystem<UVaesenApiSubsystem>();
	if (!Api || bSending || !bReachedEnd)
	{
		return;
	}

	bSending = true;
	SetStatus(LOCTEXT("Saving", "Saving..."));
	UpdateControls();

	TArray<FString> Ids;
	for (const FVaesenPlayTerms& Section : Terms)
	{
		Ids.Add(Section.Id);
	}

	Api->AcceptTerms(Ids, [WeakThis = TWeakObjectPtr<UVaesenTermsWidget>(this)](bool bSuccess, const TArray<FVaesenPlayTerms>& StillPending, const FString& Error)
	{
		UVaesenTermsWidget* const This = WeakThis.Get();
		if (!This || !This->bSending)
		{
			return; // Closed, or the player went back while it was being saved.
		}

		This->bSending = false;
		if (!bSuccess)
		{
			This->SetStatus(FText::FromString(Error));
			This->UpdateControls();
		}
		else if (StillPending.IsEmpty())
		{
			This->OnAccepted.Broadcast();
		}
		else
		{
			This->SetTerms(StillPending);
			This->SetStatus(LOCTEXT("PublishedMeanwhile", "New terms were published while you were reading. Please read these as well."));
		}
	});
}

void UVaesenTermsWidget::HandleDeclineClicked()
{
	bSending = false;
	OnDeclined.Broadcast();
}

void UVaesenTermsWidget::UpdateControls()
{
	if (AcceptButton)
	{
		AcceptButton->SetIsEnabled(bReachedEnd && !bSending);
	}
	if (HintText)
	{
		// Hidden rather than collapsed, so the buttons don't move.
		HintText->SetVisibility(bReachedEnd ? ESlateVisibility::Hidden : ESlateVisibility::HitTestInvisible);
	}
}

void UVaesenTermsWidget::SetStatus(const FText& Message)
{
	if (StatusText)
	{
		StatusText->SetText(Message);
	}
}

#undef LOCTEXT_NAMESPACE
