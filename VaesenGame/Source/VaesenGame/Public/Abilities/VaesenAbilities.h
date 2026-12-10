#pragma once

#include "CoreMinimal.h"
#include "Abilities/GameplayAbility.h"
#include "Abilities/VaesenInjuryTypes.h"
#include "VaesenAbilities.generated.h"

class AVaesenBaseCharacter;

/**
 * Treating an injury: the two abilities every character has (Docs/Stats-And-Injuries.md). Server only; started by a
 * gameplay event (Ability.FirstAid or Ability.Surgery) whose target is the patient and whose magnitude is the key of
 * the injury on the patient (0: stabilise a downed patient, first aid only).
 *
 * It takes time (longer in pain: InteractionSpeedMultiplier), and the treater has to stay beside the patient and able
 * to work. Then a hidden check, harder the worse the injury:
 *
 *   passed            the injury is treated: no bleeding, twice the healing, its milder form if it has one;
 *                     a downed patient is stabilised
 *   failed            nothing but the time
 *   failed critically the injury becomes what it worsens into, if anything
 *
 * Surgery cannot be done on oneself, and in pain it first takes a Concentration check to begin at all.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenTreatAbility : public UGameplayAbility
{
	GENERATED_BODY()

public:
	UVaesenTreatAbility();

	virtual void ActivateAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
		const FGameplayAbilityActivationInfo ActivationInfo, const FGameplayEventData* TriggerEventData) override;
	virtual void EndAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
		const FGameplayAbilityActivationInfo ActivationInfo, bool bReplicateEndAbility, bool bWasCancelled) override;

protected:
	EVaesenTreatment Treatment = EVaesenTreatment::FirstAid;
	FGameplayTag Skill;
	FGameplayTag CheckType;
	FGameplayTag Trigger;

	/** Sets the event that starts it; for the subclasses' constructors, after Trigger is set. */
	void ListenForTrigger();

private:
	void Finish();

	/** Whether the treater is still beside the patient and able to work. */
	bool CanGoOn() const;

	TWeakObjectPtr<AVaesenBaseCharacter> Patient;
	int32 InjuryKey = 0;
	FTimerHandle Timer;
};

UCLASS()
class VAESENGAME_API UVaesenFirstAidAbility : public UVaesenTreatAbility
{
	GENERATED_BODY()

public:
	UVaesenFirstAidAbility();
};

UCLASS()
class VAESENGAME_API UVaesenSurgeryAbility : public UVaesenTreatAbility
{
	GENERATED_BODY()

public:
	UVaesenSurgeryAbility();
};

/**
 * Focus: the character steadies itself (less sway, see the rules' FocusModifiers) for as long as it is held, at a
 * steady cost in Composure. Started by the event Ability.Focus and ended by cancelling it, by running low on
 * Composure (State.Terrified) or by anything that stops the character acting. In pain it takes a Concentration check
 * to begin. While it lasts the character has State.Focused; what else focus shows (clues, the Sight) hangs on that tag.
 */
UCLASS()
class VAESENGAME_API UVaesenFocusAbility : public UGameplayAbility
{
	GENERATED_BODY()

public:
	UVaesenFocusAbility();

	virtual void ActivateAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
		const FGameplayAbilityActivationInfo ActivationInfo, const FGameplayEventData* TriggerEventData) override;
	virtual void EndAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
		const FGameplayAbilityActivationInfo ActivationInfo, bool bReplicateEndAbility, bool bWasCancelled) override;

private:
	void Drain();

	FActiveGameplayEffectHandle Focused;
	FTimerHandle Timer;
};
