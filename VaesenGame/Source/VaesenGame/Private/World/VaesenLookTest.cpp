
// Stands at given places in the running game, takes a picture at each and tells what a frame costs there, so that looks and
// speed are judged on what a player sees and not on an editor's camera (Docs/Uppsala-Map.md). Not in Shipping builds.

#include "CoreMinimal.h"

#if !UE_BUILD_SHIPPING

#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Containers/Ticker.h"
#include "DynamicRHI.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/Character.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/PlayerState.h"
#include "HAL/IConsoleManager.h"
#include "HAL/PlatformMemory.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "RHI.h"
#include "RHIStats.h"
#include "RenderCore.h"
#include "UnrealClient.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenLookTest, Log, All);

namespace VaesenLookTest
{
	// A line of the file: name x y z pitch yaw [| console command; console command ...]
	struct FLook
	{
		FString Name;
		FVector At = FVector::ZeroVector;
		FRotator Look = FRotator::ZeroRotator;
		TArray<FString> Commands;
	};

	struct FRun
	{
		TArray<FLook> Looks;
		TArray<double> Gpu;
		TArray<double> Whole;
		TArray<double> Game;
		TArray<double> Render;
		TWeakObjectPtr<ACameraActor> Camera;
		float Wait = 20.0f;		// for the world to load, before the first
		float Settle = 8.0f;	// at each place, for light, textures and grass
		float Measure = 4.0f;
		float Clock = 0.0f;
		int32 At = -1;
		bool bShot = false;
		bool bJoined = false;	// from the player's own eyes, joined to a server
	};

	double Middle(TArray<double>& Values, double Part = 0.5)
	{
		Values.Sort();
		return Values.IsEmpty() ? 0.0 : Values[FMath::Min(Values.Num() - 1, static_cast<int32>(Values.Num() * Part))];
	}

	bool Read(const FString& File, TArray<FLook>& Out)
	{
		TArray<FString> Lines;
		FFileHelper::LoadFileToStringArray(Lines, *File);
		for (const FString& Line : Lines)
		{
			FString Place = Line, Commands;
			Line.Split(TEXT("|"), &Place, &Commands);
			TArray<FString> Parts;
			Place.ParseIntoArrayWS(Parts);
			if (Parts.Num() < 6 || Parts[0].StartsWith(TEXT("#")))
			{
				continue;
			}
			FLook& Look = Out.AddDefaulted_GetRef();
			Look.Name = Parts[0];
			Look.At = FVector(FCString::Atod(*Parts[1]), FCString::Atod(*Parts[2]), FCString::Atod(*Parts[3]));
			Look.Look = FRotator(FCString::Atod(*Parts[4]), FCString::Atod(*Parts[5]), 0.0);
			Commands.ParseIntoArray(Look.Commands, TEXT(";"));
		}
		return !Out.IsEmpty();
	}

	bool Step(FRun& Run, float DeltaTime)
	{
		UWorld* const World = GEngine && GEngine->GameViewport ? GEngine->GameViewport->GetWorld() : nullptr;
		APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
		if (!Player || (Run.bJoined && (World->GetNetMode() != NM_Client || !Player->GetPawn() || !Player->PlayerState)))
		{
			return true;
		}
		if (!Run.bJoined && !Run.Camera.IsValid())
		{
			Run.Camera = World->SpawnActor<ACameraActor>(Run.Looks[0].At, Run.Looks[0].Look);
			Run.Camera->GetCameraComponent()->bConstrainAspectRatio = false;
			Run.Camera->GetCameraComponent()->SetFieldOfView(80.0f);
		}
		if (!Run.bJoined)
		{
			Player->SetViewTarget(Run.Camera.Get());
		}

		Run.Clock += DeltaTime;
		if (Run.At < 0)
		{
			if (Run.Clock < Run.Wait)
			{
				return true;
			}
		}
		else if (Run.Clock < Run.Settle)
		{
			return true;
		}
		else if (Run.Clock < Run.Settle + Run.Measure)
		{
			Run.Gpu.Add(FPlatformTime::ToMilliseconds(RHIGetGPUFrameCycles(0)));
			Run.Whole.Add(DeltaTime * 1000.0);
			Run.Game.Add(FPlatformTime::ToMilliseconds(GGameThreadTime));
			Run.Render.Add(FPlatformTime::ToMilliseconds(GRenderThreadTime));
			return true;
		}
		else if (!Run.bShot)
		{
			FTextureMemoryStats Textures;
			RHIGetTextureMemoryStats(Textures);
			// The size is told, for a window that did not get the size it was asked for makes every figure look good.
			const FIntPoint Size = GEngine->GameViewport->Viewport->GetSizeXY();
			const IConsoleVariable* const Percentage = IConsoleManager::Get().FindConsoleVariable(TEXT("r.ScreenPercentage"));
			const float Drawn = Percentage ? Percentage->GetFloat() : 0.0f;		// 0: what the engine chooses for the size
			const double Gpu = Middle(Run.Gpu), GpuSlow = Middle(Run.Gpu, 0.95), Whole = Middle(Run.Whole), WholeSlow = Middle(Run.Whole, 0.95);
			UE_LOG(LogVaesenLookTest, Display, TEXT("LOOK %s at %d x %d, %.0f%% drawn: graphics %.1f ms (slowest twentieth %.1f), frame %.1f ms (%.1f), game %.1f ms, drawing %.1f ms, %d frames, textures %lld MB of %lld"),
				*Run.Looks[Run.At].Name, Size.X, Size.Y, Drawn, Gpu, GpuSlow, Whole, WholeSlow, Middle(Run.Game), Middle(Run.Render), Run.Whole.Num(), Textures.StreamingMemorySize / 1048576, Textures.TexturePoolSize / 1048576);
			if (Run.bJoined)
			{
				int32 People = 0;
				for (TActorIterator<ACharacter> It(World); It; ++It)
				{
					People += It->GetPlayerState() ? 0 : 1;
				}
				UE_LOG(LogVaesenLookTest, Display, TEXT("LOOK %s: %d people without a player here; stood at %s"), *Run.Looks[Run.At].Name, People, *Player->GetPawn()->GetActorLocation().ToCompactString());
			}
			FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("Look") / Run.Looks[Run.At].Name + TEXT(".png"), false, false);
			Run.bShot = true;
			return true;
		}
		else if (Run.Clock < Run.Settle + Run.Measure + 1.0f)
		{
			return true;		// the picture is being written
		}

		if (++Run.At >= Run.Looks.Num())
		{
			UE_LOG(LogVaesenLookTest, Display, TEXT("LOOK done"));
			FPlatformMisc::RequestExit(false);
			return false;
		}
		const FLook& Look = Run.Looks[Run.At];
		if (Run.bJoined)
		{
			// The server puts the player there, so that it knows of them and sends what is there.
			Player->ServerExec(FString::Printf(TEXT("Vaesen.Look.Put %d %.0f %.0f %.0f %.0f"), Player->PlayerState->GetPlayerId(), Look.At.X, Look.At.Y, Look.At.Z, Look.Look.Yaw));
			Player->SetControlRotation(Look.Look);
		}
		else
		{
			Run.Camera->SetActorLocationAndRotation(Look.At, Look.Look);
		}
		for (const FString& Command : Look.Commands)
		{
			GEngine->Exec(World, *Command.TrimStartAndEnd());
		}
		Run.Clock = 0.0f;
		Run.bShot = false;
		Run.Gpu.Reset();
		Run.Whole.Reset();
		Run.Game.Reset();
		Run.Render.Reset();
		return true;
	}
}

static FAutoConsoleCommand GVaesenLookTestCommand(
	TEXT("Vaesen.Look.Test"),
	TEXT("Vaesen.Look.Test <file> [wait] [settle] [joined]: stands at each place in the file (name x y z pitch yaw | commands), measures, takes a picture to Saved/Look, and quits. With 'joined' it waits until the player is on a server, which puts them there."),
	FConsoleCommandWithArgsDelegate::CreateLambda([](const TArray<FString>& Args)
	{
		const TSharedRef<VaesenLookTest::FRun> Run = MakeShared<VaesenLookTest::FRun>();
		if (Args.IsEmpty() || !VaesenLookTest::Read(Args[0], Run->Looks))
		{
			UE_LOG(LogVaesenLookTest, Error, TEXT("LOOK has no places to look from"));
			return;
		}
		Run->Wait = Args.IsValidIndex(1) ? FCString::Atof(*Args[1]) : Run->Wait;
		Run->Settle = Args.IsValidIndex(2) ? FCString::Atof(*Args[2]) : Run->Settle;
		Run->bJoined = Args.IsValidIndex(3) && Args[3] == TEXT("joined");
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Run](float DeltaTime) { return VaesenLookTest::Step(*Run, DeltaTime); }));
	}));

static FAutoConsoleCommandWithWorldAndArgs GVaesenLookPutCommand(
	TEXT("Vaesen.Look.Put"),
	TEXT("Vaesen.Look.Put <player id> <x> <y> <z> <yaw>: on the server, puts that player on the ground below there. Sent by Vaesen.Look.Test."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		if (!World || World->GetNetMode() == NM_Client || Args.Num() < 5)
		{
			return;
		}
		for (FConstPlayerControllerIterator It = World->GetPlayerControllerIterator(); It; ++It)
		{
			const APlayerController* const Player = It->Get();
			ACharacter* const Pawn = Player ? Cast<ACharacter>(Player->GetPawn()) : nullptr;
			if (Pawn && Player->PlayerState && Player->PlayerState->GetPlayerId() == FCString::Atoi(*Args[0]))
			{
				const FVector At(FCString::Atod(*Args[1]), FCString::Atod(*Args[2]), FCString::Atod(*Args[3]));
				FHitResult Ground;
				const bool bGround = World->LineTraceSingleByObjectType(Ground, At, At - FVector(0.0, 0.0, 1000.0), FCollisionObjectQueryParams(ECC_WorldStatic));
				const FVector Feet = bGround ? Ground.ImpactPoint : At;
				const bool bPut = Pawn->TeleportTo(Feet + FVector(0.0, 0.0, 98.0), FRotator(0.0, FCString::Atod(*Args[4]), 0.0));
				UE_LOG(LogVaesenLookTest, Display, TEXT("LOOK put player %s at %s%s%s"), *Args[0], *Pawn->GetActorLocation().ToCompactString(), bGround ? TEXT("") : TEXT(", over no ground"), bPut ? TEXT("") : TEXT(": NOT PUT"));
			}
		}
	}));

#endif
