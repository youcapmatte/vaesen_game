#pragma once

#include "CoreMinimal.h"
#include "VaesenRidingTypes.generated.h"

class AVaesenHorse;
class UAnimSequence;

/** How fast a ridden horse is asked to go: a trot unless the rider holds it back to a walk or drives it to a gallop. */
UENUM(BlueprintType)
enum class EVaesenGait : uint8
{
	Walk,
	Trot,
	Gallop
};

/**
 * How a mount moves under its rider. Set on the horse; the rider's movement uses it while mounted. The default speeds
 * are the ones the horse's animations were made at (Horse Animset: walk, trot, and its sprint for the gallop), so the
 * hooves don't slide.
 */
USTRUCT(BlueprintType)
struct VAESENGAME_API FVaesenMountMovement
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float WalkSpeed = 131.0f;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float TrotSpeed = 310.0f;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float GallopSpeed = 1013.0f;

	/** How quickly it gathers speed. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0"))
	float Acceleration = 500.0f;

	/** How quickly it slows when the rider lets go. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0"))
	float BrakingDeceleration = 700.0f;

	/** How fast it turns toward where the rider points it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "deg/s"))
	float TurnRate = 110.0f;

	/**
	 * Share of its speed it keeps while pointed straight behind itself; pointed sideways it keeps halfway between that
	 * and all of it. So it slows into tight turns, but a turn at the gallop stays a gallop.
	 */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0.05", ClampMax = "1"))
	float TightTurnSpeedFraction = 0.5f;

	/** How fast it leaves the ground in a jump. 450 clears about a metre. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float JumpSpeed = 450.0f;

	/** A jump carries it forward at least this fast, so a jump from standing clears what is in front of it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float StandingJumpSpeed = 350.0f;

	float GetSpeed(EVaesenGait Gait) const
	{
		switch (Gait)
		{
		case EVaesenGait::Walk:   return WalkSpeed;
		case EVaesenGait::Gallop: return GallopSpeed;
		default:                  return TrotSpeed;
		}
	}
};

/**
 * A jump as the horse and its rider animate it: the pack has one for each pace it is jumped from. The two animations
 * are the same jump (gathering, off the ground, in the air, landing, on into the stride); the times are in the horse's.
 */
USTRUCT(BlueprintType)
struct VAESENGAME_API FVaesenMountJump
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Riding")
	TObjectPtr<UAnimSequence> Horse;

	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Riding")
	TObjectPtr<UAnimSequence> Rider;

	/** Used from this ground speed up, until the next jump's. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Riding", meta = (ClampMin = "0", Units = "cm/s"))
	float MinSpeed = 0.0f;

	/** When the hooves leave the ground, and when they are back on it. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Riding", meta = (ClampMin = "0", Units = "s"))
	float TakeoffTime = 0.4f;

	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Riding", meta = (ClampMin = "0", Units = "s"))
	float LandTime = 1.1f;
};

/** Where a rider is in getting on and off. */
UENUM(BlueprintType)
enum class EVaesenRidePhase : uint8
{
	OnFoot,
	/** In the saddle, or climbing into it (the climb is the first moments of riding). */
	Riding,
	/** Climbing down; the horse stands. */
	Dismounting
};

/** A character's riding, as the server says it and every machine shows it. */
USTRUCT()
struct VAESENGAME_API FVaesenMountState
{
	GENERATED_BODY()

	UPROPERTY()
	TObjectPtr<AVaesenHorse> Horse;

	UPROPERTY()
	EVaesenRidePhase Phase = EVaesenRidePhase::OnFoot;

	/** The side of the horse the rider gets on or off at. */
	UPROPERTY()
	bool bRightSide = false;

	/** Server world time the phase began, so everyone plays the climb from the same moment (and latecomers skip it). */
	UPROPERTY()
	float PhaseStartTime = 0.0f;

	/** Mounting: where the rider stood, from where the mounting animation begins (in the rider's mesh space). Eased away. */
	UPROPERTY()
	FVector_NetQuantize StartOffset = FVector::ZeroVector;
};

/** What horse and rider animate from, worked out once a frame by the horse so the two stay in step. */
struct FVaesenRideAnimState
{
	/** Ground speed (cm/s) and turning (-1 hard left .. 1 hard right): the place in the locomotion blend spaces. */
	float Speed = 0.0f;
	float Turn = 0.0f;

	/** Where in the stride, 0..1. Every gait's cycle runs on it, so gaits blend in step and so do horse and rider. */
	float Phase = 0.0f;

	/** Seconds into the standing animation. */
	float IdleTime = 0.0f;

	/** 0 standing .. 1 moving at a walk or more. */
	float MoveAlpha = 0.0f;

	/**
	 * How the horse's back has moved from where it rests, now: up and down with the stride, banked into a turn at the
	 * gallop. In the rider's mesh space; the saddle, and the rider in it, go with it.
	 */
	FTransform SeatDelta = FTransform::Identity;
};
