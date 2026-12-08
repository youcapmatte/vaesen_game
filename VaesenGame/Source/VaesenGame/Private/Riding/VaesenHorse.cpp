#include "Riding/VaesenHorse.h"

#include "Animation/AnimSequence.h"
#include "Animation/BlendSpace.h"
#include "Characters/VaesenCharacterMovementComponent.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/BoxComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/SkeletalMeshComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/StaticMesh.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Riding/VaesenRidingAnimInstance.h"
#include "UObject/ConstructorHelpers.h"

namespace
{
	// A Nordic horse: about 150 cm at the withers, 220 cm nose to tail.
	constexpr float HorseCapsuleRadius = 45.0f;
	constexpr float HorseCapsuleHalfHeight = 80.0f;

	// The Horse Animset horse: its saddle's seat is this far in front of its root bone, and its body reaches from
	// 56 cm behind the root to 190 cm in front.
	constexpr float SaddleForwardOfRoot = 32.0f;

	// The jump animation comes in over this long, and goes out into the stride over this long (seconds).
	constexpr float LeapBlendIn = 0.12f;
	constexpr float LeapBlendOut = 0.3f;
	// A jump starts this long before the hooves leave the ground in the animation: the last of the push.
	constexpr float LeapLeadIn = 0.08f;
	// Off an edge the fall is only shown once it has lasted this long (a dip in the ground is not a fall).
	constexpr float FallDelay = 0.15f;
	// Until the ground is there the animation waits this far through its time in the air, legs reaching down.
	constexpr float LeapHoldFraction = 0.85f;
}

AVaesenHorse::AVaesenHorse()
{
	GetCapsuleComponent()->InitCapsuleSize(HorseCapsuleRadius, HorseCapsuleHalfHeight);

	// Nobody drives a riderless horse, but it still stands on the ground (and falls to it where it is left).
	AutoPossessAI = EAutoPossessAI::Disabled;
	bUseControllerRotationYaw = false;
	GetCharacterMovement()->bRunPhysicsWithNoController = true;
	// A camera passes through a horse rather than jumping in front of it (the rider's own, getting off, above all).
	GetCapsuleComponent()->SetCollisionResponseToChannel(ECC_Camera, ECR_Ignore);

	// The body: feet at the bottom of the capsule, facing along the actor (meshes face sideways), and set back so that
	// the saddle's seat is over the middle of the capsule: the rider's animations are made around that point, and
	// the rider's capsule stands there while riding. It animates itself (no animation Blueprint), and its tack
	// follows its pose.
	USkeletalMeshComponent* const Body = GetMesh();
	Body->SetRelativeLocationAndRotation(FVector(-SaddleForwardOfRoot, 0.0f, -HorseCapsuleHalfHeight), FRotator(0.0f, -90.0f, 0.0f));
	Body->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Body->SetAnimInstanceClass(UVaesenRidingAnimInstance::StaticClass());
	const auto AddTack = [this, Body](FName Name)
	{
		USkeletalMeshComponent* const Tack = CreateDefaultSubobject<USkeletalMeshComponent>(Name);
		Tack->SetupAttachment(Body);
		Tack->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		Tack->SetGenerateOverlapEvents(false);
		Tack->SetCanEverAffectNavigation(false);
		return Tack;
	};
	Saddle = AddTack(TEXT("Saddle"));
	Reins = AddTack(TEXT("Reins"));

	// The look hits this, not the capsule (pawn capsules let looks through): the whole body, nose to tail. The
	// capsule is under the saddle, so most of the horse is in front of it.
	InteractionBounds = CreateDefaultSubobject<UBoxComponent>(TEXT("InteractionBounds"));
	InteractionBounds->SetupAttachment(RootComponent);
	InteractionBounds->SetRelativeLocation(FVector(67.0f - SaddleForwardOfRoot, 0.0f, 20.0f));
	InteractionBounds->SetBoxExtent(FVector(125.0f, 35.0f, 100.0f));
	InteractionBounds->SetCollisionEnabled(ECollisionEnabled::QueryOnly);
	InteractionBounds->SetCollisionObjectType(ECC_WorldDynamic);
	InteractionBounds->SetCollisionResponseToAllChannels(ECR_Ignore);
	InteractionBounds->SetCollisionResponseToChannel(ECC_Visibility, ECR_Block);
	InteractionBounds->SetGenerateOverlapEvents(false);
	InteractionBounds->SetCanEverAffectNavigation(false);
	// Never drawn: it is only there for the look to hit.
	InteractionBounds->SetHiddenInGame(true);

	Interaction = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("Interaction"));
	Interaction->SetupAttachment(RootComponent);
	Interaction->SetRelativeLocation(FVector(0.0f, 0.0f, HorseCapsuleHalfHeight + 50.0f));
	Interaction->InteractableName = NSLOCTEXT("VaesenRiding", "Horse", "Horse");
	Interaction->ActionText = NSLOCTEXT("VaesenRiding", "Ride", "Ride");
	Interaction->InteractionDistance = 250.0f;

	// The block horse: body, neck and head, four legs. Looks only.
	Placeholder = CreateDefaultSubobject<USceneComponent>(TEXT("Placeholder"));
	Placeholder->SetupAttachment(RootComponent);
	Placeholder->SetRelativeLocation(FVector(0.0f, 0.0f, -HorseCapsuleHalfHeight));
	static ConstructorHelpers::FObjectFinder<UStaticMesh> Cube(TEXT("/Engine/BasicShapes/Cube"));
	const auto AddBlock = [this](FName Name, const FVector& Centre, const FVector& Size, const FRotator& Rotation = FRotator::ZeroRotator)
	{
		UStaticMeshComponent* const Block = CreateDefaultSubobject<UStaticMeshComponent>(Name);
		Block->SetupAttachment(Placeholder);
		Block->SetStaticMesh(Cube.Object);
		Block->SetRelativeLocation(Centre);
		Block->SetRelativeRotation(Rotation);
		// The engine's cube is one metre a side.
		Block->SetRelativeScale3D(Size / 100.0f);
		Block->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		Block->SetGenerateOverlapEvents(false);
		Block->SetCanEverAffectNavigation(false);
	};
	AddBlock(TEXT("PlaceholderBody"), FVector(0.0f, 0.0f, 115.0f), FVector(150.0f, 45.0f, 55.0f));
	AddBlock(TEXT("PlaceholderNeck"), FVector(85.0f, 0.0f, 160.0f), FVector(70.0f, 25.0f, 30.0f), FRotator(50.0f, 0.0f, 0.0f));
	AddBlock(TEXT("PlaceholderHead"), FVector(120.0f, 0.0f, 180.0f), FVector(50.0f, 20.0f, 22.0f), FRotator(-35.0f, 0.0f, 0.0f));
	AddBlock(TEXT("PlaceholderLegFL"), FVector(60.0f, -15.0f, 45.0f), FVector(12.0f, 12.0f, 90.0f));
	AddBlock(TEXT("PlaceholderLegFR"), FVector(60.0f, 15.0f, 45.0f), FVector(12.0f, 12.0f, 90.0f));
	AddBlock(TEXT("PlaceholderLegBL"), FVector(-60.0f, -15.0f, 45.0f), FVector(12.0f, 12.0f, 90.0f));
	AddBlock(TEXT("PlaceholderLegBR"), FVector(-60.0f, 15.0f, 45.0f), FVector(12.0f, 12.0f, 90.0f));
}

void AVaesenHorse::OnConstruction(const FTransform& Transform)
{
	Super::OnConstruction(Transform);
	UpdatePlaceholder();
	Saddle->SetLeaderPoseComponent(GetMesh());
	Reins->SetLeaderPoseComponent(GetMesh());
}

void AVaesenHorse::BeginPlay()
{
	Super::BeginPlay();
	UpdatePlaceholder();
	Saddle->SetLeaderPoseComponent(GetMesh());
	Reins->SetLeaderPoseComponent(GetMesh());
	Interaction->OnInteract.AddUniqueDynamic(this, &AVaesenHorse::HandleInteract);

	if (UVaesenRidingAnimInstance* const Animation = Cast<UVaesenRidingAnimInstance>(GetMesh()->GetAnimInstance()))
	{
		Animation->SetAnimations(HorseLocomotion, HorseIdle);
	}
	// The body is posed from what this actor works out in its tick.
	GetMesh()->AddTickPrerequisiteActor(this);
	LastYaw = GetActorRotation().Yaw;
	// Horses side by side don't shift their weight in step.
	AnimState.IdleTime = FMath::FRandRange(0.0f, 10.0f);
}

void AVaesenHorse::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
	// A horse that is taken away sets its rider down first. (Clients hear it from the rider's mount state.)
	if (Rider && HasAuthority() && EndPlayReason == EEndPlayReason::Destroyed)
	{
		Rider->Dismount(true);
	}
	Super::EndPlay(EndPlayReason);
}

void AVaesenHorse::UpdatePlaceholder()
{
	Placeholder->SetVisibility(GetMesh()->GetSkeletalMeshAsset() == nullptr, true);
}

void AVaesenHorse::HandleInteract(AVaesenPlayerCharacter* Character)
{
	// Server (OnInteract only happens there).
	if (Character)
	{
		Character->MountHorse(this);
	}
}

FVector AVaesenHorse::GetVelocity() const
{
	return Rider ? Rider->GetVelocity() : Super::GetVelocity();
}

EVaesenGait AVaesenHorse::GetGait() const
{
	const UVaesenCharacterMovementComponent* const RiderMovement = Rider ? Cast<UVaesenCharacterMovementComponent>(Rider->GetCharacterMovement()) : nullptr;
	return RiderMovement ? RiderMovement->GetGait() : EVaesenGait::Walk;
}

void AVaesenHorse::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	if (GetNetMode() != NM_DedicatedServer)
	{
		UpdateAnimation(DeltaSeconds);
	}
}

void AVaesenHorse::UpdateLeap(float DeltaSeconds, float Speed)
{
	const UCharacterMovementComponent* const RiderMovement = Rider ? Rider->GetCharacterMovement() : nullptr;
	const bool bInAir = RiderMovement && RiderMovement->IsFalling();
	AirTime = bInAir ? AirTime + DeltaSeconds : 0.0f;

	// Into the air: a jump at once, a fall once it is one. (Also a new jump out of the last one's landing.)
	const bool bRising = bInAir && Rider->GetVelocity().Z > 100.0f;
	if (bInAir && Jumps.Num() > 0 && (LeapIndex == INDEX_NONE || bLeapLanded) && (bRising || AirTime > FallDelay))
	{
		LeapIndex = 0;
		for (int32 Index = 1; Index < Jumps.Num(); ++Index)
		{
			if (Speed >= Jumps[Index].MinSpeed)
			{
				LeapIndex = Index;
			}
		}
		const FVaesenMountJump& Jump = Jumps[LeapIndex];
		LeapTime = bRising ? FMath::Max(Jump.TakeoffTime - LeapLeadIn, 0.0f) : FMath::Lerp(Jump.TakeoffTime, Jump.LandTime, 0.5f);
		LeapAge = 0.0f;
		bLeapLanded = false;
	}

	const UAnimSequence* const Animation = Jumps.IsValidIndex(LeapIndex) ? Jumps[LeapIndex].Horse.Get() : nullptr;
	if (!Animation)
	{
		LeapIndex = INDEX_NONE;
		LeapWeight = 0.0f;
		return;
	}
	const FVaesenMountJump& Jump = Jumps[LeapIndex];
	const float Length = Animation->GetPlayLength();
	LeapAge += DeltaSeconds;

	if (!bLeapLanded && !bInAir)
	{
		bLeapLanded = true;
	}
	if (!bLeapLanded)
	{
		// Through the air as long as the jump takes on flat ground, then waiting for the ground.
		const float Gravity = RiderMovement ? -RiderMovement->GetGravityZ() : 980.0f;
		const float FlatAirTime = Gravity > 1.0f ? 2.0f * Movement.JumpSpeed / Gravity : 1.0f;
		const float Rate = (Jump.LandTime - Jump.TakeoffTime) / FMath::Max(FlatAirTime, 0.1f);
		const float Hold = FMath::Lerp(Jump.TakeoffTime, Jump.LandTime, LeapHoldFraction);
		LeapTime = FMath::Max(LeapTime, FMath::Min(LeapTime + DeltaSeconds * Rate, Hold));
	}
	else
	{
		// Down: quickly to the landing if the ground came early, then on at the animation's own pace.
		LeapTime += DeltaSeconds * (LeapTime < Jump.LandTime ? 4.0f : 1.0f);
	}

	if (LeapTime >= Length)
	{
		LeapIndex = INDEX_NONE;
		LeapWeight = 0.0f;
		return;
	}
	LeapWeight = FMath::SmoothStep(0.0f, 1.0f, FMath::Min(LeapAge / LeapBlendIn, (Length - LeapTime) / LeapBlendOut));
}

FTransform AVaesenHorse::GetSeatBoneTransform(const UAnimSequence* Animation, float Time) const
{
	const USkeleton* const Skeleton = Animation ? Animation->GetSkeleton() : nullptr;
	const int32 BoneIndex = Skeleton ? Skeleton->GetReferenceSkeleton().FindBoneIndex(SeatBone) : INDEX_NONE;
	if (BoneIndex == INDEX_NONE)
	{
		return FTransform(FVector(0.0f, 0.0f, SeatBoneRestHeight));
	}
	const FAnimExtractContext At((double)Time);
	FTransform Bone;
	FTransform Root;
	Animation->GetBoneTransform(Bone, FSkeletonPoseBoneIndex(BoneIndex), At, false);
	Animation->GetBoneTransform(Root, FSkeletonPoseBoneIndex(0), At, false);
	return Bone * Root;
}

void AVaesenHorse::UpdateAnimation(float DeltaSeconds)
{
	UVaesenRidingAnimInstance* const HorseAnimation = Cast<UVaesenRidingAnimInstance>(GetMesh()->GetAnimInstance());
	if (!HorseAnimation || DeltaSeconds <= 0.0f)
	{
		return;
	}

	// How fast, and how hard it turns (from how fast it is actually turning, so every machine sees the same lean).
	const float Speed = GetVelocity().Size2D();
	const float Yaw = GetActorRotation().Yaw;
	const float YawRate = FMath::FindDeltaAngleDegrees(LastYaw, Yaw) / DeltaSeconds;
	LastYaw = Yaw;
	const float WantedTurn = Speed > 20.0f && Movement.TurnRate > 0.0f ? FMath::Clamp(YawRate / Movement.TurnRate, -1.0f, 1.0f) : 0.0f;
	AnimState.Speed = Speed;
	AnimState.Turn = FMath::FInterpTo(AnimState.Turn, WantedTurn, DeltaSeconds, 4.0f);
	AnimState.MoveAlpha = FMath::FInterpTo(AnimState.MoveAlpha, FMath::Clamp(Speed / FMath::Max(Movement.WalkSpeed * 0.8f, 1.0f), 0.0f, 1.0f), DeltaSeconds, 8.0f);
	AnimState.IdleTime += DeltaSeconds;

	// On through the stride, at the pace of the gaits blended here.
	const float CycleLength = UVaesenRidingAnimInstance::SampleLocomotion(HorseLocomotion, AnimState, AnimSamples, AnimTriangulationIndex);
	if (CycleLength > 0.0f && Speed > 5.0f)
	{
		AnimState.Phase = FMath::Frac(AnimState.Phase + DeltaSeconds / CycleLength);
	}

	// Where that puts the horse's back: up and down with the stride, and banked into a turn at speed. The saddle goes
	// with it, and so does whoever sits there (the rider's animations sit still and leave this to the horse).
	const FTransform Standing = HorseIdle
		? GetSeatBoneTransform(HorseIdle, FMath::Fmod(AnimState.IdleTime, FMath::Max(HorseIdle->GetPlayLength(), 0.01f)))
		: FTransform(FVector(0.0f, 0.0f, SeatBoneRestHeight));
	FVector MovingLocation = FVector::ZeroVector;
	FQuat MovingRotation(0.0, 0.0, 0.0, 0.0);
	float TotalWeight = 0.0f;
	for (const FBlendSampleData& Sample : AnimSamples)
	{
		if (Sample.Animation && Sample.TotalWeight > 0.0f)
		{
			const FTransform Seat = GetSeatBoneTransform(Sample.Animation, AnimState.Phase * Sample.Animation->GetPlayLength());
			const FQuat Rotation = Seat.GetRotation();
			const float Sign = (MovingRotation | Rotation) < 0.0 ? -1.0f : 1.0f;
			MovingLocation += Seat.GetTranslation() * Sample.TotalWeight;
			MovingRotation += Rotation * (Sign * Sample.TotalWeight);
			TotalWeight += Sample.TotalWeight;
		}
	}
	FTransform Seat = Standing;
	if (TotalWeight > UE_KINDA_SMALL_NUMBER)
	{
		const FTransform Moving(MovingRotation.GetNormalized(), MovingLocation / TotalWeight);
		Seat.Blend(Standing, Moving, FMath::Clamp(AnimState.MoveAlpha, 0.0f, 1.0f));
	}
	// A jump, over standing and moving: the back rises, tips up and comes down nose first.
	UpdateLeap(DeltaSeconds, Speed);
	const FVaesenMountJump* const Jump = Jumps.IsValidIndex(LeapIndex) ? &Jumps[LeapIndex] : nullptr;
	if (Jump && LeapWeight > 0.0f)
	{
		const FTransform Under = Seat;
		Seat.Blend(Under, GetSeatBoneTransform(Jump->Horse, LeapTime), LeapWeight);
	}
	HorseAnimation->SetLeap(Jump ? Jump->Horse.Get() : nullptr, LeapTime, LeapWeight);

	// As a move from where the back rests (the bone's standing turn, at its rest height), seen from the rider's mesh:
	// the two meshes face the same way, the rider's standing over the saddle.
	const FTransform Rest(Standing.GetRotation(), FVector(0.0f, 0.0f, SeatBoneRestHeight));
	FTransform RiderToHorse = FTransform::Identity;
	if (Rider)
	{
		RiderToHorse = Rider->GetMesh()->GetComponentTransform().GetRelativeTransform(GetMesh()->GetComponentTransform());
		RiderToHorse.SetRotation(FQuat::Identity);
		RiderToHorse.SetScale3D(FVector::OneVector);
	}
	AnimState.SeatDelta = RiderToHorse * Rest.Inverse() * Seat * RiderToHorse.Inverse();

	HorseAnimation->SetRideState(AnimState);

	// The rider moves with it, and once seated holds the reins: their ends go to the hands (as the rider's body was
	// last posed, a frame ago; in the horse's own space that is as good as now).
	UVaesenRidingAnimInstance* const RiderAnimation = Rider ? Rider->GetRidingAnimInstance() : nullptr;
	const USkeletalMeshComponent* const RiderBody = Rider ? Rider->GetVisibleBody() : nullptr;
	const bool bHoldsReins = RiderAnimation && RiderAnimation->IsSettled() && RiderBody && Reins->GetSkeletalMeshAsset();
	if (RiderAnimation)
	{
		RiderAnimation->SetRideState(AnimState);
		// The rider's animation of the same jump, at the same moment of it.
		UAnimSequence* const RiderJump = Jump ? Jump->Rider.Get() : nullptr;
		const float Scale = RiderJump && Jump->Horse ? RiderJump->GetPlayLength() / FMath::Max(Jump->Horse->GetPlayLength(), 0.01f) : 1.0f;
		RiderAnimation->SetLeap(RiderJump, LeapTime * Scale, LeapWeight);
	}
	ReinWeight = FMath::FInterpConstantTo(ReinWeight, bHoldsReins ? 1.0f : 0.0f, DeltaSeconds, 4.0f);
	if (bHoldsReins)
	{
		const FTransform& ToHorse = GetMesh()->GetComponentTransform();
		const auto Grip = [&](FName Hand, FName Finger)
		{
			const FVector Wrist = RiderBody->GetSocketLocation(Hand);
			const FVector Knuckle = RiderBody->DoesSocketExist(Finger) ? RiderBody->GetSocketLocation(Finger) : Wrist;
			return ToHorse.InverseTransformPosition(FMath::Lerp(Wrist, Knuckle, 0.7f));
		};
		HorseAnimation->SetPinnedBones(ReinBoneLeft, Grip(RiderHandLeft, RiderFingerLeft), ReinBoneRight, Grip(RiderHandRight, RiderFingerRight), ReinWeight);
	}
	else if (ReinWeight <= 0.0f)
	{
		HorseAnimation->SetPinnedBones(NAME_None, FVector::ZeroVector, NAME_None, FVector::ZeroVector, 0.0f);
	}
}

void AVaesenHorse::AcceptRider(AVaesenPlayerCharacter* InRider)
{
	if (!InRider)
	{
		return;
	}
	Rider = InRider;

	// Nothing of its own while ridden: the rider's capsule and movement stand in for it.
	Interaction->SetInteractionEnabled(false);
	SetActorEnableCollision(false);
	GetCharacterMovement()->StopMovementImmediately();
	GetCharacterMovement()->DisableMovement();

	// Under the rider, feet on the same ground.
	const UCapsuleComponent* const RiderCapsule = InRider->GetCapsuleComponent();
	AttachToComponent(InRider->GetCapsuleComponent(), FAttachmentTransformRules::SnapToTargetNotIncludingScale);
	SetActorRelativeLocation(FVector(0.0f, 0.0f,
		GetCapsuleComponent()->GetScaledCapsuleHalfHeight() - RiderCapsule->GetScaledCapsuleHalfHeight()));

	// Each frame: the rider moves, then the horse works out the ride, then both bodies are posed from it.
	AddTickPrerequisiteComponent(InRider->GetCharacterMovement());
	InRider->GetMesh()->AddTickPrerequisiteActor(this);
}

void AVaesenHorse::ReleaseRider(AVaesenPlayerCharacter* InRider)
{
	if (Rider != InRider)
	{
		return;
	}
	Rider = nullptr;
	LeapIndex = INDEX_NONE;
	LeapWeight = 0.0f;
	AirTime = 0.0f;

	if (InRider)
	{
		RemoveTickPrerequisiteComponent(InRider->GetCharacterMovement());
		InRider->GetMesh()->RemoveTickPrerequisiteActor(this);
	}
	DetachFromActor(FDetachmentTransformRules::KeepWorldTransform);
	SetActorEnableCollision(true);
	Interaction->SetInteractionEnabled(true);
	if (HasAuthority())
	{
		// Settles onto the ground where it was left.
		GetCharacterMovement()->SetMovementMode(MOVE_Falling);
	}
}
