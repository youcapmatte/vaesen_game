#pragma once

#include "CoreMinimal.h"
#include "Animation/AnimationAsset.h"
#include "GameFramework/Character.h"
#include "Riding/VaesenRidingTypes.h"
#include "VaesenHorse.generated.h"

class AVaesenPlayerCharacter;
class UAnimSequence;
class UBlendSpace;
class UBoxComponent;
class USceneComponent;
class USkeletalMeshComponent;
class UVaesenInteractionComponent;
class UVaesenRidingAnimInstance;

/**
 * A horse a player can ride (Docs/Horse-Riding.md). BP_VaesenHorse gives it its body, tack and animations (the Horse
 * Animset pack); the plain class shows a grey block horse, so riding can be tried without any art.
 *
 * Looking at it shows the "Ride" card; interacting puts the player in the saddle (AVaesenPlayerCharacter::MountHorse,
 * on the server). While ridden the horse has no will and no collision of its own: it is carried under its rider, whose
 * own movement moves like a horse (Movement below, UVaesenCharacterMovementComponent). So the player's character
 * stays the player's pawn, and everything that hangs on it (inventory, interaction, voice, the camera) goes on
 * working from the saddle. Getting off leaves the horse standing where it is.
 *
 * Animation: the horse and its rider both run UVaesenRidingAnimInstance, each with its own animations. The horse works
 * out once a frame how fast it goes, how hard it turns and where in its stride it is, and gives that to both, so the
 * rider moves with the horse; a jump (the rider's jump key; the rider's movement leaves the ground) is one animation
 * on each, kept at the same moment; the rider's seat rises, falls and banks with the horse's back (Seat Bone), and the ends of the
 * reins are held in the rider's hands.
 *
 * Who rides it is the rider's to say (the rider's mount state replicates); the horse only keeps a note of it.
 */
UCLASS()
class VAESENGAME_API AVaesenHorse : public ACharacter
{
	GENERATED_BODY()

public:
	AVaesenHorse();

	virtual void OnConstruction(const FTransform& Transform) override;
	virtual void Tick(float DeltaSeconds) override;

	/** A ridden horse goes as fast as its rider. */
	virtual FVector GetVelocity() const override;

	UFUNCTION(BlueprintPure, Category = "Riding")
	AVaesenPlayerCharacter* GetRider() const { return Rider; }

	UFUNCTION(BlueprintPure, Category = "Riding")
	bool IsRidden() const { return Rider != nullptr; }

	/** The gait its rider asks for; Walk when nobody rides it. Right on the rider's own machine and the server. */
	UFUNCTION(BlueprintPure, Category = "Riding")
	EVaesenGait GetGait() const;

	/** How it moves under a rider. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding")
	FVaesenMountMovement Movement;

	// --- The horse's own animation ---

	/** Speed across (cm/s), turning up (-1 left .. 1 right). On the horse's skeleton. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	TObjectPtr<UBlendSpace> HorseLocomotion;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	TObjectPtr<UAnimSequence> HorseIdle;

	/**
	 * Its jumps, slowest pace first. In the air the horse (and its rider) plays the one for its speed: from the
	 * take-off, through the air at the pace of the real jump, and the landing when the ground is there. Falling off
	 * an edge is the second half of the same.
	 */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	TArray<FVaesenMountJump> Jumps;

	/** The bone of the horse's back the saddle sits on; the rider's seat rises and falls with it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	FName SeatBone = TEXT("CG");

	/** How high Seat Bone is above the horse's feet when the horse stands. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation", meta = (Units = "cm"))
	float SeatBoneRestHeight = 135.0f;

	/** The bones at the rider's end of the reins; held in the rider's hands while mounted. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	FName ReinBoneLeft = TEXT("Reins_Bn_Hand_L");

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Animation")
	FName ReinBoneRight = TEXT("Reins_Bn_Hand_R");

	// --- The rider's animation (on the player mannequin's skeleton) ---

	/** The same shape as Horse Locomotion, sample for sample. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UBlendSpace> RiderLocomotion;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UAnimSequence> RiderIdle;

	/**
	 * Getting on and off, from the horse's left and right. Their root bone carries the rider between the ground
	 * beside the horse and the saddle (Seat Height above the horse's feet), relative to the horse's feet.
	 */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UAnimSequence> RiderMountLeft;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UAnimSequence> RiderMountRight;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UAnimSequence> RiderDismountLeft;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	TObjectPtr<UAnimSequence> RiderDismountRight;

	/** How high the rider's root (the feet of a standing body) is above the horse's feet when seated. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider", meta = (Units = "cm"))
	float SeatHeight = 68.0f;

	/** How much higher the rider's eyes are than on foot: the camera and the reach for interaction rise by it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider", meta = (Units = "cm"))
	float RiderRaise = 60.0f;

	/** The rider's capsule is this wide while mounted, so the horse doesn't pass through walls. 0 = as on foot. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider", meta = (ClampMin = "0", Units = "cm"))
	float MountedCapsuleRadius = 55.0f;

	/** How far to its side a rider gets on and off when there is no animation to say. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider", meta = (ClampMin = "0", Units = "cm"))
	float DismountDistance = 60.0f;

	/** The rider's hand bones, and how far along the hand (toward the middle finger) the rein is gripped, 0..1. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	FName RiderHandLeft = TEXT("hand_l");

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	FName RiderHandRight = TEXT("hand_r");

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	FName RiderFingerLeft = TEXT("middle_01_l");

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Riding|Rider")
	FName RiderFingerRight = TEXT("middle_01_r");

	UAnimSequence* GetMountAnimation(bool bRightSide) const { return bRightSide ? RiderMountRight : RiderMountLeft; }
	UAnimSequence* GetDismountAnimation(bool bRightSide) const { return bRightSide ? RiderDismountRight : RiderDismountLeft; }

	// --- Called by AVaesenPlayerCharacter as its mount changes; every machine ---

	/** Goes under InRider and gives up its own collision and movement. */
	void AcceptRider(AVaesenPlayerCharacter* InRider);

	/** Stands on its own again, where it is. */
	void ReleaseRider(AVaesenPlayerCharacter* InRider);

protected:
	virtual void BeginPlay() override;
	virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;

	/** Saddle and reins: skeletal meshes on the horse's skeleton that follow its pose. Meshes assigned in the Blueprint. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Riding")
	TObjectPtr<USkeletalMeshComponent> Saddle;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Riding")
	TObjectPtr<USkeletalMeshComponent> Reins;

	/** The "Ride" card and the interact key. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Riding")
	TObjectPtr<UVaesenInteractionComponent> Interaction;

	/** What the player's look hits: the horse's body, which its capsule only covers the middle of. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Riding")
	TObjectPtr<UBoxComponent> InteractionBounds;

	/** The block horse shown while the horse has no skeletal mesh. */
	UPROPERTY(VisibleAnywhere, Category = "Riding")
	TObjectPtr<USceneComponent> Placeholder;

private:
	UFUNCTION()
	void HandleInteract(AVaesenPlayerCharacter* Character);

	void UpdatePlaceholder();

	/** Works out this frame's ride state and hands it to the horse's and the rider's animation. */
	void UpdateAnimation(float DeltaSeconds);

	/** Starts, runs and ends the jump animation from whether the rider's movement is in the air. */
	void UpdateLeap(float DeltaSeconds, float Speed);

	/** Where Seat Bone is in Animation at Time, in the mesh's space. (The bone hangs straight off the root.) */
	FTransform GetSeatBoneTransform(const UAnimSequence* Animation, float Time) const;

	UPROPERTY(Transient)
	TObjectPtr<AVaesenPlayerCharacter> Rider;

	FVaesenRideAnimState AnimState;
	TArray<FBlendSampleData> AnimSamples;
	int32 AnimTriangulationIndex = INDEX_NONE;
	float LastYaw = 0.0f;

	// The jump being shown: which of Jumps, where in the horse's animation, and how much of the pose it is.
	int32 LeapIndex = INDEX_NONE;
	float LeapTime = 0.0f;
	float LeapAge = 0.0f;
	float LeapWeight = 0.0f;
	float AirTime = 0.0f;
	bool bLeapLanded = false;
	float ReinWeight = 0.0f;
};
