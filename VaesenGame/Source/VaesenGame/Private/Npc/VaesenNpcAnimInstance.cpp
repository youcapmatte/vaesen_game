#include "Npc/VaesenNpcAnimInstance.h"

#include "Animation/AnimSequence.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Components/SkeletalMeshComponent.h"
#include "Core/VaesenSettings.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "HAL/IConsoleManager.h"
#include "Npc/VaesenNpcMovementSet.h"
#include "PoseSearch/PoseSearchDatabase.h"
#include "PoseSearch/PoseSearchDerivedData.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpcAnim, Log, All);

namespace VaesenNpcAnim
{
	float HalfLifeAlpha(float DeltaTime, float HalfLife);

	// The way walked and the way to go, as the search is told them.
	constexpr float HistoryInterval = 0.05f;
	constexpr int32 HistoryCount = 14;
	constexpr float AheadInterval = 0.1f;
	constexpr int32 AheadCount = 11;

	/** How far a foot follows the ground up and down (cm). */
	constexpr float MaxFoot = 30.0f;

	static TAutoConsoleVariable<int32> CVarFeet(TEXT("Vaesen.Npc.FootIk"), 1, TEXT("NPCs' feet follow uneven ground (1) or not (0)."));
}

// "Vaesen.Npc.Movement" in a client's console: what every NPC's body is doing.
static FAutoConsoleCommandWithWorld GVaesenNpcMovementCommand(
	TEXT("Vaesen.Npc.Movement"),
	TEXT("Logs what each NPC's body does and by which animation (client)."),
	FConsoleCommandWithWorldDelegate::CreateLambda([](UWorld* World)
	{
		for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
		{
			if (const UVaesenNpcAnimInstance* const Anim = Cast<UVaesenNpcAnimInstance>(It->GetMesh()->GetAnimInstance()))
			{
				UE_LOG(LogVaesenNpcAnim, Display, TEXT("'%s' %s"), *It->GetNpcId(), *Anim->Describe());
			}
		}
	}));

UVaesenNpcAnimInstance::UVaesenNpcAnimInstance()
{
	// The animations' root motion is taken out of the pose and not moved by: the character moves itself.
	RootMotionMode = ERootMotionMode::IgnoreRootMotion;
}

void UVaesenNpcAnimInstance::NativeInitializeAnimation()
{
	Super::NativeInitializeAnimation();

	Set = UVaesenSettings::Get()->NpcMovement.LoadSynchronous();
	if (!Set)
	{
		UE_LOG(LogVaesenNpcAnim, Warning, TEXT("No NPC movement animations: NpcMovement in the Vaesen settings is empty or missing."));
		return;
	}
#if WITH_EDITOR
	if (Set->Walk)
	{
		UE::PoseSearch::FAsyncPoseSearchDatabasesManagement::RequestAsyncBuildIndex(Set->Walk, UE::PoseSearch::ERequestAsyncBuildFlag::NewRequest);
	}
#endif

	FAnimNode_VaesenNpcMotion& Motion = GetProxyOnGameThread<FVaesenNpcAnimProxy>().Motion;
	Motion.Set = Set;
	Motion.Turns.Reset();
	for (const FVaesenNpcTurn& Turn : Set->Turns)
	{
		if (!Turn.Animation)
		{
			continue;
		}
		FVaesenNpcTurnClip Clip;
		Clip.Animation = Turn.Animation;
		Clip.Angle = Turn.Angle;
		Clip.Length = Turn.Animation->GetPlayLength();
		const int32 Count = FMath::Max(FMath::CeilToInt32(Clip.Length * 30.0f), 2) + 1;
		float Turned = 0.0f;
		float Before = 0.0f;
		for (int32 Index = 0; Index < Count; ++Index)
		{
			const double Time = (double)Clip.Length * Index / (Count - 1);
			const float Yaw = (float)Turn.Animation->ExtractRootTrackTransform(FAnimExtractContext(Time), nullptr).Rotator().Yaw;
			Turned += Index == 0 ? 0.0f : FMath::FindDeltaAngleDegrees(Before, Yaw);
			Before = Yaw;
			Clip.Progress.Add(Turned);
		}
		if (FMath::Abs(Turned) < 1.0f)
		{
			UE_LOG(LogVaesenNpcAnim, Warning, TEXT("%s doesn't turn its root bone; not used."), *GetNameSafe(Turn.Animation));
			continue;
		}
		for (float& Share : Clip.Progress)
		{
			Share /= Turned;
		}
		Motion.Turns.Add(MoveTemp(Clip));
	}
}

void UVaesenNpcAnimInstance::NativeUpdateAnimation(float DeltaSeconds)
{
	Super::NativeUpdateAnimation(DeltaSeconds);

	const ACharacter* const Character = Cast<ACharacter>(GetOwningActor());
	const USkeletalMeshComponent* const Mesh = GetSkelMeshComponent();
	if (!Character || !Character->GetCharacterMovement() || !Mesh || !Set || DeltaSeconds <= 0.0f)
	{
		return;
	}

	// No evaluation runs while this does, so the proxy can be written straight from the game thread.
	FVaesenNpcAnimProxy& Proxy = GetProxyOnGameThread<FVaesenNpcAnimProxy>();
	const FTransform MeshTransform = Mesh->GetComponentTransform();

	// Put somewhere else (by the behaviour, or first seen)?
	const bool bPut = Past.IsEmpty() || FVector::Dist(Last.Location, MeshTransform.GetLocation()) > FMath::Max(100.0, 800.0 * DeltaSeconds);
	if (bPut)
	{
		Past.Reset();
		Velocity = FVector::ZeroVector;
		SpeedChange = 0.0f;
		HeadingRate = 0.0f;
		bMoving = false;
		Last = { Now, MeshTransform.GetLocation(), MeshTransform.GetRotation() };
	}
	UpdateTrajectory(*Character, DeltaSeconds, Proxy.History.TransformTrajectory);

	const AVaesenBaseCharacter* const Npc = Cast<AVaesenBaseCharacter>(Character);
	const AActor* const Target = Npc ? Npc->GetLookTarget() : nullptr;

	Proxy.Motion.bMoving = bMoving;
	Proxy.Motion.bMayBreak = !Target;
	Proxy.Motion.WantedYaw = (float)MeshTransform.Rotator().Yaw;
	Proxy.Motion.bSnap = bPut;

	Proxy.Look.bLook = Target != nullptr;
	Proxy.Look.BodyYaw = bPut ? 0.0f : FMath::FindDeltaAngleDegrees(Proxy.Motion.WantedYaw, Proxy.Motion.GetBodyYaw());
	if (Target)
	{
		const APawn* const Pawn = Cast<APawn>(Target);
		const FVector At = Pawn ? Pawn->GetPawnViewLocation() : Target->GetTargetLocation();
		const FVector Eyes = Mesh->GetSocketLocation(TEXT("head")) + FVector(0.0, 0.0, 8.0);
		Proxy.Look.Direction = MeshTransform.GetRotation().UnrotateVector((At - Eyes).GetSafeNormal());
	}

	UpdateGround(*Character, DeltaSeconds, Proxy.Feet.Ground);
}

void UVaesenNpcAnimInstance::UpdateTrajectory(const ACharacter& Character, float DeltaSeconds, FTransformTrajectory& OutTrajectory)
{
	using namespace VaesenNpcAnim;

	const UCharacterMovementComponent* const Movement = Character.GetCharacterMovement();
	const FTransform MeshTransform = GetSkelMeshComponent()->GetComponentTransform();

	// Where it has been.
	if (Past.IsEmpty() || Last.Time - Past.Last().Time >= HistoryInterval)
	{
		Past.Add(Last);
		if (Past.Num() > HistoryCount)
		{
			Past.RemoveAt(0, Past.Num() - HistoryCount, EAllowShrinking::No);
		}
	}
	const double Before = Last.Time;
	Now += DeltaSeconds;
	Last = { Now, MeshTransform.GetLocation(), MeshTransform.GetRotation() };

	// How it moves now. On a client the speed comes in steps, so it is smoothed a little.
	FVector Moves = Character.GetVelocity();
	Moves.Z = 0.0;
	const float SpeedBefore = (float)Velocity.Size();
	const float YawBefore = (float)Velocity.Rotation().Yaw;
	Velocity = FMath::Lerp(Velocity, Moves, (double)HalfLifeAlpha(DeltaSeconds, 0.05f));
	Last.Velocity = Velocity;
	const float Speed = (float)Velocity.Size();
	SpeedChange = FMath::Lerp(SpeedChange, (Speed - SpeedBefore) / DeltaSeconds, HalfLifeAlpha(DeltaSeconds, 0.08f));
	const float Rate = Speed > 40.0f && SpeedBefore > 40.0f ? FMath::FindDeltaAngleDegrees(YawBefore, (float)Velocity.Rotation().Yaw) / DeltaSeconds : 0.0f;
	HeadingRate = FMath::Lerp(HeadingRate, FMath::Clamp(Rate, -200.0f, 200.0f), HalfLifeAlpha(DeltaSeconds, 0.1f));

	// Setting off counts at once, having stopped when it has been still for a moment.
	const FVector Push = Movement->GetCurrentAcceleration();
	const bool bPushed = !Push.IsNearlyZero();
	StillFor = Moves.Size() > 8.0 ? 0.0f : StillFor + DeltaSeconds;
	bMoving = StillFor <= 0.0f ? (bMoving || bPushed || Moves.Size() > 30.0) : bMoving && StillFor < 0.05f;
	const bool bStopping = !bPushed || SpeedChange < -90.0f;

	OutTrajectory.Samples.Reset();
	auto Add = [&OutTrajectory](double Time, const FVector& Location, const FQuat& Rotation)
	{
		FTransformTrajectorySample& Sample = OutTrajectory.Samples.AddDefaulted_GetRef();
		Sample.TimeInSeconds = (float)Time;
		Sample.Position = Location;
		Sample.Facing = Rotation;
	};
	// The way behind is drawn from how fast it went, not from where it was: on a client what one sees of others moves
	// in small jumps, and the search would take each for a change of pace and go to another animation.
	TArray<FVector, TInlineAllocator<HistoryCount>> Places;
	Places.SetNumUninitialized(Past.Num());
	FPast After = Last;
	for (int32 Index = Past.Num() - 1; Index >= 0; --Index)
	{
		const FPast& Was = Past[Index];
		After.Location -= (Was.Velocity + After.Velocity) * 0.5 * (After.Time - Was.Time);
		After.Velocity = Was.Velocity;
		After.Time = Was.Time;
		Places[Index] = After.Location;
	}
	if (Past.Num() == 1)
	{
		// Just put here: it has always stood here.
		Add(Past[0].Time - Before - HistoryInterval * HistoryCount, Places[0], Past[0].Rotation);
	}
	for (int32 Index = 0; Index < Past.Num(); ++Index)
	{
		// The time is counted from the frame before, whose pose the search starts from.
		Add(Past[Index].Time - Before, Places[Index], Past[Index].Rotation);
	}
	Add(DeltaSeconds, Last.Location, Last.Rotation);

	// Where it is going: on at its speed (or up to it) the way it turns, or to a stop.
	const float MeshYaw = (float)Last.Rotation.Rotator().Yaw;
	float Facing = MeshYaw + MeshForwardYaw;
	float Heading = Speed > 5.0f ? (float)Velocity.Rotation().Yaw : bPushed ? (float)Push.Rotation().Yaw : Facing;
	float Going = Speed;
	FVector Location = Last.Location;
	const float Braking = FMath::Max(Movement->GetMaxBrakingDeceleration(), 50.0f);
	const float MaxSpeed = FMath::Max(Movement->GetMaxSpeed(), 1.0f);
	const float TurnRate = (float)Movement->RotationRate.Yaw;
	constexpr float Step = AheadInterval * 0.5f;
	for (int32 Index = 1; Index <= AheadCount; ++Index)
	{
		for (int32 Half = 0; Half < 2; ++Half)
		{
			const float Ahead = (Index - 1) * AheadInterval + Half * Step;
			Going = bMoving && !bStopping ? FMath::Min(Going + Movement->GetMaxAcceleration() * Step, MaxSpeed) : FMath::Max(Going - Braking * Step, 0.0f);
			Heading += HeadingRate * FMath::Exp(-Ahead * 3.0f) * Step;
			if (Going > 1.0f)
			{
				Facing += FMath::Clamp(FMath::FindDeltaAngleDegrees(Facing, Heading), -TurnRate * Step, TurnRate * Step);
			}
			Location += FRotator(0.0, Heading, 0.0).Vector() * Going * Step;
		}
		Add(DeltaSeconds + Index * AheadInterval, Location, FRotator(0.0, Facing - MeshForwardYaw, 0.0).Quaternion());
	}
}

void UVaesenNpcAnimInstance::UpdateGround(const ACharacter& Character, float DeltaSeconds, float OutGround[2])
{
	using namespace VaesenNpcAnim;

	const USkeletalMeshComponent* const Mesh = GetSkelMeshComponent();
	const FVector Base = Mesh->GetComponentLocation();
	const bool bUse = CVarFeet.GetValueOnGameThread() != 0 && Character.GetCharacterMovement()->IsMovingOnGround();
	const FName FootBones[2] = { TEXT("foot_l"), TEXT("foot_r") };
	for (int32 Side = 0; Side < 2; ++Side)
	{
		float Wanted = 0.0f;
		if (bUse)
		{
			const FVector Foot = Mesh->GetSocketLocation(FootBones[Side]);
			const FVector Over(Foot.X, Foot.Y, Base.Z);
			const FVector Reach(0.0, 0.0, MaxFoot + 10.0f);
			FHitResult Hit;
			const FCollisionQueryParams Query(SCENE_QUERY_STAT(VaesenNpcFoot), false, &Character);
			if (GetWorld()->LineTraceSingleByChannel(Hit, Over + Reach, Over - Reach, ECC_Visibility, Query)
				&& !Hit.bStartPenetrating && Hit.ImpactNormal.Z > 0.6 && !Cast<APawn>(Hit.GetActor()))
			{
				// The capsule hovers a little over flat ground; that isn't a step.
				const float Higher = (float)(Hit.ImpactPoint.Z - Base.Z);
				Wanted = FMath::Abs(Higher) < 3.0f ? 0.0f : FMath::Clamp(Higher, -MaxFoot, MaxFoot);
			}
		}
		Ground[Side] = FMath::Lerp(Ground[Side], Wanted, HalfLifeAlpha(DeltaSeconds, 0.06f));
		OutGround[Side] = Ground[Side];
	}
}

FString UVaesenNpcAnimInstance::Describe() const
{
	static const TCHAR* const Modes[] = { TEXT("nothing"), TEXT("standing"), TEXT("passing time"), TEXT("turning"), TEXT("walking") };
	const FAnimNode_VaesenNpcMotion& Motion = const_cast<UVaesenNpcAnimInstance*>(this)->GetProxyOnGameThread<FVaesenNpcAnimProxy>().Motion;
	return FString::Printf(TEXT("%s: %s at %.2f s, heading %.0f of %.0f, speed %.0f"), Modes[(int32)Motion.GetMode()], *GetNameSafe(Motion.GetAnimAsset()), Motion.GetCurrentAssetTime(),
		Motion.GetBodyYaw(), Motion.WantedYaw, Velocity.Size());
}
