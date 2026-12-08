#include "Riding/VaesenRidingAnimInstance.h"

#include "Animation/AnimSequence.h"
#include "Animation/AnimationPoseData.h"
#include "Animation/BlendSpace.h"
#include "AnimationRuntime.h"
#include "BonePose.h"

namespace
{
	// A one-off fades in and out of the standing and moving pose over this long (seconds).
	constexpr float OneShotBlendTime = 0.25f;

	// A rider walks in from where they stood to where the mounting animation begins over this long.
	constexpr float StartOffsetEaseTime = 0.4f;
}

void UVaesenRidingAnimInstance::SetAnimations(UBlendSpace* InLocomotion, UAnimSequence* InIdle)
{
	Locomotion = InLocomotion;
	Idle = InIdle;
	TriangulationIndex = INDEX_NONE;
}

void UVaesenRidingAnimInstance::PlayOneShot(UAnimSequence* Animation, float StartTime, bool bHoldAtEnd, const FVector& StartOffset)
{
	OneShot = Animation;
	OneShotTime = FMath::Max(StartTime, 0.0f);
	OneShotAge = OneShotTime;
	bOneShotHolds = bHoldAtEnd;
	OneShotStartOffset = StartOffset;
}

void UVaesenRidingAnimInstance::SetLeap(UAnimSequence* Animation, float Time, float Weight)
{
	Leap = Weight > 0.0f ? Animation : nullptr;
	LeapTime = Time;
	LeapWeight = Weight;
}

void UVaesenRidingAnimInstance::SetPinnedBones(FName BoneA, const FVector& LocationA, FName BoneB, const FVector& LocationB, float Weight)
{
	Pins[0] = { BoneA, LocationA };
	Pins[1] = { BoneB, LocationB };
	PinWeight = Weight;
}

float UVaesenRidingAnimInstance::SampleLocomotion(const UBlendSpace* InLocomotion, const FVaesenRideAnimState& AtState, TArray<FBlendSampleData>& OutSamples, int32& InOutTriangulationIndex)
{
	OutSamples.Reset();
	if (!InLocomotion || !InLocomotion->GetSamplesFromBlendInput(FVector(AtState.Speed, AtState.Turn, 0.0f), OutSamples, InOutTriangulationIndex, true))
	{
		OutSamples.Reset();
		return 0.0f;
	}

	float CycleLength = 0.0f;
	float TotalWeight = 0.0f;
	for (FBlendSampleData& Sample : OutSamples)
	{
		const float Length = Sample.Animation ? Sample.Animation->GetPlayLength() : 0.0f;
		Sample.Time = AtState.Phase * Length;
		Sample.PreviousTime = Sample.Time;
		CycleLength += Sample.TotalWeight * Length;
		TotalWeight += Sample.TotalWeight;
	}
	return TotalWeight > UE_KINDA_SMALL_NUMBER ? CycleLength / TotalWeight : 0.0f;
}

void UVaesenRidingAnimInstance::NativeUpdateAnimation(float DeltaSeconds)
{
	Super::NativeUpdateAnimation(DeltaSeconds);

	// No evaluation runs while this does, so the proxy can be written straight from the game thread.
	FVaesenRidingAnimProxy& Proxy = GetProxyOnGameThread<FVaesenRidingAnimProxy>();
	Proxy.Idle = Idle;
	Proxy.Locomotion = Locomotion;
	Proxy.IdleTime = Idle && Idle->GetPlayLength() > 0.0f ? FMath::Fmod(State.IdleTime, Idle->GetPlayLength()) : 0.0f;
	Proxy.MoveAlpha = State.MoveAlpha;
	SampleLocomotion(Locomotion, State, Proxy.LocomotionSamples, TriangulationIndex);
	// In the saddle, which goes with the horse's back.
	Proxy.LoopRootTransform = bSeated ? FTransform(FVector(0.0f, 0.0f, SeatHeight)) * State.SeatDelta : FTransform::Identity;

	Proxy.Leap = Leap;
	Proxy.LeapTime = Leap ? FMath::Clamp(LeapTime, 0.0f, Leap->GetPlayLength()) : 0.0f;
	Proxy.LeapWeight = Leap ? LeapWeight : 0.0f;

	// The one-off: on to its end, then out (or held there).
	Proxy.OneShot = nullptr;
	Proxy.OneShotWeight = 0.0f;
	if (OneShot)
	{
		const float Length = OneShot->GetPlayLength();
		OneShotTime += DeltaSeconds;
		OneShotAge += DeltaSeconds;
		if (OneShotTime >= Length && !bOneShotHolds)
		{
			OneShot = nullptr;
		}
		else
		{
			const float In = bOneShotHolds ? FMath::Clamp(OneShotAge / OneShotBlendTime, 0.0f, 1.0f) : 1.0f;
			const float Out = bOneShotHolds ? 1.0f : FMath::Clamp((Length - OneShotTime) / OneShotBlendTime, 0.0f, 1.0f);
			Proxy.OneShot = OneShot;
			Proxy.OneShotTime = FMath::Min(OneShotTime, Length);
			Proxy.OneShotWeight = FMath::SmoothStep(0.0f, 1.0f, FMath::Min(In, Out));

			// The body goes with the horse's back by as much as it is up on it (the animation's root climbs to the seat).
			FTransform Root;
			OneShot->GetBoneTransform(Root, FSkeletonPoseBoneIndex(0), FAnimExtractContext((double)Proxy.OneShotTime), false);
			const float Seated = SeatHeight > 1.0f ? FMath::Clamp((float)Root.GetTranslation().Z / SeatHeight, 0.0f, 1.0f) : 0.0f;
			const float Ease = 1.0f - FMath::SmoothStep(0.0f, 1.0f, OneShotAge / StartOffsetEaseTime);
			FTransform WithHorse;
			WithHorse.Blend(FTransform::Identity, State.SeatDelta, Seated);
			Proxy.OneShotRootTransform = WithHorse * FTransform(OneShotStartOffset * Ease);
		}
	}

	Proxy.PinnedBones.Reset();
	Proxy.PinWeight = PinWeight;
	if (PinWeight > 0.0f)
	{
		Proxy.PinnedBones.Add(Pins[0]);
		Proxy.PinnedBones.Add(Pins[1]);
	}
}

bool FVaesenRidingAnimProxy::Evaluate(FPoseContext& Output)
{
	Output.ResetToRefPose();

	// Standing.
	if (Idle)
	{
		FAnimationPoseData IdleData(Output);
		Idle->GetAnimationPose(IdleData, FAnimExtractContext((double)IdleTime, false, {}, true));
	}

	// Moving, over it.
	if (Locomotion && LocomotionSamples.Num() > 0 && MoveAlpha > UE_KINDA_SMALL_NUMBER)
	{
		FPoseContext Moving(Output);
		Moving.ResetToRefPose();
		FAnimationPoseData MovingData(Moving);
		Locomotion->GetAnimationPose(LocomotionSamples, FAnimExtractContext(), MovingData);

		FPoseContext Standing(Output);
		Standing = Output;
		const FAnimationPoseData StandingData(Standing);
		FAnimationPoseData OutData(Output);
		FAnimationRuntime::BlendTwoPosesTogether(StandingData, MovingData, 1.0f - FMath::Min(MoveAlpha, 1.0f), OutData);
	}

	// The jump, over both.
	if (Leap && LeapWeight > UE_KINDA_SMALL_NUMBER)
	{
		FPoseContext Leaping(Output);
		Leaping.ResetToRefPose();
		FAnimationPoseData LeapingData(Leaping);
		Leap->GetAnimationPose(LeapingData, FAnimExtractContext((double)LeapTime, false));

		FPoseContext Under(Output);
		Under = Output;
		const FAnimationPoseData UnderData(Under);
		FAnimationPoseData OutData(Output);
		FAnimationRuntime::BlendTwoPosesTogether(UnderData, LeapingData, 1.0f - FMath::Min(LeapWeight, 1.0f), OutData);
	}
	Output.Pose[FCompactPoseBoneIndex(0)] = Output.Pose[FCompactPoseBoneIndex(0)] * LoopRootTransform;

	// The one-off, over that.
	if (OneShot && OneShotWeight > UE_KINDA_SMALL_NUMBER)
	{
		FPoseContext Once(Output);
		Once.ResetToRefPose();
		FAnimationPoseData OnceData(Once);
		OneShot->GetAnimationPose(OnceData, FAnimExtractContext((double)OneShotTime, false));
		Once.Pose[FCompactPoseBoneIndex(0)] = Once.Pose[FCompactPoseBoneIndex(0)] * OneShotRootTransform;

		FPoseContext Under(Output);
		Under = Output;
		const FAnimationPoseData UnderData(Under);
		FAnimationPoseData OutData(Output);
		FAnimationRuntime::BlendTwoPosesTogether(UnderData, OnceData, 1.0f - FMath::Min(OneShotWeight, 1.0f), OutData);
	}
	Output.Pose.NormalizeRotations();

	// Pinned bones: to their places in component space.
	if (PinnedBones.Num() > 0 && PinWeight > UE_KINDA_SMALL_NUMBER)
	{
		const FBoneContainer& Bones = Output.Pose.GetBoneContainer();
		FCSPose<FCompactPose> ComponentPose;
		ComponentPose.InitPose(Output.Pose);
		bool bMoved = false;
		for (const FPinnedBone& Pin : PinnedBones)
		{
			const int32 MeshIndex = Bones.GetPoseBoneIndexForBoneName(Pin.Bone);
			const FCompactPoseBoneIndex Index = MeshIndex != INDEX_NONE ? Bones.MakeCompactPoseIndex(FMeshPoseBoneIndex(MeshIndex)) : FCompactPoseBoneIndex(INDEX_NONE);
			if (Index.GetInt() == INDEX_NONE)
			{
				continue;
			}
			FTransform Bone = ComponentPose.GetComponentSpaceTransform(Index);
			Bone.SetTranslation(FMath::Lerp(Bone.GetTranslation(), Pin.Location, FMath::Min(PinWeight, 1.0f)));
			ComponentPose.SetComponentSpaceTransform(Index, Bone);
			bMoved = true;
		}
		if (bMoved)
		{
			FCSPose<FCompactPose>::ConvertComponentPosesToLocalPosesSafe(ComponentPose, Output.Pose);
		}
	}
	return true;
}
