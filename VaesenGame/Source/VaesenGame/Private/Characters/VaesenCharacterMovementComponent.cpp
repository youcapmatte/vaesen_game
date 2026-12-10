#include "Characters/VaesenCharacterMovementComponent.h"

#include "AbilitySystemComponent.h"
#include "AbilitySystemGlobals.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenRulesSettings.h"
#include "GameFramework/Character.h"

/** A move as the client saved it, with the gait it was made at. */
class FVaesenSavedMove : public FSavedMove_Character
{
public:
	uint8 SavedGaitKeys = 0;

	virtual void Clear() override
	{
		FSavedMove_Character::Clear();
		SavedGaitKeys = 0;
	}

	virtual uint8 GetCompressedFlags() const override
	{
		uint8 Flags = FSavedMove_Character::GetCompressedFlags();
		if (SavedGaitKeys & 1)
		{
			Flags |= FLAG_Custom_0;
		}
		if (SavedGaitKeys & 2)
		{
			Flags |= FLAG_Custom_1;
		}
		return Flags;
	}

	virtual bool CanCombineWith(const FSavedMovePtr& NewMove, ACharacter* InCharacter, float MaxDelta) const override
	{
		return SavedGaitKeys == static_cast<const FVaesenSavedMove*>(NewMove.Get())->SavedGaitKeys
			&& FSavedMove_Character::CanCombineWith(NewMove, InCharacter, MaxDelta);
	}

	virtual void SetMoveFor(ACharacter* C, float InDeltaTime, FVector const& NewAccel, FNetworkPredictionData_Client_Character& ClientData) override
	{
		FSavedMove_Character::SetMoveFor(C, InDeltaTime, NewAccel, ClientData);
		if (const UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(C->GetCharacterMovement()))
		{
			SavedGaitKeys = Movement->GaitKeys;
		}
	}

	virtual void PrepMoveFor(ACharacter* C) override
	{
		FSavedMove_Character::PrepMoveFor(C);
		if (UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(C->GetCharacterMovement()))
		{
			Movement->GaitKeys = SavedGaitKeys;
		}
	}
};

class FVaesenNetworkPredictionData_Client : public FNetworkPredictionData_Client_Character
{
public:
	explicit FVaesenNetworkPredictionData_Client(const UCharacterMovementComponent& ClientMovement)
		: FNetworkPredictionData_Client_Character(ClientMovement)
	{
	}

	virtual FSavedMovePtr AllocateNewMove() override
	{
		return FSavedMovePtr(new FVaesenSavedMove());
	}
};

FNetworkPredictionData_Client* UVaesenCharacterMovementComponent::GetPredictionData_Client() const
{
	if (!ClientPredictionData)
	{
		UVaesenCharacterMovementComponent* const MutableThis = const_cast<UVaesenCharacterMovementComponent*>(this);
		MutableThis->ClientPredictionData = new FVaesenNetworkPredictionData_Client(*this);
	}
	return ClientPredictionData;
}

void UVaesenCharacterMovementComponent::UpdateFromCompressedFlags(uint8 Flags)
{
	Super::UpdateFromCompressedFlags(Flags);
	GaitKeys = ((Flags & FSavedMove_Character::FLAG_Custom_0) ? 1 : 0) | ((Flags & FSavedMove_Character::FLAG_Custom_1) ? 2 : 0);
}

void UVaesenCharacterMovementComponent::StartRiding(const FVaesenMountMovement& MountMovement)
{
	Riding = MountMovement;
	bRiding = true;
	// Every ride starts at a trot. (The server takes the gait from the rider's moves.)
	GaitKeys = 0;
}

void UVaesenCharacterMovementComponent::StopRiding()
{
	bRiding = false;
	bRideLocked = false;
	GaitKeys = 0;
}

EVaesenGait UVaesenCharacterMovementComponent::GetGait() const
{
	// Galloping wins: the key is held for it.
	return (GaitKeys & 1) ? EVaesenGait::Gallop : (GaitKeys & 2) ? EVaesenGait::Walk : EVaesenGait::Trot;
}

void UVaesenCharacterMovementComponent::SetWantsGallop(bool bGallop)
{
	GaitKeys = bGallop ? (GaitKeys | 1) : (GaitKeys & ~1);
}

void UVaesenCharacterMovementComponent::ToggleWalk()
{
	GaitKeys ^= 2;
}

float UVaesenCharacterMovementComponent::GetMaxSpeed() const
{
	if (bRiding)
	{
		return bRideLocked ? 0.0f : Riding.GetSpeed(GetGait()) * TurnSpeedScale;
	}

	// On foot: what the character's condition makes of its speed (Docs/Stats-And-Injuries.md).
	const float Speed = Super::GetMaxSpeed();
	const UAbilitySystemComponent* const AbilitySystem = UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(CharacterOwner);
	if (!AbilitySystem || MovementMode == MOVE_Flying || MovementMode == MOVE_Custom)
	{
		return Speed;
	}
	if (AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Collapsed) || AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Unconscious)
		|| AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Broken))
	{
		return 0.0f;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	if (AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Downed))
	{
		return Speed * Rules->DownedSpeedMultiplier;
	}
	const float Condition = AbilitySystem->GetNumericAttribute(UVaesenConditionSet::GetMoveSpeedMultiplierAttribute());
	const float Sprint = !IsSprinting() ? 1.0f
		: AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Winded) ? Rules->WindedSprintSpeedMultiplier : Rules->SprintSpeedMultiplier;
	return Speed * Condition * Sprint;
}

bool UVaesenCharacterMovementComponent::IsSprinting() const
{
	if (bRiding || !(GaitKeys & 1))
	{
		return false;
	}
	const UAbilitySystemComponent* const AbilitySystem = UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(CharacterOwner);
	return !AbilitySystem || !(AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Exhausted) || AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Downed)
		|| AbilitySystem->HasMatchingGameplayTag(VaesenTags::Injury_Block_Sprint));
}

float UVaesenCharacterMovementComponent::GetMaxAcceleration() const
{
	return bRiding ? Riding.Acceleration : Super::GetMaxAcceleration();
}

float UVaesenCharacterMovementComponent::GetMaxBrakingDeceleration() const
{
	return bRiding ? Riding.BrakingDeceleration : Super::GetMaxBrakingDeceleration();
}

FRotator UVaesenCharacterMovementComponent::GetDeltaRotation(float DeltaTime) const
{
	if (!bRiding)
	{
		return Super::GetDeltaRotation(DeltaTime);
	}
	return bRideLocked ? FRotator::ZeroRotator : FRotator(0.0f, Riding.TurnRate * DeltaTime, 0.0f);
}

void UVaesenCharacterMovementComponent::CalcVelocity(float DeltaTime, float Friction, bool bFluid, float BrakingDeceleration)
{
	if (bRiding && IsFalling())
	{
		// In the air a horse keeps the speed it left the ground with (on foot, a character brakes in the air).
		Friction = 0.0f;
		BrakingDeceleration = 0.0f;
	}
	if (!bRiding || !UpdatedComponent || Acceleration.IsNearlyZero())
	{
		Super::CalcVelocity(DeltaTime, Friction, bFluid, BrakingDeceleration);
		return;
	}

	// Acceleration is where the rider points the horse. The horse turns toward that (the rotation step uses it,
	// at the mount's turn rate) but only ever drives the way it faces; the tighter the turn, the slower it goes.
	const FVector Wanted = Acceleration;
	const FVector Forward = UpdatedComponent->GetForwardVector().GetSafeNormal2D();
	const float Along = 0.5f + 0.5f * (float)FVector::DotProduct(Wanted.GetSafeNormal2D(), Forward);

	Acceleration = Forward * Wanted.Size();
	TurnSpeedScale = FMath::Lerp(Riding.TightTurnSpeedFraction, 1.0f, Along);
	Super::CalcVelocity(DeltaTime, Friction, bFluid, BrakingDeceleration);
	TurnSpeedScale = 1.0f;
	Acceleration = Wanted;
}

bool UVaesenCharacterMovementComponent::DoJump(bool bReplayingMoves, float DeltaTime)
{
	if (!bRiding)
	{
		return Super::DoJump(bReplayingMoves, DeltaTime);
	}
	if (bRideLocked)
	{
		return false;
	}

	const float OnFoot = JumpZVelocity;
	JumpZVelocity = Riding.JumpSpeed;
	const bool bJumped = Super::DoJump(bReplayingMoves, DeltaTime);
	JumpZVelocity = OnFoot;

	if (bJumped && UpdatedComponent)
	{
		// A horse jumps forward, also from standing.
		const FVector Forward = UpdatedComponent->GetForwardVector().GetSafeNormal2D();
		const float Along = (float)FVector::DotProduct(Velocity, Forward);
		if (Along < Riding.StandingJumpSpeed)
		{
			Velocity += Forward * (Riding.StandingJumpSpeed - Along);
		}
	}
	return bJumped;
}
