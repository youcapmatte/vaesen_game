// Looks at the rain from a few places in the castle, so that it can be checked without anyone sitting at it
// (Docs/Uppsala-Map.md, "Roofs"). A development tool: not in Shipping builds.

#include "CoreMinimal.h"

#if !UE_BUILD_SHIPPING

#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Containers/Ticker.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/World.h"
#include "Game/VaesenGameState.h"
#include "GameFramework/PlayerController.h"
#include "HAL/IConsoleManager.h"
#include "Misc/Paths.h"
#include "UnrealClient.h"
#include "World/VaesenCastlePlace.h"
#include "World/VaesenTownLife.h"
#include "World/VaesenWorldTime.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenWeatherTest, Log, All);

namespace VaesenWeatherTest
{
	struct FView
	{
		const TCHAR* Name;
		FVector Location;
		FRotator Rotation;
	};

	// From the middle of the castle (CreateGyllencreutzGreybox.py): the hall's floor is at 7.4 m, the forecourt at 4 m.
	const FView Views[] = {
		{ TEXT("hall_to_door"), FVector(450.0, 250.0, 930.0), FRotator(-6.0, 195.0, 0.0) },
		{ TEXT("hall_corner"), FVector(-100.0, 0.0, 930.0), FRotator(-15.0, 45.0, 0.0) },
		{ TEXT("at_the_door"), FVector(-480.0, 0.0, 930.0), FRotator(-10.0, 180.0, 0.0) },
		{ TEXT("forecourt_to_keep"), FVector(-1900.0, 300.0, 600.0), FRotator(10.0, -5.0, 0.0) },
		{ TEXT("forecourt_away"), FVector(-1500.0, 0.0, 600.0), FRotator(0.0, 180.0, 0.0) },
	};

	constexpr float LookFor = 5.0f;

	FVector CastleAt(const UWorld& World)
	{
		FVector Middle = FVector::ZeroVector;
		VaesenCastlePlace::Find(World, Middle);
		return Middle;
	}
}

static FAutoConsoleCommandWithWorldAndArgs GVaesenWeatherTestCommand(
	TEXT("Vaesen.Weather.Test"),
	TEXT("Vaesen.Weather.Test [wait]: after wait seconds, looks about the castle, logs the weather and takes pictures to Saved/Weather (client)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* InWorld)
	{
		using namespace VaesenWeatherTest;
		struct FRun
		{
			TWeakObjectPtr<UWorld> World;
			TWeakObjectPtr<ACameraActor> Camera;
			float Wait = 0.0f;
			float Clock = 0.0f;
			int32 Frames = 0;
			int32 View = -1;
			bool bShot = false;
		};
		const TSharedRef<FRun> Run = MakeShared<FRun>();
		Run->World = InWorld;
		Run->Wait = Args.IsEmpty() ? 0.0f : FCString::Atof(*Args[0]);
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Run](float DeltaTime)
		{
			// A client started on its way to a server is in another world by the time there is anything to see.
			UWorld* const World = GEngine && GEngine->GameViewport ? GEngine->GameViewport->GetWorld() : Run->World.Get();
			APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
			if (!Player || !World->GetGameState<AVaesenGameState>())
			{
				return true;
			}
			Run->Wait -= DeltaTime;
			if (Run->Wait > 0.0f)
			{
				return true;
			}

			Run->Clock += DeltaTime;
			++Run->Frames;
			if (Run->View < 0 || Run->Clock >= LookFor)
			{
				++Run->View;
				Run->Clock = 0.0f;
				Run->Frames = 0;
				Run->bShot = false;
				if (Run->View >= UE_ARRAY_COUNT(Views))
				{
					UE_LOG(LogVaesenWeatherTest, Display, TEXT("done"));
					return false;
				}
				if (!Run->Camera.IsValid())
				{
					Run->Camera = World->SpawnActor<ACameraActor>();
					Run->Camera->GetCameraComponent()->bConstrainAspectRatio = false;
				}
				Run->Camera->SetActorLocationAndRotation(CastleAt(*World) + Views[Run->View].Location, Views[Run->View].Rotation);
				Player->SetViewTarget(Run->Camera.Get());
			}
			else if (!Run->bShot && Run->Clock > LookFor * 0.7f)
			{
				Run->bShot = true;
				const FString Name = Views[Run->View].Name;
				double Time = 0.0;
				const AVaesenGameState* const GameState = World->GetGameState<AVaesenGameState>();
				const bool bTold = GameState && GameState->GetWeatherTime(Time);
				const AVaesenTownAmbience* const Ambience = AVaesenTownAmbience::Get(World);
				const AVaesenWorldTime* const Clock = AVaesenWorldTime::Get(World);
				const FVaesenTownState State = Ambience ? Ambience->GetState() : FVaesenTownState();
				UE_LOG(LogVaesenWeatherTest, Display, TEXT("%s: region %s, weather time %s%.1f, UTC %s, rain %.3f, fog %.3f, wind %.3f, hour %.3f, %.1f ms a frame"), *Name,
					GameState ? *UEnum::GetValueAsString(GameState->GetServerRegion()) : TEXT("none"),
					bTold ? TEXT("") : TEXT("(not told) "), Time, *FDateTime::UtcNow().ToString(), State.Rain, State.Fog, State.Wind, Clock ? Clock->GetMinute() / 60.0 : -1.0, 1000.0f * Run->Clock / FMath::Max(Run->Frames, 1));
				FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("Weather") / Name + TEXT(".png"), false, false);
			}
			return true;
		}));
	}));

#endif
