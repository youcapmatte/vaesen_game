#pragma once

#include "CoreMinimal.h"
#include "Animation/AnimInstance.h"
#include "Animation/AnimInstanceProxy.h"
#include "Animation/AnimationAsset.h"
#include "Riding/VaesenRidingTypes.h"
#include "VaesenRidingAnimInstance.generated.h"

class UAnimSequence;
class UBlendSpace;

/** Poses a horse, or its rider, on the animation thread from what the game thread set (no animation Blueprint). */
USTRUCT()
struct FVaesenRidingAnimProxy : public FAnimInstanceProxy
{
	GENERATED_BODY()

	FVaesenRidingAnimProxy() = default;
	explicit FVaesenRidingAnimProxy(UAnimInstance* InAnimInstance) : FAnimInstanceProxy(InAnimInstance) {}

	// Standing and moving.
	const UAnimSequence* Idle = nullptr;
	const UBlendSpace* Locomotion = nullptr;
	TArray<FBlendSampleData> LocomotionSamples;
	float IdleTime = 0.0f;
	float MoveAlpha = 0.0f;
	/** Moves the root bone of the standing and moving pose (a rider's seat, on the horse's back). */
	FTransform LoopRootTransform = FTransform::Identity;

	// A one-off over it (getting on, getting off).
	const UAnimSequence* OneShot = nullptr;
	float OneShotTime = 0.0f;
	float OneShotWeight = 0.0f;
	FTransform OneShotRootTransform = FTransform::Identity;

	// Bones moved to a place in component space after all that (a horse's rein ends, to the rider's hands).
	struct FPinnedBone
	{
		FName Bone;
		FVector Location = FVector::ZeroVector;
	};
	TArray<FPinnedBone, TInlineAllocator<2>> PinnedBones;
	float PinWeight = 0.0f;

protected:
	virtual bool Evaluate(FPoseContext& Output) override;
};

/**
 * The animation of a horse, and of its rider while mounted (Docs/Horse-Riding.md): the same class on both meshes, each
 * with its own animations of the same shape.
 *
 *   - Standing: Idle, looping.
 *   - Moving: Locomotion, a blend space with ground speed across (walk, trot, canter, gallop, sprint at the speeds they
 *     were animated at) and turning up (-1 the left-turn variants, 1 the right). Every sample's cycle is played at the
 *     same Phase, so the gaits blend foot for foot, and the rider's blend space, sampled at the same place and phase,
 *     moves with the horse's.
 *   - A one-off over it: the rider getting on or off.
 *
 * AVaesenHorse works out the ride state (speed, turning, phase) once a frame and hands it to both.
 */
UCLASS(Transient, NotBlueprintable)
class VAESENGAME_API UVaesenRidingAnimInstance : public UAnimInstance
{
	GENERATED_BODY()

public:
	void SetAnimations(UBlendSpace* InLocomotion, UAnimSequence* InIdle);

	void SetRideState(const FVaesenRideAnimState& InState) { State = InState; }

	/** How high the root of the standing and moving pose is lifted: a rider's seat above the horse's feet. */
	void SetSeatHeight(float InSeatHeight) { SeatHeight = InSeatHeight; }

	/**
	 * Plays Animation once over the rest, from StartTime. It blends out at its end into the standing and moving pose
	 * (getting on), or with bHoldAtEnd stays on its last frame (getting off, until the mesh gets its own animation
	 * back). StartOffset moves the whole body at first and eases away: from where the rider stood to where the
	 * animation begins.
	 */
	void PlayOneShot(UAnimSequence* Animation, float StartTime, bool bHoldAtEnd, const FVector& StartOffset = FVector::ZeroVector);

	/** No one-off is playing over the standing and moving pose (a rider: sits in the saddle). */
	bool IsSettled() const { return OneShot == nullptr; }

	/** Bones held at places in the mesh's component space (the horse's rein ends), by Weight 0..1. */
	void SetPinnedBones(FName BoneA, const FVector& LocationA, FName BoneB, const FVector& LocationB, float Weight);

	/**
	 * The samples of Locomotion at this speed, turning and phase, each at its time in its own cycle; returns how long
	 * the blended cycle takes (seconds), 0 with nothing to play.
	 */
	static float SampleLocomotion(const UBlendSpace* Locomotion, const FVaesenRideAnimState& AtState, TArray<FBlendSampleData>& OutSamples, int32& InOutTriangulationIndex);

protected:
	virtual void NativeUpdateAnimation(float DeltaSeconds) override;
	virtual FAnimInstanceProxy* CreateAnimInstanceProxy() override { return new FVaesenRidingAnimProxy(this); }
	virtual void DestroyAnimInstanceProxy(FAnimInstanceProxy* InProxy) override { delete static_cast<FVaesenRidingAnimProxy*>(InProxy); }

private:
	// Held here: the proxy uses them, and the garbage collector doesn't look into the proxy.
	UPROPERTY(Transient)
	TObjectPtr<UBlendSpace> Locomotion;

	UPROPERTY(Transient)
	TObjectPtr<UAnimSequence> Idle;

	UPROPERTY(Transient)
	TObjectPtr<UAnimSequence> OneShot;

	FVaesenRideAnimState State;
	float SeatHeight = 0.0f;
	int32 TriangulationIndex = INDEX_NONE;

	float OneShotTime = 0.0f;
	float OneShotAge = 0.0f;
	bool bOneShotHolds = false;
	FVector OneShotStartOffset = FVector::ZeroVector;

	FVaesenRidingAnimProxy::FPinnedBone Pins[2];
	float PinWeight = 0.0f;
};
