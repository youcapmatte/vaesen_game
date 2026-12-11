#include "Npc/VaesenNpcAnimInstance.h"

#include "Animation/AnimNodeMessages.h"
#include "Animation/AnimSequence.h"
#include "BonePose.h"
#include "Chooser.h"
#include "Npc/VaesenNpcMovementSet.h"
#include "PoseSearch/PoseHistoryProvider.h"
#include "PoseSearch/PoseSearchContext.h"
#include "PoseSearch/PoseSearchDatabase.h"
#include "PoseSearch/PoseSearchDerivedData.h"
#include "PoseSearch/PoseSearchResult.h"
#include "PoseSearch/PoseSearchSchema.h"
#include "TwoBoneIK.h"

namespace VaesenNpcAnim
{
	// Standing: the body steps round when it is this far from the character's heading, once that has been still for
	// SettleTime, or at once when it is far off.
	constexpr float TurnFrom = 15.0f;
	constexpr float TurnAtOnceFrom = 70.0f;
	constexpr float SettleTime = 0.12f;

	constexpr float StandBlend = 0.35f;
	constexpr float TurnBlend = 0.2f;
	constexpr float WalkBlend = 0.25f;

	/** A turn or a stop blends over into standing this long before it ends. */
	constexpr float EndBlend = 0.3f;

	/** Walking, the body comes to the character's heading by half in this time. */
	constexpr float WalkHeadingHalfLife = 0.12f;

	constexpr float MinBreak = 18.0f;
	constexpr float MaxBreak = 45.0f;

	// Walking animations may be played this much slower or faster to fit the character's speed.
	const FFloatInterval PlayRate(0.85f, 1.2f);
	/** The search doesn't go to a pose this near in time to the one playing. */
	const FFloatInterval NoJump(-0.3f, 0.2f);
	/** A pose isn't taken again for so long after it was. */
	constexpr float NoReselect = 0.3f;

	// Looking: how far the head goes to either side, up and down, from the body's front.
	constexpr float MaxYaw = 78.0f;
	constexpr float MaxUp = 32.0f;
	constexpr float MaxDown = 38.0f;
	/** Who is further behind than this isn't looked at (the body turns first). */
	constexpr float LoseYaw = 135.0f;
	constexpr float LookSmoothing = 0.22f;
	constexpr float LookWeightSmoothing = 0.3f;

	float HalfLifeAlpha(float DeltaTime, float HalfLife)
	{
		return 1.0f - FMath::Exp(-DeltaTime * UE_LN2 / FMath::Max(HalfLife, UE_KINDA_SMALL_NUMBER));
	}

	static FCompactPoseBoneIndex CompactIndex(FBoneReference& Bone, const FBoneContainer& Bones)
	{
		return Bone.IsValidToEvaluate(Bones) ? Bone.GetCompactPoseIndex(Bones) : FCompactPoseBoneIndex(INDEX_NONE);
	}
}

// --- The body ---

float FVaesenNpcTurnClip::GetProgress(float Time) const
{
	if (Progress.Num() < 2 || Length <= 0.0f)
	{
		return 1.0f;
	}
	const float At = FMath::Clamp(Time / Length, 0.0f, 1.0f) * (Progress.Num() - 1);
	const int32 Index = FMath::Min(FMath::FloorToInt32(At), Progress.Num() - 2);
	return FMath::Lerp(Progress[Index], Progress[Index + 1], At - Index);
}

void FAnimNode_VaesenNpcMotion::Initialize_AnyThread(const FAnimationInitializeContext& Context)
{
	FAnimNode_BlendStack_Standalone::Initialize_AnyThread(Context);
	Matching.Reset();
	Mode = EMode::None;
	bSnap = true;
	Random.GenerateNewSeed();
}

void FAnimNode_VaesenNpcMotion::Stand(const FAnimationUpdateContext& Context, float BlendTime)
{
	Mode = EMode::Standing;
	Turn = INDEX_NONE;
	UAnimSequence* const Idle = Set->Idle;
	// Somewhere in it, so people standing together don't breathe as one.
	BlendTo(Context, Idle, Random.FRandRange(0.0f, Idle->GetPlayLength() * 0.9f), true, false, nullptr, BlendTime, nullptr, EAlphaBlendOption::HermiteCubic);
	UpdatePlayRate(1.0f);
}

void FAnimNode_VaesenNpcMotion::UpdateAssetPlayer(const FAnimationUpdateContext& Context)
{
	using namespace VaesenNpcAnim;
	if (!Set || !Set->Idle)
	{
		return;
	}

	const float DeltaTime = Context.GetDeltaTime();
	if (bSnap)
	{
		BodyYaw = WantedYaw;
		LastWantedYaw = WantedYaw;
	}
	const float HeadingStep = FMath::Abs(FMath::FindDeltaAngleDegrees(LastWantedYaw, WantedYaw));
	SettledFor = HeadingStep > 20.0f * DeltaTime + 0.01f ? 0.0f : SettledFor + DeltaTime;
	LastWantedYaw = WantedYaw;

	if (Mode == EMode::None)
	{
		Stand(Context, 0.0f);
		UntilBreak = Random.FRandRange(MinBreak * 0.3f, MaxBreak);
	}

	if (bMoving && Set->Walk)
	{
		if (Mode != EMode::Walking)
		{
			Mode = EMode::Walking;
			Matching.Reset();
		}
		UpdateWalking(Context, DeltaTime);
	}
	else if (Mode == EMode::Walking)
	{
		// Stopped. The stopping animation goes on to its end; any other is left for standing now.
		const bool bStopping = Set->Stops.Contains(Cast<UAnimSequence>(GetAnimAsset()));
		BodyYaw = WantedYaw + FMath::FindDeltaAngleDegrees(WantedYaw, BodyYaw) * (1.0f - HalfLifeAlpha(DeltaTime, WalkHeadingHalfLife));
		if (!bStopping || SecondsLeft() <= EndBlend)
		{
			Stand(Context, bStopping ? EndBlend : StandBlend);
		}
		else
		{
			UpdatePlayRate(1.0f);
		}
	}
	else if (Mode == EMode::Turning)
	{
		UpdateTurning(Context, DeltaTime);
	}
	else
	{
		UpdateStanding(Context, DeltaTime);
	}
	BodyYaw = FRotator3f::NormalizeAxis(BodyYaw);

	FAnimNode_BlendStack_Standalone::UpdateAssetPlayer(Context);
}

void FAnimNode_VaesenNpcMotion::UpdateStanding(const FAnimationUpdateContext& Context, float DeltaTime)
{
	using namespace VaesenNpcAnim;

	const float Off = FMath::FindDeltaAngleDegrees(BodyYaw, WantedYaw);
	if (FMath::Abs(Off) > TurnFrom && (SettledFor >= SettleTime || FMath::Abs(Off) > TurnAtOnceFrom))
	{
		int32 Best = INDEX_NONE;
		for (int32 Index = 0; Index < Turns.Num(); ++Index)
		{
			const bool bSameWay = (Turns[Index].Angle > 0.0f) == (Off > 0.0f);
			if (bSameWay && (Best == INDEX_NONE || FMath::Abs(Turns[Index].Angle - Off) < FMath::Abs(Turns[Best].Angle - Off)))
			{
				Best = Index;
			}
		}
		if (Best != INDEX_NONE)
		{
			Mode = EMode::Turning;
			Turn = Best;
			TurnProgress = 0.0f;
			BlendTo(Context, Turns[Best].Animation, 0.0f, false, false, nullptr, TurnBlend, nullptr, EAlphaBlendOption::HermiteCubic);
			UpdatePlayRate(1.0f);
			return;
		}
		BodyYaw = WantedYaw;
	}

	if (Mode == EMode::Break)
	{
		if (!bMayBreak || SecondsLeft() <= EndBlend)
		{
			Stand(Context, bMayBreak ? EndBlend : StandBlend);
		}
		return;
	}

	UntilBreak -= DeltaTime;
	if (UntilBreak <= 0.0f)
	{
		UntilBreak = Random.FRandRange(MinBreak, MaxBreak);
		const int32 Count = Set->IdleBreaks.Num();
		if (bMayBreak && Count > 0)
		{
			// Any but the one before.
			LastBreak = LastBreak == INDEX_NONE ? Random.RandHelper(Count) : (LastBreak + 1 + Random.RandHelper(FMath::Max(Count - 1, 1))) % Count;
			if (UAnimSequence* const Break = Set->IdleBreaks[LastBreak])
			{
				Mode = EMode::Break;
				BlendTo(Context, Break, 0.0f, false, false, nullptr, 0.5f, nullptr, EAlphaBlendOption::HermiteCubic);
				UpdatePlayRate(1.0f);
			}
		}
	}
}

void FAnimNode_VaesenNpcMotion::UpdateTurning(const FAnimationUpdateContext& Context, float DeltaTime)
{
	using namespace VaesenNpcAnim;

	// The body turns by the share of what is left that the animation turns in this time, so it ends where it should
	// whatever the animation's own angle is, and though the character is turned further meanwhile.
	const float Progress = Turns[Turn].GetProgress(GetCurrentAssetTime());
	if (TurnProgress < 1.0f - UE_KINDA_SMALL_NUMBER)
	{
		const float Share = FMath::Clamp((Progress - TurnProgress) / (1.0f - TurnProgress), 0.0f, 1.0f);
		float Left = FMath::FindDeltaAngleDegrees(BodyYaw, WantedYaw);
		// Half a turn may look shorter the other way round by a hair; the feet are already going this way.
		if (FMath::Abs(Left) > 120.0f && (Left > 0.0f) != (Turns[Turn].Angle > 0.0f))
		{
			Left += Left > 0.0f ? -360.0f : 360.0f;
		}
		BodyYaw += Left * Share;
	}
	TurnProgress = FMath::Max(TurnProgress, Progress);

	// Round, and the character has been turned on since: no need to see this one out.
	const bool bTurnAgain = TurnProgress > 0.97f && SettledFor >= SettleTime && FMath::Abs(FMath::FindDeltaAngleDegrees(BodyYaw, WantedYaw)) > TurnFrom;
	if (SecondsLeft() <= EndBlend || bTurnAgain)
	{
		Stand(Context, EndBlend);
	}
}

void FAnimNode_VaesenNpcMotion::UpdateWalking(const FAnimationUpdateContext& Context, float DeltaTime)
{
	using namespace UE::PoseSearch;
	using namespace VaesenNpcAnim;

	BodyYaw = WantedYaw + FMath::FindDeltaAngleDegrees(WantedYaw, BodyYaw) * (1.0f - HalfLifeAlpha(DeltaTime, WalkHeadingHalfLife));

	// As FAnimNode_MotionMatching does, which itself can only be used from an animation Blueprint.
	const UPoseSearchDatabase* const Walk = Set->Walk;
#if WITH_EDITOR
	if (FAsyncPoseSearchDatabasesManagement::RequestAsyncBuildIndex(Walk, ERequestAsyncBuildFlag::ContinueRequest) != EAsyncBuildIndexResult::Success)
	{
		Matching.Reset();
		return;
	}
#endif
	const FPoseHistoryProvider* const Provider = Context.GetMessage<FPoseHistoryProvider>();
	const IPoseHistory* const PoseHistory = Provider ? Provider->GetPoseHistoryPtr() : nullptr;
	if (!PoseHistory || !Walk->Schema)
	{
		return;
	}

	Matching.SearchResult.SelectedAnim = GetAnimAsset();
	Matching.SearchResult.SelectedTime = GetAccumulatedTime();
	Matching.SearchResult.bIsMirrored = GetMirror();
	Matching.SearchResult.BlendParameters = GetBlendParameters();

	const FPoseSearchEvent NoEvent;
	FSearchContext Search(0.0f, NoJump, NoEvent);
	FChooserEvaluationContext Owner(Context.AnimInstanceProxy->GetAnimInstanceObject());
	Search.AddRole(DefaultRole, &Owner, PoseHistory);

	FPoseSearchContinuingProperties Continuing;
	Continuing.InitFrom(Matching.SearchResult, EPoseSearchInterruptMode::DoNotInterrupt);
	const UObject* Databases[] = { Walk };
	FSearchResults_Single Results;
PRAGMA_DISABLE_EXPERIMENTAL_WARNINGS
	UPoseSearchLibrary::MotionMatch(Search, MakeArrayView(Databases), Continuing, Results);
PRAGMA_ENABLE_EXPERIMENTAL_WARNINGS
	const FSearchResult Result = Results.GetBestResult();
	if (!Result.IsValid())
	{
		return;
	}

	const float WantedRate = CalculateWantedPlayRate(Result, Search, PlayRate, 1.0f, NoEvent);
	Matching.SearchResult.InitFrom(Result, WantedRate);
	if (const FPoseIndicesHistory* const Indices = PoseHistory->GetPoseIndicesHistory())
	{
PRAGMA_DISABLE_INTERNAL_WARNINGS
		const_cast<FPoseIndicesHistory*>(Indices)->Update(Result, DeltaTime, NoReselect);
PRAGMA_ENABLE_INTERNAL_WARNINGS
	}

	if (!Matching.SearchResult.bIsContinuingPoseSearch)
	{
		if (UAnimationAsset* const Animation = Matching.SearchResult.GetAnimationAssetForRole())
		{
			BlendTo(Context, Animation, Matching.SearchResult.SelectedTime, Matching.SearchResult.bLoop, Matching.SearchResult.bIsMirrored, nullptr, WalkBlend,
				nullptr, EAlphaBlendOption::HermiteCubic, false, NAME_None, Matching.SearchResult.BlendParameters, WantedRate);
		}
	}
	UpdatePlayRate(WantedRate);
}

void FAnimNode_VaesenNpcMotion::Evaluate_AnyThread(FPoseContext& Output)
{
	if (AnimPlayers.IsEmpty())
	{
		Output.ResetToRefPose();
		return;
	}
	FAnimNode_BlendStack_Standalone::Evaluate_AnyThread(Output);

	// The mesh has the character's heading; the body is drawn at its own.
	FTransform& Root = Output.Pose[FCompactPoseBoneIndex(0)];
	const FQuat Off(FVector::UpVector, FMath::DegreesToRadians(FMath::FindDeltaAngleDegrees(WantedYaw, BodyYaw)));
	Root.SetRotation((Off * Root.GetRotation()).GetNormalized());
	Root.SetTranslation(Off.RotateVector(Root.GetTranslation()));
}

// --- The head ---

void FAnimNode_VaesenNpcLook::Initialize_AnyThread(const FAnimationInitializeContext& Context)
{
	FAnimNode_Base::Initialize_AnyThread(Context);
	Source.Initialize(Context);

	// The shares of the turn, from the back up: they come to one.
	Chain.Reset();
	const TPair<const TCHAR*, float> Links[] = { { TEXT("spine_04"), 0.08f }, { TEXT("spine_05"), 0.1f }, { TEXT("neck_01"), 0.22f }, { TEXT("neck_02"), 0.22f }, { TEXT("head"), 0.38f } };
	for (const TPair<const TCHAR*, float>& Link : Links)
	{
		FLink& Added = Chain.AddDefaulted_GetRef();
		Added.Bone.BoneName = Link.Key;
		Added.Share = Link.Value;
	}
	Weight = 0.0f;
	WeightVelocity = 0.0f;
	AngleVelocity = FVector2D::ZeroVector;
}

void FAnimNode_VaesenNpcLook::CacheBones_AnyThread(const FAnimationCacheBonesContext& Context)
{
	Source.CacheBones(Context);
	const FBoneContainer& Bones = Context.AnimInstanceProxy->GetRequiredBones();
	for (FLink& Link : Chain)
	{
		Link.Bone.Initialize(Bones);
	}
	const FCompactPoseBoneIndex Head = Chain.IsEmpty() ? FCompactPoseBoneIndex(INDEX_NONE) : VaesenNpcAnim::CompactIndex(Chain.Last().Bone, Bones);
	if (Head != INDEX_NONE)
	{
		// In the reference pose the face points straight ahead.
		FCompactPose Reference;
		Reference.SetBoneContainer(&Bones);
		Reference.ResetToRefPose();
		FCSPose<FCompactPose> Component;
		Component.InitPose(Reference);
		FaceAxis = Component.GetComponentSpaceTransform(Head).GetRotation().UnrotateVector(FVector::YAxisVector);
	}
}

void FAnimNode_VaesenNpcLook::Update_AnyThread(const FAnimationUpdateContext& Context)
{
	using namespace VaesenNpcAnim;

	Source.Update(Context);

	const float DeltaTime = Context.GetDeltaTime();
	const FRotator Wanted = Direction.Rotation();
	const float Yaw = FMath::FindDeltaAngleDegrees(MeshForwardYaw + BodyYaw, (float)Wanted.Yaw);
	const bool bCanSee = bLook && FMath::Abs(Yaw) < LoseYaw;
	if (bCanSee)
	{
		const FVector2D Goal(FMath::Clamp(Yaw, -MaxYaw, MaxYaw), FMath::Clamp((float)Wanted.Pitch, -MaxDown, MaxUp));
		if (Weight < 0.01f)
		{
			Angles = Goal;
			AngleVelocity = FVector2D::ZeroVector;
		}
		else if (DeltaTime > 0.0f)
		{
			FMath::CriticallyDampedSmoothing(Angles.X, AngleVelocity.X, Goal.X, 0.0, (double)DeltaTime, (double)LookSmoothing);
			FMath::CriticallyDampedSmoothing(Angles.Y, AngleVelocity.Y, Goal.Y, 0.0, (double)DeltaTime, (double)LookSmoothing);
		}
	}
	if (DeltaTime > 0.0f)
	{
		FMath::CriticallyDampedSmoothing(Weight, WeightVelocity, bCanSee ? 1.0f : 0.0f, 0.0f, DeltaTime, LookWeightSmoothing);
		Weight = FMath::Clamp(Weight, 0.0f, 1.0f);
	}
}

void FAnimNode_VaesenNpcLook::Evaluate_AnyThread(FPoseContext& Output)
{
	Source.Evaluate(Output);
	if (Weight < 0.005f || Chain.IsEmpty())
	{
		return;
	}

	const FBoneContainer& Bones = Output.Pose.GetBoneContainer();
	const FCompactPoseBoneIndex Head = VaesenNpcAnim::CompactIndex(Chain.Last().Bone, Bones);
	if (Head == INDEX_NONE)
	{
		return;
	}

	// From where the animation has the face to where it should be.
	FCSPose<FCompactPose> Before;
	Before.InitPose(Output.Pose);
	const FRotator Face = Before.GetComponentSpaceTransform(Head).GetRotation().RotateVector(FaceAxis).Rotation();
	const FRotator Goal(Angles.Y, VaesenNpcAnim::MeshForwardYaw + BodyYaw + Angles.X, 0.0);
	const FQuat Swing = Goal.Quaternion() * FRotator(Face.Pitch, Face.Yaw, 0.0).Quaternion().Inverse();

	FCSPose<FCompactPose> After;
	After.InitPose(Output.Pose);
	for (FLink& Link : Chain)
	{
		const FCompactPoseBoneIndex Index = VaesenNpcAnim::CompactIndex(Link.Bone, Bones);
		if (Index == INDEX_NONE)
		{
			continue;
		}
		FTransform Bone = After.GetComponentSpaceTransform(Index);
		Bone.SetRotation((FQuat::Slerp(FQuat::Identity, Swing, Link.Share * Weight) * Bone.GetRotation()).GetNormalized());
		After.SetComponentSpaceTransform(Index, Bone);
	}
	FCSPose<FCompactPose>::ConvertComponentPosesToLocalPosesSafe(After, Output.Pose);
}

// --- The feet ---

void FAnimNode_VaesenNpcFeet::Initialize_AnyThread(const FAnimationInitializeContext& Context)
{
	FAnimNode_Base::Initialize_AnyThread(Context);
	Source.Initialize(Context);
	Pelvis.BoneName = TEXT("pelvis");
	Feet[0].BoneName = TEXT("foot_l");
	Feet[1].BoneName = TEXT("foot_r");
}

void FAnimNode_VaesenNpcFeet::CacheBones_AnyThread(const FAnimationCacheBonesContext& Context)
{
	Source.CacheBones(Context);
	const FBoneContainer& Bones = Context.AnimInstanceProxy->GetRequiredBones();
	Pelvis.Initialize(Bones);
	Feet[0].Initialize(Bones);
	Feet[1].Initialize(Bones);
}

void FAnimNode_VaesenNpcFeet::Evaluate_AnyThread(FPoseContext& Output)
{
	Source.Evaluate(Output);

	const FBoneContainer& Bones = Output.Pose.GetBoneContainer();
	const FCompactPoseBoneIndex Hips = VaesenNpcAnim::CompactIndex(Pelvis, Bones);
	if (Hips == INDEX_NONE || (FMath::Abs(Ground[0]) < 0.1f && FMath::Abs(Ground[1]) < 0.1f))
	{
		return;
	}

	FCSPose<FCompactPose> Before;
	Before.InitPose(Output.Pose);
	FCSPose<FCompactPose> After;
	After.InitPose(Output.Pose);

	// The hips go down to where the lower foot can reach; on ground that is higher under both, up.
	FTransform HipsTransform = After.GetComponentSpaceTransform(Hips);
	HipsTransform.AddToTranslation(FVector(0.0, 0.0, FMath::Min(Ground[0], Ground[1])));
	After.SetComponentSpaceTransform(Hips, HipsTransform);

	for (int32 Side = 0; Side < 2; ++Side)
	{
		const FCompactPoseBoneIndex Foot = VaesenNpcAnim::CompactIndex(Feet[Side], Bones);
		const FCompactPoseBoneIndex Knee = Foot != INDEX_NONE ? Bones.GetParentBoneIndex(Foot) : FCompactPoseBoneIndex(INDEX_NONE);
		const FCompactPoseBoneIndex Hip = Knee != INDEX_NONE ? Bones.GetParentBoneIndex(Knee) : FCompactPoseBoneIndex(INDEX_NONE);
		if (Hip == INDEX_NONE)
		{
			continue;
		}
		FTransform HipTransform = After.GetComponentSpaceTransform(Hip);
		FTransform KneeTransform = After.GetComponentSpaceTransform(Knee);
		FTransform FootTransform = After.GetComponentSpaceTransform(Foot);
		const FQuat FootRotation = FootTransform.GetRotation();
		const FVector Goal = Before.GetComponentSpaceTransform(Foot).GetTranslation() + FVector(0.0, 0.0, Ground[Side]);
		// The knee keeps pointing the way it does.
		const FVector Middle = (HipTransform.GetTranslation() + FootTransform.GetTranslation()) * 0.5;
		FVector Out = (KneeTransform.GetTranslation() - Middle).GetSafeNormal();
		if (Out.IsNearlyZero())
		{
			Out = FVector::YAxisVector;
		}
		AnimationCore::SolveTwoBoneIK(HipTransform, KneeTransform, FootTransform, KneeTransform.GetTranslation() + Out * 50.0, Goal, false, 1.0, 1.0);
		FootTransform.SetRotation(FootRotation);
		After.SetComponentSpaceTransform(Hip, HipTransform);
		After.SetComponentSpaceTransform(Knee, KneeTransform);
		After.SetComponentSpaceTransform(Foot, FootTransform);
	}
	FCSPose<FCompactPose>::ConvertComponentPosesToLocalPosesSafe(After, Output.Pose);
}

// --- All of them ---

void FVaesenNpcAnimProxy::Initialize(UAnimInstance* InAnimInstance)
{
	History.PoseCount = 3;
	History.SamplingInterval = 0.04f;
	History.CollectedBones = { FBoneReference(TEXT("root")), FBoneReference(TEXT("pelvis")), FBoneReference(TEXT("foot_l")), FBoneReference(TEXT("foot_r")) };
	History.Source.SetLinkNode(&Motion);
	Feet.Source.SetLinkNode(&History);
	Look.Source.SetLinkNode(&Feet);
	FAnimInstanceProxy::Initialize(InAnimInstance);
}

void FVaesenNpcAnimProxy::GetCustomNodes(TArray<FAnimNode_Base*>& OutNodes)
{
	OutNodes.Append({ &Motion, &History, &Feet, &Look });
}
