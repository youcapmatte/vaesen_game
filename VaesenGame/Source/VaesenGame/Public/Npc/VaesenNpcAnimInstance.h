#pragma once

#include "CoreMinimal.h"
#include "Animation/AnimInstance.h"
#include "Animation/AnimInstanceProxy.h"
#include "Animation/TrajectoryTypes.h"
#include "BlendStack/AnimNode_BlendStack.h"
#include "BoneContainer.h"
#include "PoseSearch/AnimNode_PoseSearchHistoryCollector.h"
#include "PoseSearch/PoseSearchLibrary.h"
#include "VaesenNpcAnimInstance.generated.h"

class ACharacter;
class UAnimSequence;
class UVaesenNpcMovementSet;

namespace VaesenNpcAnim
{
	/** Straight ahead in the mannequin's component space (degrees): its meshes look along Y. */
	constexpr float MeshForwardYaw = 90.0f;
}

/** A turning animation and how far its root has turned at any time in it. */
struct FVaesenNpcTurnClip
{
	UAnimSequence* Animation = nullptr;
	/** Degrees, right is positive. */
	float Angle = 0.0f;
	float Length = 0.0f;
	/** The share of Angle turned (0..1), evenly spaced over the animation. */
	TArray<float> Progress;

	float GetProgress(float Time) const;
};

/**
 * What an NPC's body does: stands, turns on the spot, walks. A stack of animations blending into each other:
 *
 *   - Walking, the next pose is found by motion matching: the walking animations are searched for the moment that fits
 *     the body's pose now, where it has been and where it is going, so it sets off, curves and stops as people do.
 *   - Standing, the feet stay where they are when the character is turned: the drawn body keeps its own heading, and
 *     steps round with a turning animation when that has come too far from the character's.
 */
USTRUCT(BlueprintInternalUseOnly)
struct FAnimNode_VaesenNpcMotion : public FAnimNode_BlendStack_Standalone
{
	GENERATED_BODY()

	enum class EMode : uint8 { None, Standing, Break, Turning, Walking };

	// Set by the game thread before each update.
	UVaesenNpcMovementSet* Set = nullptr;
	TArray<FVaesenNpcTurnClip> Turns;
	bool bMoving = false;
	/** Nobody to attend to: now and then something to pass the time. */
	bool bMayBreak = true;
	/** The heading the character has, which the drawn body follows (world, degrees). */
	float WantedYaw = 0.0f;
	/** Take the character's heading at once (it was put somewhere). */
	bool bSnap = true;

	// Read by the game thread after it.
	EMode GetMode() const { return Mode; }
	/** The heading the drawn body has (world, degrees). */
	float GetBodyYaw() const { return BodyYaw; }

	virtual void Initialize_AnyThread(const FAnimationInitializeContext& Context) override;
	virtual void UpdateAssetPlayer(const FAnimationUpdateContext& Context) override;
	virtual void Evaluate_AnyThread(FPoseContext& Output) override;

private:
	void Stand(const FAnimationUpdateContext& Context, float BlendTime);
	void UpdateStanding(const FAnimationUpdateContext& Context, float DeltaTime);
	void UpdateTurning(const FAnimationUpdateContext& Context, float DeltaTime);
	void UpdateWalking(const FAnimationUpdateContext& Context, float DeltaTime);
	float SecondsLeft() const { return GetCurrentAssetLength() - GetCurrentAssetTime(); }

	EMode Mode = EMode::None;
	float BodyYaw = 0.0f;

	/** How long the character's heading has been still. */
	float SettledFor = 0.0f;
	float LastWantedYaw = 0.0f;

	int32 Turn = INDEX_NONE;
	float TurnProgress = 0.0f;

	float UntilBreak = 10.0f;
	int32 LastBreak = INDEX_NONE;
	FRandomStream Random;

	FMotionMatchingState Matching;
};

/**
 * Turns the head, and the neck and upper back with it, to what an NPC looks at. On top of whatever the body does, and
 * after the pose history, which shouldn't know of it.
 */
USTRUCT(BlueprintInternalUseOnly)
struct FAnimNode_VaesenNpcLook : public FAnimNode_Base
{
	GENERATED_BODY()

	UPROPERTY()
	FPoseLink Source;

	// Set by the game thread before each update.
	bool bLook = false;
	/** Where to look, from the eyes, in the mesh's component space. */
	FVector Direction = FVector::YAxisVector;
	/** The drawn body's heading in component space, from the mesh's own (degrees). */
	float BodyYaw = 0.0f;

	virtual void Initialize_AnyThread(const FAnimationInitializeContext& Context) override;
	virtual void CacheBones_AnyThread(const FAnimationCacheBonesContext& Context) override;
	virtual void Update_AnyThread(const FAnimationUpdateContext& Context) override;
	virtual void Evaluate_AnyThread(FPoseContext& Output) override;

private:
	struct FLink
	{
		FBoneReference Bone;
		float Share = 0.0f;
	};
	TArray<FLink, TInlineAllocator<6>> Chain;
	/** The way the face points, in the head bone's own space. */
	FVector FaceAxis = FVector::YAxisVector;

	/** Where it looks, from the drawn body's front (degrees); both ease to where they should be. */
	FVector2D Angles = FVector2D::ZeroVector;
	FVector2D AngleVelocity = FVector2D::ZeroVector;
	float Weight = 0.0f;
	float WeightVelocity = 0.0f;
};

/** Keeps the feet on uneven ground: each is moved up or down by what the ground under it differs, the hips with it. */
USTRUCT(BlueprintInternalUseOnly)
struct FAnimNode_VaesenNpcFeet : public FAnimNode_Base
{
	GENERATED_BODY()

	UPROPERTY()
	FPoseLink Source;

	/** Set by the game thread before each update: the ground under each foot against the character's own (cm). */
	float Ground[2] = { 0.0f, 0.0f };

	virtual void Initialize_AnyThread(const FAnimationInitializeContext& Context) override;
	virtual void CacheBones_AnyThread(const FAnimationCacheBonesContext& Context) override;
	virtual void Update_AnyThread(const FAnimationUpdateContext& Context) override { Source.Update(Context); }
	virtual void Evaluate_AnyThread(FPoseContext& Output) override;

private:
	FBoneReference Pelvis;
	FBoneReference Feet[2];
};

USTRUCT()
struct FVaesenNpcAnimProxy : public FAnimInstanceProxy
{
	GENERATED_BODY()

	FVaesenNpcAnimProxy() = default;
	explicit FVaesenNpcAnimProxy(UAnimInstance* InAnimInstance) : FAnimInstanceProxy(InAnimInstance) {}

	// Motion -> History -> Feet -> Look.
	FAnimNode_VaesenNpcMotion Motion;
	FAnimNode_PoseSearchHistoryCollector History;
	FAnimNode_VaesenNpcFeet Feet;
	FAnimNode_VaesenNpcLook Look;

protected:
	virtual void Initialize(UAnimInstance* InAnimInstance) override;
	virtual FAnimNode_Base* GetCustomRootNode() override { return &Look; }
	virtual void GetCustomNodes(TArray<FAnimNode_Base*>& OutNodes) override;
};

/**
 * The animation of an NPC on foot (Docs/NPC-Movement.md), in place of the players' animation Blueprint: it walks by
 * motion matching, turns on the spot by stepping round, and looks at whoever it attends to
 * (AVaesenBaseCharacter::GetLookTarget). Runs on the mannequin, which the NPC's MetaHuman copies. Only where someone
 * sees it: a dedicated server keeps the Blueprint.
 */
UCLASS(Transient, NotBlueprintable)
class VAESENGAME_API UVaesenNpcAnimInstance : public UAnimInstance
{
	GENERATED_BODY()

public:
	UVaesenNpcAnimInstance();

	/** What the NPC is doing and by which animation, for the log and the screen (Vaesen.Npc.Movement). */
	FString Describe() const;

protected:
	virtual void NativeInitializeAnimation() override;
	virtual void NativeUpdateAnimation(float DeltaSeconds) override;
	virtual FAnimInstanceProxy* CreateAnimInstanceProxy() override { return new FVaesenNpcAnimProxy(this); }
	virtual void DestroyAnimInstanceProxy(FAnimInstanceProxy* InProxy) override { delete static_cast<FVaesenNpcAnimProxy*>(InProxy); }

private:
	void UpdateTrajectory(const ACharacter& Character, float DeltaSeconds, FTransformTrajectory& OutTrajectory);
	void UpdateGround(const ACharacter& Character, float DeltaSeconds, float OutGround[2]);

	// Held here: the proxy uses it, and the garbage collector doesn't look into the proxy.
	UPROPERTY(Transient)
	TObjectPtr<UVaesenNpcMovementSet> Set;

	/** Where the mesh has been, oldest first. */
	struct FPast
	{
		double Time = 0.0;
		FVector Location = FVector::ZeroVector;
		FQuat Rotation = FQuat::Identity;
		FVector Velocity = FVector::ZeroVector;
	};
	TArray<FPast> Past;
	FPast Last;
	double Now = 0.0;

	FVector Velocity = FVector::ZeroVector;
	float SpeedChange = 0.0f;
	float HeadingRate = 0.0f;
	float StillFor = 0.0f;
	bool bMoving = false;

	float Ground[2] = { 0.0f, 0.0f };
};
