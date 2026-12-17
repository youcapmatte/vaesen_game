// Walks the player from the castle's hall out through the gate and into Uppsala, and looks about, so that the guild's
// world can be checked without anyone sitting at it (Docs/Uppsala-Map.md). A development tool: not in Shipping builds.

#include "CoreMinimal.h"

#if !UE_BUILD_SHIPPING

#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Containers/Ticker.h"
#include "Engine/DirectionalLight.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/Character.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/PlayerStart.h"
#include "HAL/IConsoleManager.h"
#include "Misc/Paths.h"
#include "UnrealClient.h"
#include "World/VaesenAnimal.h"
#include "World/VaesenCastlePlace.h"
#include "World/VaesenDoor.h"
#include "World/VaesenTravelPoint.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenGuildWorldTest, Log, All);

namespace VaesenGuildWorldTest
{
	// Metres from the castle's middle (CreateGyllencreutzGreybox.py): the hall, the front door, the stairs, the path, the
	// gate, and on along the road.
	struct FStop
	{
		const TCHAR* Name;
		FVector2D At;
	};
	const FStop Way[] = {
		{ TEXT("front_door"), FVector2D(-7.5, 0.0) },
		{ TEXT("landing"), FVector2D(-7.5, 3.4) },
		{ TEXT("foot_of_the_stairs"), FVector2D(-16.5, 3.4) },
		{ TEXT("forecourt"), FVector2D(-21.0, 0.0) },
		{ TEXT("foot_of_the_hill"), FVector2D(-38.0, 0.0) },
		{ TEXT("gate"), FVector2D(-42.0, 0.0) },
		{ TEXT("road"), FVector2D(-62.0, 0.0) },
	};

	struct FView
	{
		const TCHAR* Name;
		FVector At;
		FRotator Look;
	};
	const FView Views[] = {
		{ TEXT("view_hall"), FVector(-3.0, -5.0, 9.6), FRotator(-5.0, 35.0, 0.0) },
		{ TEXT("view_dungeon"), FVector(-4.0, 0.0, 1.8), FRotator(0.0, 0.0, 0.0) },
		{ TEXT("view_gate_from_outside"), FVector(-75.0, -12.0, 4.0), FRotator(8.0, 10.0, 0.0) },
		{ TEXT("view_tower_to_town"), FVector(14.0, 4.5, 24.5), FRotator(-8.0, 98.0, 0.0) },
		{ TEXT("view_castle_from_400m"), FVector(-60.0, 400.0, 60.0), FRotator(-5.0, -82.0, 0.0) },
		{ TEXT("view_above"), FVector(-140.0, -140.0, 110.0), FRotator(-28.0, 45.0, 0.0) },
		// Away into town and home again, twice: what is loaded near the player only is put away and started anew.
		{ TEXT("away_1"), FVector(-1200.0, 0.0, 60.0), FRotator(-10.0, 0.0, 0.0) },
		{ TEXT("home_1"), FVector(-3.0, -5.0, 9.6), FRotator(-5.0, 35.0, 0.0) },
		{ TEXT("away_2"), FVector(-1200.0, 0.0, 60.0), FRotator(-10.0, 0.0, 0.0) },
		{ TEXT("home_2"), FVector(-3.0, -5.0, 9.6), FRotator(-5.0, 35.0, 0.0) },
	};

	template <typename T>
	int32 Count(const UWorld& World)
	{
		int32 Found = 0;
		for (TActorIterator<T> It(&World); It; ++It)
		{
			++Found;
		}
		return Found;
	}

	struct FRun
	{
		float Wait = 0.0f;
		float Clock = 0.0f;
		float Fallen = 0.0f;
		int32 Frames = 0;
		int32 Stop = 0;
		int32 View = -1;
		bool bBegun = false;
		bool bShot = false;
		FVector Castle = FVector::ZeroVector;
		TWeakObjectPtr<ACameraActor> Camera;
	};

	void Shoot(const TCHAR* Name)
	{
		FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("GuildWorld") / Name + TEXT(".png"), false, false);
	}

	void Tell(const UWorld& World, const TCHAR* Where)
	{
		int32 Actors = 0;
		for (TActorIterator<AActor> It(&World); It; ++It)
		{
			++Actors;
		}
		UE_LOG(LogVaesenGuildWorldTest, Display, TEXT("%s: %d actors, %d suns, %d starts, %d travel points, %d animals, %d doors"), Where, Actors,
			Count<ADirectionalLight>(World), Count<APlayerStart>(World), Count<AVaesenTravelPoint>(World), Count<AVaesenAnimal>(World), Count<AVaesenDoor>(World));
	}

	bool Step(FRun& Run, float DeltaTime)
	{
		UWorld* const World = GEngine && GEngine->GameViewport ? GEngine->GameViewport->GetWorld() : nullptr;
		APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
		ACharacter* const Character = Player ? Cast<ACharacter>(Player->GetPawn()) : nullptr;
		if (!Run.bBegun)
		{
			if (!Character || !VaesenCastlePlace::Find(*World, Run.Castle) || (Run.Wait -= DeltaTime) > 0.0f)
			{
				return true;
			}
			Run.bBegun = true;
			const FVector Here = (Character->GetActorLocation() - Run.Castle) / 100.0;
			UE_LOG(LogVaesenGuildWorldTest, Display, TEXT("begins in %s: castle at %s, player %s m from its middle"), *World->GetMapName(), *Run.Castle.ToCompactString(), *Here.ToCompactString());
			Tell(*World, TEXT("in the hall"));
			Shoot(TEXT("walk_0_start"));
			return true;
		}

		Run.Clock += DeltaTime;
		++Run.Frames;
		if (Run.Stop < UE_ARRAY_COUNT(Way))
		{
			if (!Character)
			{
				UE_LOG(LogVaesenGuildWorldTest, Error, TEXT("FAILED: the player's character is gone"));
				return false;
			}
			const FStop& Stop = Way[Run.Stop];
			FVector To = Run.Castle + FVector(Stop.At * 100.0, 0.0) - Character->GetActorLocation();
			To.Z = 0.0;
			Run.Fallen = Character->GetCharacterMovement()->IsFalling() ? Run.Fallen + DeltaTime : 0.0f;
			const FVector Here = (Character->GetActorLocation() - Run.Castle) / 100.0;
			if (Run.Fallen > 2.0f || Run.Clock > 40.0f)
			{
				UE_LOG(LogVaesenGuildWorldTest, Error, TEXT("FAILED on the way to %s: %s, at %s"), Stop.Name, Run.Fallen > 2.0f ? TEXT("falling") : TEXT("stuck"), *Here.ToCompactString());
				Shoot(TEXT("walk_failed"));
				return false;
			}
			if (To.Size() < 60.0)
			{
				UE_LOG(LogVaesenGuildWorldTest, Display, TEXT("reached %s after %.1f s, at %s, %.1f ms a frame"), Stop.Name, Run.Clock, *Here.ToCompactString(), 1000.0f * Run.Clock / Run.Frames);
				Shoot(*FString::Printf(TEXT("walk_%d_%s"), Run.Stop + 1, Stop.Name));
				++Run.Stop;
				Run.Clock = 0.0f;
				Run.Frames = 0;
				return true;
			}
			Player->SetControlRotation(To.Rotation());
			Character->AddMovementInput(To.GetSafeNormal());
			return true;
		}

		if (Run.View < 0 || (Run.bShot && Run.Clock > 6.0f))
		{
			if (Run.View < 0)
			{
				Tell(*World, TEXT("on the road"));
			}
			Run.Clock = 0.0f;
			Run.Frames = 0;
			Run.bShot = false;
			if (++Run.View >= UE_ARRAY_COUNT(Views))
			{
				UE_LOG(LogVaesenGuildWorldTest, Display, TEXT("PASSED: walked from the hall into town"));
				return false;
			}
			if (!Run.Camera.IsValid())
			{
				Run.Camera = World->SpawnActor<ACameraActor>();
				Run.Camera->GetCameraComponent()->bConstrainAspectRatio = false;
			}
			Run.Camera->SetActorLocationAndRotation(Run.Castle + Views[Run.View].At * 100.0, Views[Run.View].Look);
			Player->SetViewTarget(Run.Camera.Get());
		}
		else if (!Run.bShot && Run.Clock > 4.5f)
		{
			Run.bShot = true;
			UE_LOG(LogVaesenGuildWorldTest, Display, TEXT("%s: %.1f ms a frame"), Views[Run.View].Name, 1000.0f * Run.Clock / Run.Frames);
			Tell(*World, Views[Run.View].Name);
			Shoot(Views[Run.View].Name);
		}
		return true;
	}
}

static FAutoConsoleCommand GVaesenGuildWorldTestCommand(
	TEXT("Vaesen.GuildWorld.Test"),
	TEXT("Vaesen.GuildWorld.Test [wait]: after wait seconds, walks from the castle's hall into town and takes pictures to Saved/GuildWorld (client)."),
	FConsoleCommandWithArgsDelegate::CreateLambda([](const TArray<FString>& Args)
	{
		const TSharedRef<VaesenGuildWorldTest::FRun> Run = MakeShared<VaesenGuildWorldTest::FRun>();
		Run->Wait = Args.IsEmpty() ? 0.0f : FCString::Atof(*Args[0]);
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Run](float DeltaTime) { return VaesenGuildWorldTest::Step(*Run, DeltaTime); }));
	}));

#endif
