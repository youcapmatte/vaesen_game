#include "World/VaesenTravelPoint.h"

#include "Components/SceneComponent.h"
#include "Engine/Engine.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "GameFramework/Pawn.h"
#include "GameFramework/PlayerController.h"
#include "Misc/PackageName.h"
#include "Online/VaesenApiSubsystem.h"
#include "Player/VaesenPlayerController.h"
#include "Core/VaesenSessionSubsystem.h"
#include "UI/Loading/VaesenLoadingScreenSubsystem.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenTravel, Log, All);

AVaesenTravelPoint::AVaesenTravelPoint()
{
	PrimaryActorTick.bCanEverTick = true;
	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));
}

void AVaesenTravelPoint::Say(const FString& Text, float Seconds) const
{
	// One line that is replaced as it changes, where subtitles are: debug messages are not in a shipping build.
	const UWorld* const World = GetWorld();
	if (AVaesenPlayerController* const Player = World ? Cast<AVaesenPlayerController>(World->GetFirstPlayerController()) : nullptr)
	{
		if (Text != Said)
		{
			Said = Text;
			Player->ShowNotice(TEXT("travel"), Text);
		}
	}
	else if (GEngine)
	{
		GEngine->AddOnScreenDebugMessage(static_cast<uint64>(GetUniqueID()), Seconds, FColor::White, Text);
	}
}

void AVaesenTravelPoint::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	const UWorld* const World = GetWorld();
	if (!World || World->GetNetMode() == NM_DedicatedServer || WorldId.IsEmpty())
	{
		return;
	}

	const APlayerController* const Player = World->GetFirstPlayerController();
	const APawn* const Pawn = Player && Player->IsLocalController() ? Player->GetPawn() : nullptr;
	const FString Name = DisplayName.IsEmpty() ? WorldId : DisplayName;
	if (bLeaving)
	{
		// Asked; a world that is still starting is asked for again after a moment.
		if (RetryIn > 0.0f)
		{
			RetryIn -= DeltaSeconds;
			if (RetryIn <= 0.0f)
			{
				Leave();
			}
		}
		return;
	}

	// A place to stand at, or (with LeaveBox) a place to stay in.
	const bool bKeepsIn = LeaveBox.X > 0.0 && LeaveBox.Y > 0.0;
	bool bBoarding = false;
	if (Pawn)
	{
		const FVector Offset = Pawn->GetActorLocation() - GetActorLocation();
		bBoarding = bKeepsIn ? FMath::Abs(Offset.X) > LeaveBox.X || FMath::Abs(Offset.Y) > LeaveBox.Y : Offset.Size2D() <= Radius;
	}

	if (!bBoarding)
	{
		if (Stood > 0.0f)
		{
			// Stepped away: the countdown goes.
			Say(FString(), 0.0f);
		}
		Stood = 0.0f;
		return;
	}

	Stood += DeltaSeconds;
	if (bKeepsIn)
	{
		Say(FString::Printf(TEXT("Leaving for %s..."), *Name), 0.3f);
	}
	else
	{
		Say(FString::Printf(TEXT("Leaving for %s in %d... (step away to stay)"), *Name, FMath::Max(1, FMath::CeilToInt32(BoardSeconds - Stood))), 0.3f);
	}
	if (Stood >= BoardSeconds)
	{
		bLeaving = true;
		Attempts = 0;
		Leave();
	}
}

void AVaesenTravelPoint::Leave()
{
	UGameInstance* const GameInstance = GetGameInstance();
	UVaesenApiSubsystem* const Api = GameInstance ? GameInstance->GetSubsystem<UVaesenApiSubsystem>() : nullptr;
	const UVaesenSessionSubsystem* const Session = GameInstance ? GameInstance->GetSubsystem<UVaesenSessionSubsystem>() : nullptr;
	const FString Name = DisplayName.IsEmpty() ? WorldId : DisplayName;
	if (!Api || !Session || !Session->HasCharacter())
	{
		Say(FString::Printf(TEXT("%s can only be travelled to when playing a character on a server."), *Name), 5.0f);
		bLeaving = false;
		Stood = 0.0f;
		return;
	}

	const FString CharacterId = Session->GetSelectedCharacter().Id;
	Say(FString::Printf(TEXT("Travelling to %s..."), *Name), 10.0f);
	Api->TravelToWorld(WorldId, CharacterId, [WeakThis = TWeakObjectPtr<AVaesenTravelPoint>(this), CharacterId, Name](bool bSuccess, const FVaesenEnterWorldResponse& Response, const FString& Error)
	{
		AVaesenTravelPoint* const This = WeakThis.Get();
		if (!This)
		{
			return;
		}

		if (!bSuccess || (!Response.IsReady() && ++This->Attempts > 20))
		{
			UE_LOG(LogVaesenTravel, Warning, TEXT("Could not travel to %s: %s"), *This->WorldId, *Error);
			This->Say(FString::Printf(TEXT("Could not travel to %s: %s"), *Name, Error.IsEmpty() ? TEXT("it did not open in time.") : *Error), 8.0f);
			This->bLeaving = false;
			This->Stood = 0.0f;
			return;
		}

		if (!Response.IsReady())
		{
			This->RetryIn = FMath::Max(1, Response.RetryAfterSeconds);
			return;
		}

		UE_LOG(LogVaesenTravel, Log, TEXT("Travelling to %s (%s) at %s"), *Response.WorldId, *Response.Map, *Response.ConnectUrl);
		const TSoftObjectPtr<UWorld> Map(FSoftObjectPath(Response.Map + TEXT(".") + FPackageName::GetShortName(Response.Map)));
		This->GetGameInstance()->GetSubsystem<UVaesenLoadingScreenSubsystem>()->TravelToServer(Response.ConnectUrl, Map, FString::Printf(TEXT("?CharacterId=%s"), *CharacterId));
	});
}
