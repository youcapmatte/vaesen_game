#pragma once

#include "CoreMinimal.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Riding/VaesenRidingTypes.h"
#include "VaesenCharacterMovementComponent.generated.h"

/**
 * Movement of every Vaesen character. On foot it is the engine's own. While riding (StartRiding, see AVaesenHorse and
 * Docs/Horse-Riding.md) the character moves like the horse under it:
 *   - it goes where it faces and turns toward where the rider points it at the mount's turn rate, so it rides in
 *     arcs instead of stepping sideways, and slows into tight turns;
 *   - its top speed is the gait's, with the mount's acceleration and braking. It trots unless the rider holds the
 *     gallop key (gallop) or has switched to walking;
 *   - a jump is the mount's: as high as it jumps, and forward even from standing. It is the engine's own jump
 *     otherwise (the jump key travels with each move), so it is predicted and corrected like one on foot.
 *
 * The gait is the rider's input. It travels to the server with each move (two of the saved move's custom flags), so
 * the player's own machine and the server always agree on the speed and a change of gait never causes a correction.
 * Other players' machines don't know the gait; they see the speed.
 */
UCLASS()
class VAESENGAME_API UVaesenCharacterMovementComponent : public UCharacterMovementComponent
{
	GENERATED_BODY()

public:
	/** The character is on a mount that moves like this, from now on. Every machine, as the mount replicates. */
	void StartRiding(const FVaesenMountMovement& MountMovement);
	void StopRiding();

	UFUNCTION(BlueprintPure, Category = "Riding")
	bool IsRiding() const { return bRiding; }

	/** The gait asked for. Right on the rider's own machine and the server. */
	UFUNCTION(BlueprintPure, Category = "Riding")
	EVaesenGait GetGait() const;

	/** Rider's input, the rider's own machine only: the gallop key is down (gallop for as long), or up. */
	UFUNCTION(BlueprintCallable, Category = "Riding")
	void SetWantsGallop(bool bGallop);

	/** Rider's input, the rider's own machine only: between walking and trotting. */
	UFUNCTION(BlueprintCallable, Category = "Riding")
	void ToggleWalk();

	/**
	 * The mount stands still (the rider is climbing on or off). Each machine sets it for its own copy as the climb
	 * plays; the rider's machine also drops its movement input for as long.
	 */
	void SetRideLocked(bool bLocked) { bRideLocked = bLocked; }
	bool IsRideLocked() const { return bRideLocked; }

	/**
	 * On foot, the gallop key is the sprint key. Whether the character is sprinting now: the key is held and nothing
	 * forbids it (State.Exhausted, State.Downed, an injury with Injury.Block.Sprint). The same on the player's machine
	 * and the server: the key travels with every move, the tags replicate.
	 */
	bool IsSprinting() const;

	virtual float GetMaxSpeed() const override;
	virtual float GetMaxAcceleration() const override;
	virtual float GetMaxBrakingDeceleration() const override;
	virtual FRotator GetDeltaRotation(float DeltaTime) const override;
	virtual void CalcVelocity(float DeltaTime, float Friction, bool bFluid, float BrakingDeceleration) override;
	virtual bool DoJump(bool bReplayingMoves, float DeltaTime) override;
	virtual FNetworkPredictionData_Client* GetPredictionData_Client() const override;

protected:
	virtual void UpdateFromCompressedFlags(uint8 Flags) override;

private:
	friend class FVaesenSavedMove;

	bool bRiding = false;
	FVaesenMountMovement Riding;

	bool bRideLocked = false;

	/** The rider's gait keys: bit 0 gallop held, bit 1 walking. Sent with every move. */
	uint8 GaitKeys = 0;

	/** Below 1 while the mount is turning tightly; set around CalcVelocity only. */
	float TurnSpeedScale = 1.0f;
};
