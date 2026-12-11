#include "Player/VaesenPlayerController.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Core/VaesenMusicSubsystem.h"
#include "Core/VaesenSessionSubsystem.h"
#include "Core/VaesenSettings.h"
#include "EnhancedInputSubsystems.h"
#include "Engine/GameInstance.h"
#include "Engine/LocalPlayer.h"
#include "GameFramework/GameStateBase.h"
#include "InputMappingContext.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Npc/VaesenNpcSubsystem.h"
#include "Online/VaesenApiSubsystem.h"
#include "Player/VaesenPlayerState.h"
#include "Riding/VaesenHorse.h"
#include "UI/Inventory/VaesenInventoryScreenWidget.h"
#include "UI/Menu/VaesenGameMenuWidget.h"
#include "UI/Inventory/VaesenQuickBarWidget.h"
#include "UI/Notes/SVaesenNotes.h"
#include "UI/Subtitles/SVaesenSubtitles.h"
#include "Npc/VaesenNpcBehaviourSubsystem.h"
#include "InputCoreTypes.h"
#include "Components/InputComponent.h"
#include "VaesenVoiceSubsystem.h"

namespace
{
	// How often a client without voice tries to join again (seconds). Each try asks the API for a fresh token.
	constexpr float VoiceRetryInterval = 10.0f;

	// How far an NPC's subtitles carry (cm) in a build without voice; with voice, as far as the voice itself.
	constexpr float SubtitleDistanceWithoutVoice = 2000.0f;

	// Above the game's own widgets (the quick bar), below anything modal.
	constexpr int32 SubtitleZOrder = 5;
}

void AVaesenPlayerController::BeginPlay()
{
	Super::BeginPlay();

	if (!IsLocalController())
	{
		return;
	}

	// The front end leaves a UI-only input mode and a visible cursor behind; in the world the mouse looks around.
	SetInputMode(FInputModeGameOnly());
	SetShowMouseCursor(false);

	// Entering a world ends the front-end music; the world plays its own.
	if (UVaesenMusicSubsystem* Music = GetGameInstance()->GetSubsystem<UVaesenMusicSubsystem>())
	{
		Music->StopMusic();
	}

	JoinVoice();

	if (const TSubclassOf<UVaesenQuickBarWidget> QuickBarClass = UVaesenSettings::Get()->QuickBarWidget.LoadSynchronous())
	{
		QuickBar = CreateWidget<UVaesenQuickBarWidget>(this, QuickBarClass);
		QuickBar->AddToViewport(1);
	}

	if (!DefaultMappingContext)
	{
		return;
	}

	if (UEnhancedInputLocalPlayerSubsystem* InputSubsystem = ULocalPlayer::GetSubsystem<UEnhancedInputLocalPlayerSubsystem>(GetLocalPlayer()))
	{
		InputSubsystem->AddMappingContext(DefaultMappingContext, 0);
	}
}

void AVaesenPlayerController::JoinVoice()
{
	UGameInstance* const GameInstance = GetGameInstance();
	UVaesenVoiceSubsystem* const Voice = GameInstance->GetSubsystem<UVaesenVoiceSubsystem>();
	UVaesenApiSubsystem* const Api = GameInstance->GetSubsystem<UVaesenApiSubsystem>();
	const UVaesenSessionSubsystem* const Session = GameInstance->GetSubsystem<UVaesenSessionSubsystem>();
	if (!Voice || !Api || !Session || !Session->HasCharacter() || GetNetMode() != NM_Client)
	{
		// No voice in this build, or not a player with a character on a server (playing in the editor alone, say).
		return;
	}

	// A failed join leaves voice off, and so does losing the voice server for good. Either way, try again later.
	if (!VoiceRetryTimer.IsValid())
	{
		GetWorldTimerManager().SetTimer(VoiceRetryTimer, FTimerDelegate::CreateWeakLambda(this, [this, WeakVoice = TWeakObjectPtr<UVaesenVoiceSubsystem>(Voice)]
		{
			if (WeakVoice.IsValid() && WeakVoice->GetState() == EVaesenVoiceState::Off)
			{
				JoinVoice();
			}
		}), VoiceRetryInterval, true);
	}

	// A voice is played from the character of the player whose voice identity it carries, or from the NPC it is.
	Voice->FindSpeaker.BindWeakLambda(GameInstance, [GameInstance](const FString& Identity) -> AActor*
	{
		const UWorld* const World = GameInstance->GetWorld();
		if (AVaesenBaseCharacter* const Npc = UVaesenNpcSubsystem::FindNpcByVoiceIdentity(World, Identity))
		{
			return Npc;
		}
		const AGameStateBase* const GameState = World ? World->GetGameState() : nullptr;
		if (!GameState)
		{
			return nullptr;
		}
		for (const APlayerState* PlayerState : GameState->PlayerArray)
		{
			const AVaesenPlayerState* const VaesenPlayerState = Cast<AVaesenPlayerState>(PlayerState);
			if (VaesenPlayerState && VaesenPlayerState->GetVoiceIdentity() == Identity)
			{
				return VaesenPlayerState->GetPawn();
			}
		}
		return nullptr;
	});

	// The API answers with the room of the instance the character is in. The same room as before (a map change on
	// the same server) changes nothing; another one is joined in its place.
	Api->JoinVoice(Session->GetSelectedCharacter().Id, [WeakVoice = TWeakObjectPtr<UVaesenVoiceSubsystem>(Voice)](bool bSuccess, const FVaesenVoiceJoinResponse& Join, const FString& Error)
	{
		UVaesenVoiceSubsystem* const VoiceNow = WeakVoice.Get();
		if (!VoiceNow)
		{
			return;
		}
		if (!bSuccess)
		{
			UE_LOG(LogVaesenApi, Warning, TEXT("No voice here: %s"), *Error);
			VoiceNow->Leave();
			return;
		}
		VoiceNow->Join(Join.Url, Join.Token, Join.Room);
	});
}

void AVaesenPlayerController::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
	const ULocalPlayer* const LocalPlayer = GetLocalPlayer();
	if (Subtitles && LocalPlayer && LocalPlayer->ViewportClient)
	{
		LocalPlayer->ViewportClient->RemoveViewportWidgetContent(Subtitles.ToSharedRef());
	}
	Subtitles.Reset();

	// The horse a player called goes when the player does, unless someone is on it.
	if (HasAuthority() && CalledHorse && !CalledHorse->IsRidden())
	{
		CalledHorse->Destroy();
	}

	Super::EndPlay(EndPlayReason);
}

void AVaesenPlayerController::ShowSubtitle(const AActor* Speaker, const FString& Name, const FString& Text)
{
	const ULocalPlayer* const LocalPlayer = GetLocalPlayer();
	if (!Speaker || !LocalPlayer || !LocalPlayer->ViewportClient)
	{
		return;
	}

	// Subtitles carry as far as the voice does: what can't be heard can't be read either. Taking a line away
	// (an empty Text) always goes through, or a line could stay up after walking off.
	if (!Text.IsEmpty())
	{
		const UVaesenVoiceSubsystem* const Voice = GetGameInstance()->GetSubsystem<UVaesenVoiceSubsystem>();
		const float Reach = Voice ? Voice->GetHearingDistance() : SubtitleDistanceWithoutVoice;
		const AActor* const Listener = GetPawn() ? static_cast<const AActor*>(GetPawn()) : GetViewTarget();
		if (!Listener || FVector::Dist(Listener->GetActorLocation(), Speaker->GetActorLocation()) > Reach)
		{
			return;
		}
	}

	if (!Subtitles && Text.IsEmpty())
	{
		return;
	}
	if (SVaesenSubtitles* const Shown = GetSubtitles())
	{
		Shown->Say(Speaker->GetName(), Name, Text, Speaker, this);
	}
}

void AVaesenPlayerController::ShowNotice(const FString& Key, const FString& Text)
{
	if (!Subtitles && Text.IsEmpty())
	{
		return;
	}
	if (SVaesenSubtitles* const Shown = IsLocalController() ? GetSubtitles() : nullptr)
	{
		Shown->Say(Key, FString(), Text);
	}
}

void AVaesenPlayerController::ClientNotice_Implementation(const FString& Text)
{
	if (SVaesenSubtitles* const Shown = Text.IsEmpty() ? nullptr : GetSubtitles())
	{
		// No speaker: it is the player's own impression, and each new one replaces the last.
		Shown->Say(TEXT("notice"), FString(), Text);
	}
}

void AVaesenPlayerController::SetupInputComponent()
{
	Super::SetupInputComponent();
	if (InputComponent)
	{
		// A plain key binding, so the notes need no input asset: J for journal.
		InputComponent->BindKey(EKeys::J, IE_Pressed, this, &AVaesenPlayerController::Notes);
		// And H for horse.
		InputComponent->BindKey(EKeys::H, IE_Pressed, this, &AVaesenPlayerController::SpawnHorse);
	}
}

void AVaesenPlayerController::Notes()
{
	if (!IsLocalController())
	{
		return;
	}

	if (NotesShown)
	{
		CloseNotes();
		return;
	}

	// Asked on the next frame, from the game's own tick. (A call made while an editor script is running is always run
	// locally by the engine, and would never reach the server.)
	GetWorldTimerManager().SetTimerForNextTick(this, &AVaesenPlayerController::ServerAskNotes);
}

void AVaesenPlayerController::ServerAskNotes_Implementation()
{
	UWorld* const World = GetWorld();
	if (World->GetTimeSeconds() - NotesAskedAt < 1.0)
	{
		return;
	}

	NotesAskedAt = World->GetTimeSeconds();
	UVaesenNpcBehaviourSubsystem* const Behaviour = World->GetSubsystem<UVaesenNpcBehaviourSubsystem>();
	if (!Behaviour || !Behaviour->FetchNotes([WeakThis = TWeakObjectPtr<AVaesenPlayerController>(this)](const FString& Title, const TArray<FString>& Lines, const TArray<FString>& DeedIds, const TArray<FString>& DeedLabels)
	{
		if (AVaesenPlayerController* const This = WeakThis.Get())
		{
			This->ClientShowNotes(Title, Lines, DeedIds, DeedLabels);
		}
	}))
	{
		ClientShowNotes(TEXT("Case notes"), { TEXT("There is no case in this place.") }, {}, {});
	}
}

void AVaesenPlayerController::CloseNotes()
{
	const ULocalPlayer* const LocalPlayer = GetLocalPlayer();
	if (NotesShown && LocalPlayer && LocalPlayer->ViewportClient)
	{
		LocalPlayer->ViewportClient->RemoveViewportWidgetContent(NotesShown.ToSharedRef());
	}

	NotesShown.Reset();
	if (bNotesCursor)
	{
		bNotesCursor = false;
		if (!IsInventoryOpen())
		{
			SetInputMode(FInputModeGameOnly());
			SetShowMouseCursor(false);
			ResetIgnoreLookInput();
		}
	}
}

void AVaesenPlayerController::Deed(int32 Number)
{
	if (IsLocalController() && NotesDeedIds.IsValidIndex(Number - 1))
	{
		// On the next frame, as the notes are asked for: a call made while an editor script runs never reaches the server.
		GetWorldTimerManager().SetTimerForNextTick(FTimerDelegate::CreateWeakLambda(this, [this, DeedId = NotesDeedIds[Number - 1]]()
		{
			ServerDoDeed(DeedId);
		}));
	}
}

void AVaesenPlayerController::ServerDoDeed_Implementation(const FString& DeedId)
{
	UWorld* const World = GetWorld();
	if (World->GetTimeSeconds() - DeedAskedAt < 1.0 || DeedId.Len() > 64)
	{
		return;
	}

	DeedAskedAt = World->GetTimeSeconds();
	if (UVaesenNpcBehaviourSubsystem* const Behaviour = World->GetSubsystem<UVaesenNpcBehaviourSubsystem>())
	{
		Behaviour->DoDeed(*this, DeedId);
	}
}

void AVaesenPlayerController::ClientShowNotes_Implementation(const FString& Title, const TArray<FString>& Lines, const TArray<FString>& DeedIds, const TArray<FString>& DeedLabels)
{
	const ULocalPlayer* const LocalPlayer = GetLocalPlayer();
	if (!LocalPlayer || !LocalPlayer->ViewportClient)
	{
		return;
	}

	CloseNotes();
	NotesDeedIds = DeedIds;
	NotesShown = SNew(SVaesenNotes).Title(Title).Lines(Lines).DeedIds(DeedIds).DeedLabels(DeedLabels)
		.OnDeedChosen_Lambda([WeakThis = TWeakObjectPtr<AVaesenPlayerController>(this)](const FString& DeedId)
		{
			if (AVaesenPlayerController* const This = WeakThis.Get())
			{
				// The answer comes as a notice, or as how the case ended; the notes are out of the way for it.
				This->ServerDoDeed(DeedId);
				This->CloseNotes();
			}
		});
	LocalPlayer->ViewportClient->AddViewportWidgetContent(NotesShown.ToSharedRef(), SubtitleZOrder + 1);

	if (!DeedIds.IsEmpty() && !IsInventoryOpen())
	{
		// Something to click: the cursor comes out, keys still walk, and the view holds still meanwhile.
		bNotesCursor = true;
		FInputModeGameAndUI InputMode;
		InputMode.SetLockMouseToViewportBehavior(EMouseLockMode::DoNotLock);
		InputMode.SetHideCursorDuringCapture(false);
		SetInputMode(InputMode);
		SetShowMouseCursor(true);
		SetIgnoreLookInput(true);
	}
}

SVaesenSubtitles* AVaesenPlayerController::GetSubtitles()
{
	const ULocalPlayer* const LocalPlayer = GetLocalPlayer();
	if (!Subtitles && LocalPlayer && LocalPlayer->ViewportClient)
	{
		Subtitles = SNew(SVaesenSubtitles);
		LocalPlayer->ViewportClient->AddViewportWidgetContent(Subtitles.ToSharedRef(), SubtitleZOrder);
	}
	return Subtitles.Get();
}

UUserWidget* AVaesenPlayerController::GetInventoryRoot() const
{
	return GameMenu ? static_cast<UUserWidget*>(GameMenu) : static_cast<UUserWidget*>(InventoryScreen);
}

bool AVaesenPlayerController::IsInventoryOpen() const
{
	const UUserWidget* Root = GetInventoryRoot();
	return Root && Root->IsInViewport();
}

void AVaesenPlayerController::ToggleInventory()
{
	if (IsInventoryOpen())
	{
		CloseInventory();
	}
	else
	{
		OpenInventory();
	}
}

void AVaesenPlayerController::OpenInventory(UVaesenInventoryComponent* Container)
{
	const AVaesenPlayerCharacter* PlayerCharacter = Cast<AVaesenPlayerCharacter>(GetPawn());
	if (!IsLocalController() || !PlayerCharacter || !PlayerCharacter->GetInventory())
	{
		return;
	}

	if (!InventoryScreen)
	{
		// The inventory as a page of the in-game menu, when there is one.
		if (const TSubclassOf<UVaesenGameMenuWidget> MenuClass = UVaesenSettings::Get()->GameMenuWidget.LoadSynchronous())
		{
			GameMenu = CreateWidget<UVaesenGameMenuWidget>(this, MenuClass);
			InventoryScreen = GameMenu ? GameMenu->GetInventoryScreen() : nullptr;
			if (!InventoryScreen)
			{
				GameMenu = nullptr;
			}
		}
	}
	if (!InventoryScreen)
	{
		const TSubclassOf<UVaesenInventoryScreenWidget> ScreenClass = UVaesenSettings::Get()->InventoryScreenWidget.LoadSynchronous();
		if (!ScreenClass)
		{
			return;
		}
		InventoryScreen = CreateWidget<UVaesenInventoryScreenWidget>(this, ScreenClass);
	}

	InventoryScreen->SetInventories(PlayerCharacter->GetInventory(), Container);
	if (GameMenu)
	{
		GameMenu->ShowPage(EVaesenMenuPage::Inventory);
	}
	if (UUserWidget* Root = GetInventoryRoot(); !Root->IsInViewport())
	{
		Root->AddToViewport(10);
		if (QuickBar)
		{
			QuickBar->SetVisibility(ESlateVisibility::Collapsed);
		}

		// Mouse for the UI, keys still walk; the view doesn't turn while the cursor is out.
		FInputModeGameAndUI InputMode;
		InputMode.SetWidgetToFocus(InventoryScreen->TakeWidget());
		InputMode.SetLockMouseToViewportBehavior(EMouseLockMode::DoNotLock);
		InputMode.SetHideCursorDuringCapture(false);
		SetInputMode(InputMode);
		SetShowMouseCursor(true);
		SetIgnoreLookInput(true);
	}
}

void AVaesenPlayerController::CloseInventory()
{
	if (!IsInventoryOpen())
	{
		return;
	}

	GetInventoryRoot()->RemoveFromParent();
	if (QuickBar)
	{
		QuickBar->SetVisibility(ESlateVisibility::SelfHitTestInvisible);
	}
	SetInputMode(FInputModeGameOnly());
	SetShowMouseCursor(false);
	ResetIgnoreLookInput();
}

void AVaesenPlayerController::SpawnHorse()
{
	ServerSpawnHorse();
}

void AVaesenPlayerController::ServerSpawnHorse_Implementation()
{
	// On foot only: not from the saddle, a carriage seat or the character screens.
	const AVaesenPlayerCharacter* const Rider = Cast<AVaesenPlayerCharacter>(GetPawn());
	if (!Rider || Rider->IsMounted() || Rider->IsSeated())
	{
		return;
	}

	// One called horse a player: calling again brings it here (a new one, in fact), unless someone is riding it.
	if (CalledHorse)
	{
		if (CalledHorse->IsRidden())
		{
			return;
		}
		CalledHorse->Destroy();
		CalledHorse = nullptr;
	}

	TSubclassOf<AVaesenHorse> HorseClass = UVaesenSettings::Get()->HorseClass.LoadSynchronous();
	if (!HorseClass)
	{
		HorseClass = AVaesenHorse::StaticClass();
	}

	// Three metres ahead, a little up (it settles onto the ground), standing side on.
	const FRotator Facing(0.0f, Rider->GetActorRotation().Yaw, 0.0f);
	const FVector Location = Rider->GetActorLocation() + Facing.Vector() * 300.0f + FVector(0.0f, 0.0f, 50.0f);
	FActorSpawnParameters Params;
	Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
	CalledHorse = GetWorld()->SpawnActor<AVaesenHorse>(HorseClass, Location, Facing + FRotator(0.0f, 90.0f, 0.0f), Params);
}
