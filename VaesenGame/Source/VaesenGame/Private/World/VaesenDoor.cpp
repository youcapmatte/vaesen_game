#include "World/VaesenDoor.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Components/SceneComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/CollisionProfile.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Net/UnrealNetwork.h"

#define LOCTEXT_NAMESPACE "VaesenDoor"

AVaesenDoor::AVaesenDoor()
{
	PrimaryActorTick.bCanEverTick = true;
	PrimaryActorTick.bStartWithTickEnabled = false;
	bReplicates = true;
	// Most doors are never touched: nothing is sent for one until it changes.
	NetDormancy = DORM_Initial;

	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Hinge"));

	// Blocks Visibility, so the interaction trace finds it.
	DoorMesh = CreateDefaultSubobject<UStaticMeshComponent>(TEXT("Door"));
	DoorMesh->SetupAttachment(RootComponent);
	DoorMesh->SetMobility(EComponentMobility::Movable);
	DoorMesh->SetCollisionProfileName(UCollisionProfile::BlockAllDynamic_ProfileName);

	InteractionComponent = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("InteractionComponent"));
	InteractionComponent->SetupAttachment(RootComponent);
	InteractionComponent->SetRelativeLocation(FVector(60.0, 0.0, 130.0));
	InteractionComponent->InteractableName = LOCTEXT("Door", "Door");
	InteractionComponent->ActionText = LOCTEXT("Open", "Open");
	InteractionComponent->InteractionDistance = 250.0f;
}

void AVaesenDoor::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenDoor, bOpen);
	DOREPLIFETIME(AVaesenDoor, bLocked);
}

void AVaesenDoor::BeginPlay()
{
	Super::BeginPlay();

	if (!DoorName.IsEmpty())
	{
		InteractionComponent->InteractableName = DoorName;
	}
	// Once only: where the map is loaded in parts, this runs again when the player comes back.
	InteractionComponent->OnInteract.AddUniqueDynamic(this, &AVaesenDoor::OnUsed);

	// As it was saved in the map: already there, without a swing.
	Swing = bOpen ? 1.0f : 0.0f;
	DoorMesh->SetRelativeRotation(FRotator(0.0, OpenAngle * Swing, 0.0));
	ShowState();
}

void AVaesenDoor::OnUsed(AVaesenPlayerCharacter* Character)
{
	if (!bLocked)
	{
		SetOpen(!bOpen);
	}
}

void AVaesenDoor::SetOpen(bool bNewOpen)
{
	bNewOpen = bNewOpen && !bLocked;
	if (!HasAuthority() || bOpen == bNewOpen)
	{
		return;
	}
	FlushNetDormancy();
	bOpen = bNewOpen;
	ShowState();
}

void AVaesenDoor::SetLocked(bool bNewLocked)
{
	if (!HasAuthority() || bLocked == bNewLocked)
	{
		return;
	}
	FlushNetDormancy();
	bLocked = bNewLocked;
	bOpen = bOpen && !bLocked;
	ShowState();
}

void AVaesenDoor::OnRep_State()
{
	ShowState();
}

void AVaesenDoor::ShowState()
{
	InteractionComponent->SetActionText(bLocked ? LOCTEXT("Locked", "Locked") : bOpen ? LOCTEXT("Close", "Close") : LOCTEXT("Open", "Open"));
	SetActorTickEnabled(true);
}

void AVaesenDoor::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);

	const float Target = bOpen ? 1.0f : 0.0f;
	Swing = SwingSeconds > KINDA_SMALL_NUMBER ? FMath::FInterpConstantTo(Swing, Target, DeltaSeconds, 1.0f / SwingSeconds) : Target;
	DoorMesh->SetRelativeRotation(FRotator(0.0, OpenAngle * FMath::SmoothStep(0.0f, 1.0f, Swing), 0.0));
	if (FMath::IsNearlyEqual(Swing, Target))
	{
		SetActorTickEnabled(false);
	}
}

#undef LOCTEXT_NAMESPACE
