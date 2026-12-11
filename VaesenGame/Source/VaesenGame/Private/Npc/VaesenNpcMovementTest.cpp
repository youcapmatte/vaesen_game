// Walks an NPC through everything its body can do and says how well it went (Docs/NPC-Movement.md, "Testing").
// Development tools: not in Shipping builds. In "-game" runs of the editor, "Module Load VaesenGameEditor" has to come
// first: without it the faces' animation Blueprint doesn't compile, and heads stay at rest whatever the body does.

#include "CoreMinimal.h"

#if !UE_BUILD_SHIPPING

#include "Camera/CameraActor.h"
#include "Camera/CameraComponent.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/SkeletalMeshComponent.h"
#include "Containers/Ticker.h"
#include "Engine/Engine.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/PlayerController.h"
#include "HAL/IConsoleManager.h"
#include "Interaction/VaesenInteractorComponent.h"
#include "Misc/Paths.h"
#include "Npc/VaesenNpcAnimInstance.h"
#include "Npc/VaesenNpcSubsystem.h"
#include "UnrealClient.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpcTest, Log, All);

namespace VaesenNpcTest
{
	const TCHAR* const TestNpc = TEXT("movement-test");

	struct FStep
	{
		const TCHAR* Name;
		float Seconds;
		/** Turn to this from the heading it started with (degrees), or walk that way. */
		float Yaw;
		bool bWalk;
		bool bTurn;
		bool bAttend;
	};

	const FStep Steps[] = {
		{ TEXT("stand"), 4.0f, 0.0f, false, false, false },
		{ TEXT("look at player"), 4.0f, 0.0f, false, false, true },
		{ TEXT("turn 45"), 3.0f, 45.0f, false, true, false },
		{ TEXT("turn 90"), 3.0f, 135.0f, false, true, false },
		{ TEXT("turn -135"), 3.0f, 0.0f, false, true, false },
		{ TEXT("turn 180"), 3.5f, 180.0f, false, true, false },
		{ TEXT("turn back, at player"), 4.0f, 180.0f, false, false, true },
		{ TEXT("walk ahead"), 4.0f, 0.0f, true, false, false },
		{ TEXT("stop"), 3.0f, 0.0f, false, false, false },
		{ TEXT("walk back"), 4.0f, 180.0f, true, false, false },
		{ TEXT("walk left"), 3.0f, 90.0f, true, false, false },
		{ TEXT("stop again"), 3.0f, 0.0f, false, false, false },
		{ TEXT("one step"), 0.7f, 0.0f, true, false, false },
		{ TEXT("stop after one step"), 3.0f, 0.0f, false, false, false },
	};

	AVaesenBaseCharacter* FindNpc(UWorld* World, const FString& Id)
	{
		for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
		{
			if (It->IsNpc() && (Id.IsEmpty() || It->GetNpcId() == Id))
			{
				return *It;
			}
		}
		return nullptr;
	}

	/** What the server does: has the NPC do each step. */
	struct FDrive
	{
		TWeakObjectPtr<UWorld> World;
		TWeakObjectPtr<AVaesenBaseCharacter> Npc;
		int32 Step = 0;
		float Left = 0.0f;
		float Yaw = 0.0f;

		void Begin()
		{
			const FStep& Now = Steps[Step];
			Left = Now.Seconds;
			UE_LOG(LogVaesenNpcTest, Display, TEXT("drive: %s"), Now.Name);
			if (Now.bTurn)
			{
				Npc->SetActorRotation(FRotator(0.0, Yaw + Now.Yaw, 0.0));
			}
			const APlayerController* const Player = World->GetFirstPlayerController();
			World->GetSubsystem<UVaesenNpcSubsystem>()->AttendTo(Npc->GetNpcId(), Now.bAttend && Player ? Player->GetPawn() : nullptr);
		}

		bool Tick(float DeltaTime)
		{
			if (!World.IsValid() || !Npc.IsValid())
			{
				return false;
			}
			if (Steps[Step].bWalk)
			{
				Npc->AddMovementInput(FRotator(0.0, Yaw + Steps[Step].Yaw, 0.0).Vector(), 1.0f);
			}
			Left -= DeltaTime;
			if (Left <= 0.0f)
			{
				if (++Step >= UE_ARRAY_COUNT(Steps))
				{
					UE_LOG(LogVaesenNpcTest, Display, TEXT("drive: done"));
					return false;
				}
				Begin();
			}
			return true;
		}
	};

	/** What whoever watches does: follows the NPC with a camera, takes pictures, and measures. */
	struct FWatch
	{
		TWeakObjectPtr<UWorld> World;
		TWeakObjectPtr<AVaesenBaseCharacter> Npc;
		TWeakObjectPtr<ACameraActor> Camera;
		float Left = 60.0f;
		float PictureEvery = 0.0f;
		float UntilPicture = 0.0f;
		float UntilReport = 1.0f;
		float Clock = 0.0f;
		int32 Picture = 0;
		bool bHaveFeet = false;
		FVector Feet[2];
		TArray<float> Slides;
		float MaxSlide = 0.0f;
		float LookError = -1.0f;

		bool Tick(float DeltaTime)
		{
			// A client asks for this before it has joined, in a world it then leaves.
			if (!World.IsValid() || World->bIsTearingDown)
			{
				World = GEngine->GetCurrentPlayWorld();
				Npc.Reset();
				return true;
			}
			if (!Npc.IsValid())
			{
				Npc = FindNpc(World.Get(), TestNpc);
				return true;
			}
			const USkeletalMeshComponent* const Mesh = Npc->GetMesh();
			APlayerController* const Player = World->GetFirstPlayerController();
			Clock += DeltaTime;

			if (Player && Player->GetPawn() && !Camera.IsValid())
			{
				// The interaction trace is drawn in development builds, right across the picture.
				if (UActorComponent* const Interactor = Player->GetPawn() ? Player->GetPawn()->FindComponentByClass<UVaesenInteractorComponent>() : nullptr)
				{
					Interactor->SetComponentTickEnabled(false);
				}
				Camera = World->SpawnActor<ACameraActor>();
				Camera->GetCameraComponent()->SetConstraintAspectRatio(false);
				Camera->GetCameraComponent()->SetFieldOfView(45.0f);
			}
			if (Player && Camera.IsValid())
			{
				// What the NPC looks at sees it look back.
				const FVector At = Npc->GetActorLocation();
				const APawn* const Seen = Cast<APawn>(Npc->GetLookTarget());
				Camera->SetActorLocation(Seen ? Seen->GetPawnViewLocation() : At + FVector(-330.0, 230.0, 60.0));
				Camera->SetActorRotation((At + FVector(0.0, 0.0, Seen ? 20.0 : -5.0) - Camera->GetActorLocation()).Rotation());
				if (Player->GetViewTarget() != Camera.Get())
				{
					Player->SetViewTarget(Camera.Get());
				}
			}

			// A foot on the ground that moves along it slides. Nearer to the ground than 3 cm over where it stands, or
			// lower than the other, counts as on it.
			const FVector Now[2] = { Mesh->GetSocketLocation(TEXT("ball_l")), Mesh->GetSocketLocation(TEXT("ball_r")) };
			if (bHaveFeet && DeltaTime > 0.0f)
			{
				const int32 Lower = Now[0].Z < Now[1].Z ? 0 : 1;
				const float Slide = (float)FVector::Dist2D(Now[Lower], Feet[Lower]) / DeltaTime;
				Slides.Add(Slide);
			}
			Feet[0] = Now[0];
			Feet[1] = Now[1];
			bHaveFeet = true;

			if (const APawn* const Target = Cast<APawn>(Npc->GetLookTarget()))
			{
				// The mannequin's face points along its head bone's Y; its reference pose says which way exactly.
				const FTransform Head = Mesh->GetSocketTransform(TEXT("head"));
				const FVector To = (Target->GetPawnViewLocation() - (Head.GetLocation() + FVector(0.0, 0.0, 8.0))).GetSafeNormal();
				LookError = FMath::RadiansToDegrees(FMath::Acos((float)FMath::Clamp(FVector::DotProduct(Head.GetUnitAxis(EAxis::Y), To), -1.0, 1.0)));
			}
			else
			{
				LookError = -1.0f;
			}

			UntilReport -= DeltaTime;
			if (UntilReport <= 0.0f)
			{
				UntilReport = 0.5f;
				Slides.Sort();
				const UVaesenNpcAnimInstance* const Anim = Cast<UVaesenNpcAnimInstance>(Mesh->GetAnimInstance());
				UE_LOG(LogVaesenNpcTest, Display, TEXT("watch %5.1f s: slide median %3.0f, worst %3.0f cm/s, look off %3.0f deg, %s"), Clock,
					Slides.IsEmpty() ? 0.0f : Slides[Slides.Num() / 2], Slides.IsEmpty() ? 0.0f : Slides.Last(), LookError, Anim ? *Anim->Describe() : TEXT("not animated as an NPC"));
				Slides.Reset();
			}

			UntilPicture -= DeltaTime;
			if (PictureEvery > 0.0f && UntilPicture <= 0.0f)
			{
				UntilPicture += PictureEvery;
				FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("NpcMovement") / FString::Printf(TEXT("%04d_%05.1f.png"), Picture++, Clock), false, false);
			}

			Left -= DeltaTime;
			if (Left <= 0.0f)
			{
				UE_LOG(LogVaesenNpcTest, Display, TEXT("watch: done"));
				return false;
			}
			return true;
		}
	};
}

static FAutoConsoleCommandWithWorldAndArgs GVaesenNpcTestDriveCommand(
	TEXT("Vaesen.Npc.TestDrive"),
	TEXT("Vaesen.Npc.TestDrive [wait]: puts an NPC in front of the first player after wait seconds and has it stand, look, turn, walk and stop (server)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		using namespace VaesenNpcTest;
		const TSharedRef<FDrive> Drive = MakeShared<FDrive>();
		const TWeakObjectPtr<UWorld> In = World;
		const TSharedRef<float> Wait = MakeShared<float>(Args.IsEmpty() ? 0.0f : FCString::Atof(*Args[0]));
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Drive, In, Wait](float DeltaTime)
		{
			if (Drive->Npc.IsValid())
			{
				return Drive->Tick(DeltaTime);
			}
			// Waits for a player, then for what loads with them.
			UWorld* const World = In.Get();
			const APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
			const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
			if (!Pawn)
			{
				return World != nullptr;
			}
			*Wait -= DeltaTime;
			const AGameModeBase* const GameMode = World->GetAuthGameMode();
			if (*Wait > 0.0f || !GameMode)
			{
				return GameMode != nullptr;
			}

			const FRotator Facing(0.0, Pawn->GetActorRotation().Yaw + 180.0, 0.0);
			const FVector Location = Pawn->GetActorLocation() + Facing.RotateVector(FVector(330.0, 130.0, 0.0));
			const FRotator Rotation = Facing;
			FActorSpawnParameters Params;
			Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
			AVaesenPlayerCharacter* const Npc = Cast<AVaesenPlayerCharacter>(World->SpawnActor(GameMode->DefaultPawnClass, &Location, &Rotation, Params));
			if (!Npc)
			{
				return false;
			}
			Npc->SetNpcId(TestNpc);
			Npc->SpawnDefaultController();
			Npc->ApplyGeneratedAppearance(7);
			Drive->World = World;
			Drive->Npc = Npc;
			Drive->Yaw = (float)Rotation.Yaw;
			Drive->Begin();
			return true;
		}));
	}));

static FAutoConsoleCommandWithWorldAndArgs GVaesenNpcTestWatchCommand(
	TEXT("Vaesen.Npc.TestWatch"),
	TEXT("Vaesen.Npc.TestWatch [seconds] [picture every]: follows the test NPC with a camera, logs how its feet and head do, takes pictures to Saved/NpcMovement (client)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		using namespace VaesenNpcTest;
		const TSharedRef<FWatch> Watch = MakeShared<FWatch>();
		Watch->World = World;
		Watch->Left = Args.Num() > 0 ? FCString::Atof(*Args[0]) : 60.0f;
		Watch->PictureEvery = Args.Num() > 1 ? FCString::Atof(*Args[1]) : 0.0f;
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Watch](float DeltaTime) { return Watch->Tick(DeltaTime); }));
	}));

#endif
