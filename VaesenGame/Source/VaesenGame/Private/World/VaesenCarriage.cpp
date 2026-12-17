#include "World/VaesenCarriage.h"

#include "Camera/CameraComponent.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/CapsuleComponent.h"
#include "Components/SceneComponent.h"
#include "Components/SkeletalMeshComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/StaticMesh.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "EnhancedInputComponent.h"
#include "GameFramework/Controller.h"
#include "GameFramework/SpringArmComponent.h"
#include "InputActionValue.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/PlayerState.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Materials/MaterialInterface.h"
#include "Net/UnrealNetwork.h"
#include "UObject/ConstructorHelpers.h"

#define LOCTEXT_NAMESPACE "VaesenCarriage"

namespace VaesenCarriage
{
	/** The carriage's own middle is between the cab and the horse: its blocks are laid out from the cab's doorway. */
	constexpr double Shift = -90.0;
	constexpr float CapsuleRadius = 110.0f;
	constexpr float CapsuleHalfHeight = 130.0f;
	constexpr float WheelRadius = 55.0f;
	/** A standing character's middle above what it stands on. */
	constexpr double Standing = 96.0;
	constexpr double CabFloor = 75.0;
	constexpr double Footboard = 112.0;
}

// ---------------------------------------------------------------- The look

FVaesenCarriageLook::FVaesenCarriageLook()
{
	static ConstructorHelpers::FObjectFinder<UStaticMesh> CubeFinder(TEXT("/Engine/BasicShapes/Cube"));
	static ConstructorHelpers::FObjectFinder<UStaticMesh> CylinderFinder(TEXT("/Engine/BasicShapes/Cylinder"));
	// The grey-box colours the maps are built in.
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> WoodFinder(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_Wood"));
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> RoofFinder(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_Roof"));
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> DarkFinder(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_DeadWood"));
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> IronFinder(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_Iron"));
	Cube = CubeFinder.Object;
	Cylinder = CylinderFinder.Object;
	Wood = WoodFinder.Object;
	Roof = RoofFinder.Object;
	Dark = DarkFinder.Object;
	Iron = IronFinder.Object;
}

UStaticMeshComponent* FVaesenCarriageLook::Block(AActor* Owner, USceneComponent* Parent, const TCHAR* Name, UStaticMesh* Shape, UMaterialInterface* Look,
	const FVector& Middle, const FVector& Size, const FRotator& Turned)
{
	UStaticMeshComponent* const Made = Owner->CreateDefaultSubobject<UStaticMeshComponent>(Name);
	Made->SetupAttachment(Parent);
	Made->SetStaticMesh(Shape);
	if (Look)
	{
		Made->SetMaterial(0, Look);
	}
	Made->SetRelativeLocation(Middle + FVector(VaesenCarriage::Shift, 0.0, 0.0));
	Made->SetRelativeRotation(Turned);
	// The shapes are a metre a side.
	Made->SetRelativeScale3D(Size / 100.0);
	// Seen by the interaction trace, in nobody's way: the capsule is what a carriage runs into things with.
	Made->SetCollisionEnabled(ECollisionEnabled::QueryOnly);
	Made->SetCollisionResponseToAllChannels(ECR_Ignore);
	Made->SetCollisionResponseToChannel(ECC_Visibility, ECR_Block);
	Made->SetCanEverAffectNavigation(false);
	return Made;
}

void FVaesenCarriageLook::Build(AActor* Owner, USceneComponent* Parent)
{
	// The cab: from x -160 to 50, 160 wide, its floor at 75 and its roof at 270. A doorway on each side.
	Block(Owner, Parent, TEXT("CabFloor"), Cube, Wood, FVector(-55.0, 0.0, 70.0), FVector(210.0, 160.0, 10.0));
	Block(Owner, Parent, TEXT("CabBack"), Cube, Wood, FVector(-157.0, 0.0, 172.5), FVector(6.0, 160.0, 195.0));
	Block(Owner, Parent, TEXT("CabFront"), Cube, Wood, FVector(47.0, 0.0, 172.5), FVector(6.0, 160.0, 195.0));
	Block(Owner, Parent, TEXT("CabRoof"), Cube, Roof, FVector(-55.0, 0.0, 275.0), FVector(226.0, 176.0, 10.0));
	int32 Number = 0;
	for (const double Side : { -77.0, 77.0 })
	{
		Block(Owner, Parent, *FString::Printf(TEXT("CabSideBack%d"), Number), Cube, Wood, FVector(-127.5, Side, 172.5), FVector(65.0, 6.0, 195.0));
		Block(Owner, Parent, *FString::Printf(TEXT("CabSideFront%d"), Number), Cube, Wood, FVector(17.5, Side, 172.5), FVector(65.0, 6.0, 195.0));
		Block(Owner, Parent, *FString::Printf(TEXT("CabOverDoor%d"), Number), Cube, Wood, FVector(-55.0, Side, 260.0), FVector(80.0, 6.0, 20.0));
		++Number;
	}
	// Two benches facing each other.
	Block(Owner, Parent, TEXT("BenchBack"), Cube, Dark, FVector(-134.0, 0.0, 97.5), FVector(40.0, 148.0, 45.0));
	Block(Owner, Parent, TEXT("BenchFront"), Cube, Dark, FVector(24.0, 0.0, 97.5), FVector(40.0, 148.0, 45.0));

	// The driver's box in front of the cab.
	Block(Owner, Parent, TEXT("BoxSeat"), Cube, Dark, FVector(72.0, 0.0, 135.0), FVector(40.0, 150.0, 50.0));
	Block(Owner, Parent, TEXT("BoxFootboard"), Cube, Wood, FVector(112.0, 0.0, 108.0), FVector(50.0, 150.0, 8.0));
	Block(Owner, Parent, TEXT("BoxFront"), Cube, Wood, FVector(138.0, 0.0, 135.0), FVector(5.0, 150.0, 60.0));

	// Wheels: on their sides, so that turning them about their own Z rolls them.
	Number = 0;
	for (const double Along : { -110.0, 70.0 })
	{
		for (const double Side : { -92.0, 92.0 })
		{
			Wheels.Add(Block(Owner, Parent, *FString::Printf(TEXT("Wheel%d"), Number++), Cylinder, Iron,
				FVector(Along, Side, VaesenCarriage::WheelRadius), FVector(VaesenCarriage::WheelRadius * 2.0, VaesenCarriage::WheelRadius * 2.0, 10.0), FRotator(0.0, 0.0, 90.0)));
		}
	}

	// The shafts and the horse between them.
	Number = 0;
	for (const double Side : { -42.0, 42.0 })
	{
		Block(Owner, Parent, *FString::Printf(TEXT("Shaft%d"), Number++), Cube, Wood, FVector(240.0, Side, 112.0), FVector(210.0, 6.0, 6.0));
	}
	Block(Owner, Parent, TEXT("HorseBody"), Cube, Dark, FVector(300.0, 0.0, 140.0), FVector(190.0, 55.0, 70.0));
	Block(Owner, Parent, TEXT("HorseNeck"), Cube, Dark, FVector(400.0, 0.0, 195.0), FVector(40.0, 32.0, 100.0), FRotator(-30.0, 0.0, 0.0));
	Block(Owner, Parent, TEXT("HorseHead"), Cube, Dark, FVector(440.0, 0.0, 232.0), FVector(60.0, 26.0, 30.0), FRotator(-20.0, 0.0, 0.0));
	Number = 0;
	for (const double Along : { 225.0, 375.0 })
	{
		for (const double Side : { -18.0, 18.0 })
		{
			Block(Owner, Parent, *FString::Printf(TEXT("HorseLeg%d"), Number++), Cube, Dark, FVector(Along, Side, 52.5), FVector(14.0, 14.0, 105.0));
		}
	}
}

FTransform FVaesenCarriageLook::SeatPlace(int32 Seat)
{
	using namespace VaesenCarriage;
	switch (Seat)
	{
	case 0: return FTransform(FRotator::ZeroRotator, FVector(Shift + 108.0, 0.0, Footboard + Standing));
	// By the back bench, looking ahead.
	case 1: return FTransform(FRotator::ZeroRotator, FVector(Shift - 100.0, -38.0, CabFloor + Standing));
	case 2: return FTransform(FRotator::ZeroRotator, FVector(Shift - 100.0, 38.0, CabFloor + Standing));
	// By the front bench, looking back.
	case 3: return FTransform(FRotator(0.0, 180.0, 0.0), FVector(Shift - 10.0, -38.0, CabFloor + Standing));
	default: return FTransform(FRotator(0.0, 180.0, 0.0), FVector(Shift - 10.0, 38.0, CabFloor + Standing));
	}
}

// ---------------------------------------------------------------- The carriage

AVaesenCarriage::AVaesenCarriage()
{
	PrimaryActorTick.bCanEverTick = true;
	bReplicates = true;
	SetReplicatingMovement(true);
	SetNetUpdateFrequency(30.0f);
	// Its driver possesses it; without one it stands (or rolls to a stop) by itself.
	AutoPossessAI = EAutoPossessAI::Disabled;
	AIControllerClass = nullptr;
	bUseControllerRotationYaw = false;

	GetCapsuleComponent()->InitCapsuleSize(VaesenCarriage::CapsuleRadius, VaesenCarriage::CapsuleHalfHeight);

	UCharacterMovementComponent* const Movement = GetCharacterMovement();
	Movement->bRunPhysicsWithNoController = true;
	Movement->bOrientRotationToMovement = false;
	// It turns towards where the driver looks, as fast as Tick lets it (not at all standing still).
	Movement->bUseControllerDesiredRotation = true;
	Movement->RotationRate = FRotator(0.0, 0.0, 0.0);
	Movement->MaxWalkSpeed = TopSpeed;
	Movement->MaxAcceleration = 450.0f;
	Movement->BrakingDecelerationWalking = 600.0f;
	Movement->GroundFriction = 4.0f;
	Movement->MaxStepHeight = 45.0f;
	Movement->SetWalkableFloorAngle(38.0f);
	Movement->bCanWalkOffLedges = true;

	// Everything hangs on the (empty) mesh: that is what the movement component moves smoothly on other machines.
	USkeletalMeshComponent* const Body = GetMesh();
	Body->SetRelativeLocation(FVector(0.0, 0.0, -VaesenCarriage::CapsuleHalfHeight));

	FVaesenCarriageLook Look;
	Look.Build(this, Body);
	Wheels = Look.Wheels;

	for (int32 Seat = 0; Seat < FVaesenCarriageLook::SeatCount; ++Seat)
	{
		USceneComponent* const Place = CreateDefaultSubobject<USceneComponent>(*FString::Printf(TEXT("Seat%d"), Seat));
		Place->SetupAttachment(Body);
		Place->SetRelativeTransform(FVaesenCarriageLook::SeatPlace(Seat));
		Seats.Add(Place);
	}
	Riders.SetNum(FVaesenCarriageLook::SeatCount);

	// The driver's view: from behind and above, turning with the mouse.
	CameraBoom = CreateDefaultSubobject<USpringArmComponent>(TEXT("CameraBoom"));
	CameraBoom->SetupAttachment(RootComponent);
	CameraBoom->TargetArmLength = 900.0f;
	CameraBoom->SocketOffset = FVector(0.0, 0.0, 220.0);
	CameraBoom->bUsePawnControlRotation = true;
	CameraBoom->bDoCollisionTest = true;
	FollowCamera = CreateDefaultSubobject<UCameraComponent>(TEXT("FollowCamera"));
	FollowCamera->SetupAttachment(CameraBoom, USpringArmComponent::SocketName);
	FollowCamera->bUsePawnControlRotation = false;

	DriveInteraction = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("DriveInteraction"));
	DriveInteraction->SetupAttachment(Body);
	DriveInteraction->SetRelativeLocation(FVector(VaesenCarriage::Shift + 110.0, 0.0, 200.0));
	DriveInteraction->InteractableName = LOCTEXT("Carriage", "Carriage");
	DriveInteraction->ActionText = LOCTEXT("Drive", "Drive");
	DriveInteraction->Description = LOCTEXT("DriveHow", "Forward drives, the view steers; jump steps down.");
	DriveInteraction->InteractionDistance = 320.0f;

	RideInteraction = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("RideInteraction"));
	RideInteraction->SetupAttachment(Body);
	RideInteraction->SetRelativeLocation(FVector(VaesenCarriage::Shift - 55.0, 0.0, 215.0));
	RideInteraction->InteractableName = LOCTEXT("Carriage", "Carriage");
	RideInteraction->ActionText = LOCTEXT("Ride", "Sit inside");
	RideInteraction->Description = LOCTEXT("RideHow", "Jump steps down.");
	RideInteraction->InteractionDistance = 320.0f;
}

void AVaesenCarriage::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenCarriage, Riders);
}

void AVaesenCarriage::BeginPlay()
{
	Super::BeginPlay();
	GetCharacterMovement()->MaxWalkSpeed = TopSpeed;
	// Once only: where the map is loaded in parts, this runs again when the player comes back.
	DriveInteraction->OnInteract.AddUniqueDynamic(this, &AVaesenCarriage::OnDriveUsed);
	RideInteraction->OnInteract.AddUniqueDynamic(this, &AVaesenCarriage::OnRideUsed);
	EmptySince = GetWorld()->GetTimeSeconds();
}

void AVaesenCarriage::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
	// A carriage with people in it only goes when its driver leaves the game (their pawn, this, goes with them).
	if (HasAuthority() && EndPlayReason == EEndPlayReason::Destroyed)
	{
		const TArray<TObjectPtr<AVaesenPlayerCharacter>> Sitting = Riders;
		for (int32 Seat = 0; Seat < Sitting.Num(); ++Seat)
		{
			AVaesenPlayerCharacter* const Rider = Sitting[Seat];
			if (!IsValid(Rider))
			{
				continue;
			}

			if (Seat == 0)
			{
				// The driver's character goes with its player (and saves what it carries as it does).
				Riders[0] = nullptr;
				Rider->SetSeat(nullptr, 0);
				Rider->Destroy();
			}
			else
			{
				Leave(Rider);
			}
		}
	}
	Super::EndPlay(EndPlayReason);
}

void AVaesenCarriage::SetupPlayerInputComponent(UInputComponent* PlayerInputComponent)
{
	Super::SetupPlayerInputComponent(PlayerInputComponent);

	UEnhancedInputComponent* const EnhancedInput = Cast<UEnhancedInputComponent>(PlayerInputComponent);
	// The keys are the player character's: its Blueprint has the input actions. The driver's, or any (they are all of
	// the one Blueprint) if this machine has not heard yet who drives.
	const AVaesenPlayerCharacter* Keys = Riders.IsValidIndex(0) ? Riders[0].Get() : nullptr;
	for (TActorIterator<AVaesenPlayerCharacter> It(GetWorld()); It && !(Keys && Keys->GetMoveAction()); ++It)
	{
		Keys = *It;
	}
	if (!EnhancedInput || !Keys)
	{
		return;
	}

	if (Keys->GetMoveAction())
	{
		EnhancedInput->BindAction(Keys->GetMoveAction(), ETriggerEvent::Triggered, this, &AVaesenCarriage::Move);
	}
	if (Keys->GetLookAction())
	{
		EnhancedInput->BindAction(Keys->GetLookAction(), ETriggerEvent::Triggered, this, &AVaesenCarriage::Look);
	}
	if (Keys->GetZoomAction())
	{
		EnhancedInput->BindAction(Keys->GetZoomAction(), ETriggerEvent::Triggered, this, &AVaesenCarriage::Zoom);
	}
	if (Keys->GetJumpAction())
	{
		EnhancedInput->BindAction(Keys->GetJumpAction(), ETriggerEvent::Started, this, &AVaesenCarriage::StepDown);
	}
}

void AVaesenCarriage::Move(const FInputActionValue& Value)
{
	const FVector2D Input = Value.Get<FVector2D>();
	// Forward at the horse's pace, backing slowly.
	if (!FMath::IsNearlyZero(Input.Y))
	{
		AddMovementInput(GetActorForwardVector(), Input.Y > 0.0 ? Input.Y : Input.Y * 0.3);
	}
	// Left and right turn the view, and the carriage follows it.
	if (Controller && !FMath::IsNearlyZero(Input.X))
	{
		FRotator View = Controller->GetControlRotation();
		View.Yaw += Input.X * TurnRate * 1.5f * GetWorld()->GetDeltaSeconds();
		Controller->SetControlRotation(View);
	}
}

void AVaesenCarriage::Look(const FInputActionValue& Value)
{
	const FVector2D Input = Value.Get<FVector2D>();
	AddControllerYawInput(Input.X);
	AddControllerPitchInput(Input.Y);
}

void AVaesenCarriage::Zoom(const FInputActionValue& Value)
{
	CameraBoom->TargetArmLength = FMath::Clamp(CameraBoom->TargetArmLength - 80.0f * Value.Get<float>(), 400.0f, 1600.0f);
}

void AVaesenCarriage::StepDown()
{
	ServerStepDown();
}

void AVaesenCarriage::ServerStepDown_Implementation()
{
	if (IsValid(Riders[0]))
	{
		Leave(Riders[0]);
	}
}

USceneComponent* AVaesenCarriage::GetSeat(int32 Seat) const
{
	return Seats.IsValidIndex(Seat) ? Seats[Seat].Get() : nullptr;
}

bool AVaesenCarriage::HasRiders() const
{
	for (const AVaesenPlayerCharacter* const Rider : Riders)
	{
		if (IsValid(Rider))
		{
			return true;
		}
	}
	return false;
}

void AVaesenCarriage::OnDriveUsed(AVaesenPlayerCharacter* Character)
{
	Take(Character, 0, 0);
}

void AVaesenCarriage::OnRideUsed(AVaesenPlayerCharacter* Character)
{
	Take(Character, 1, FVaesenCarriageLook::SeatCount - 1);
}

void AVaesenCarriage::Take(AVaesenPlayerCharacter* Character, int32 FirstSeat, int32 LastSeat)
{
	if (!HasAuthority() || !IsValid(Character) || Character->IsSeated())
	{
		return;
	}

	for (int32 Seat = FirstSeat; Seat <= LastSeat; ++Seat)
	{
		if (!IsValid(Riders[Seat]))
		{
			AController* const Player = Character->GetController();
			if (Seat == 0 && !Player)
			{
				return;
			}
			Riders[Seat] = Character;
			Character->SetSeat(this, Seat);
			if (Seat == 0)
			{
				// The reins: the player is the carriage now, looking the way it faces.
				Player->Possess(this);
				Player->SetControlRotation(FRotator(-10.0, GetActorRotation().Yaw, 0.0));
			}
			return;
		}
	}
}

void AVaesenCarriage::Leave(AVaesenPlayerCharacter* Character)
{
	if (!HasAuthority() || !Character)
	{
		return;
	}

	const int32 Seat = Riders.IndexOfByKey(Character);
	if (Seat == INDEX_NONE)
	{
		return;
	}

	Riders[Seat] = nullptr;
	Character->SetSeat(nullptr, 0);
	// The driver is their own character again.
	AController* const Player = Seat == 0 ? GetController() : nullptr;
	if (Player)
	{
		Player->Possess(Character);
	}

	// Down beside the carriage: on the side of the seat, or the other if there is something there.
	const FTransform Place = FVaesenCarriageLook::SeatPlace(Seat);
	const double Side = Place.GetLocation().Y < 0.0 ? -1.0 : 1.0;
	const FRotator Facing(0.0, GetActorRotation().Yaw, 0.0);
	const FVector Feet = GetActorLocation() - FVector(0.0, 0.0, VaesenCarriage::CapsuleHalfHeight);
	for (const double Way : { Side, -Side })
	{
		FVector Spot = Feet + Facing.RotateVector(FVector(Place.GetLocation().X, Way * 190.0, 110.0));
		if (GetWorld()->FindTeleportSpot(Character, Spot, Facing))
		{
			Character->TeleportTo(Spot, Facing, false, true);
			return;
		}
	}
	Character->TeleportTo(GetActorLocation() + FVector(0.0, 0.0, 320.0), Facing, false, true);
}

void AVaesenCarriage::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);

	const FVector Ahead = GetActorForwardVector();
	const float Speed = FVector::DotProduct(GetVelocity(), Ahead);

	// Wheels roll on every machine that shows them.
	if (GetNetMode() != NM_DedicatedServer && !FMath::IsNearlyZero(Speed))
	{
		const float Degrees = FMath::RadiansToDegrees(Speed * DeltaSeconds / VaesenCarriage::WheelRadius);
		for (UStaticMeshComponent* const Wheel : Wheels)
		{
			if (Wheel)
			{
				Wheel->AddLocalRotation(FRotator(0.0, -Degrees, 0.0));
			}
		}
	}

	// It turns only as it rolls: the driver's machine and the server each work this out from the same speed.
	GetCharacterMovement()->RotationRate.Yaw = TurnRate * FMath::Clamp((FMath::Abs(Speed) - 20.0f) / 250.0f, 0.0f, 1.0f);

	if (!HasAuthority())
	{
		return;
	}

	const double Now = GetWorld()->GetTimeSeconds();
	// Riders who are gone (left the game) free their seats.
	for (TObjectPtr<AVaesenPlayerCharacter>& Rider : Riders)
	{
		if (Rider && !IsValid(Rider))
		{
			Rider = nullptr;
		}
	}
	if (HasRiders())
	{
		EmptySince = Now;
	}
	else if (Now - EmptySince > EmptyLifetime)
	{
		Destroy();
	}
}

// ---------------------------------------------------------------- The stand

AVaesenCarriageStand::AVaesenCarriageStand()
{
	bReplicates = false;
	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));

	FVaesenCarriageLook Look;
	Look.Build(this, RootComponent);

	InteractionComponent = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("InteractionComponent"));
	InteractionComponent->SetupAttachment(RootComponent);
	InteractionComponent->SetRelativeLocation(FVector(VaesenCarriage::Shift + 20.0, 0.0, 300.0));
	InteractionComponent->InteractableName = LOCTEXT("Stand", "Carriage stand");
	InteractionComponent->ActionText = LOCTEXT("Take", "Take a carriage");
	InteractionComponent->Description = LOCTEXT("TakeHow", "A carriage of your own is brought round. Others can ride in it.");
	InteractionComponent->InteractionDistance = 350.0f;
}

void AVaesenCarriageStand::BeginPlay()
{
	Super::BeginPlay();
	// Once only: where the map is loaded in parts, this runs again when the player comes back.
	InteractionComponent->OnInteract.AddUniqueDynamic(this, &AVaesenCarriageStand::OnUsed);
}

void AVaesenCarriageStand::OnUsed(AVaesenPlayerCharacter* Character)
{
	UWorld* const World = GetWorld();
	if (!HasAuthority() || !World || !IsValid(Character) || Character->IsSeated())
	{
		return;
	}

	// The one they had goes, unless someone sits in it; and with too many about, the one longest left alone.
	APlayerState* const Hirer = Character->GetPlayerState();
	TArray<AVaesenCarriage*> Others;
	for (TActorIterator<AVaesenCarriage> It(World); It; ++It)
	{
		if (Hirer && It->Hirer == Hirer && !It->HasRiders())
		{
			It->Destroy();
		}
		else
		{
			Others.Add(*It);
		}
	}
	for (int32 Index = 0; Others.Num() >= MostCarriages && Index < Others.Num(); ++Index)
	{
		if (!Others[Index]->HasRiders())
		{
			Others[Index]->Destroy();
			Others.RemoveAt(Index--);
		}
	}

	// The first free place in the row ahead of the stand.
	const FRotator Facing(0.0, GetActorRotation().Yaw, 0.0);
	const FCollisionShape Room = FCollisionShape::MakeSphere(260.0f);
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenCarriageStand), false, this);
	for (int32 Place = 1; Place <= Places; ++Place)
	{
		FVector Spot = GetActorLocation() + Facing.RotateVector(FVector(PlaceSpacing * Place, 0.0, 0.0));
		// Down onto the ground there.
		FHitResult Ground;
		if (!World->LineTraceSingleByChannel(Ground, Spot + FVector(0.0, 0.0, 1500.0), Spot - FVector(0.0, 0.0, 3000.0), ECC_WorldStatic, Params))
		{
			continue;
		}
		Spot = Ground.ImpactPoint + FVector(0.0, 0.0, VaesenCarriage::CapsuleHalfHeight + 300.0);
		if (World->OverlapAnyTestByChannel(Spot, FQuat::Identity, ECC_Pawn, Room, Params))
		{
			continue;
		}

		FActorSpawnParameters Spawn;
		Spawn.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
		Spot.Z = Ground.ImpactPoint.Z + VaesenCarriage::CapsuleHalfHeight + 10.0;
		if (AVaesenCarriage* const Carriage = World->SpawnActor<AVaesenCarriage>(AVaesenCarriage::StaticClass(), Spot, Facing, Spawn))
		{
			Carriage->Hirer = Hirer;
		}
		return;
	}
}

#undef LOCTEXT_NAMESPACE
