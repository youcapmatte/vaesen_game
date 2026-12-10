#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "ActiveGameplayEffectHandle.h"
#include "GameplayTagContainer.h"
#include "Abilities/VaesenConditions.h"
#include "VaesenVitalsComponent.generated.h"

class AVaesenBaseCharacter;
class UAbilitySystemComponent;
class UVaesenAttributeSet;

/**
 * Keeps a character's pools and what follows from them (Docs/Stats-And-Injuries.md). Server only; what it decides
 * reaches clients as gameplay tags, attributes and cues. There is no bar anywhere: this is how the pools show.
 *
 *   Stamina    drains while sprinting (less with Endurance), comes back when left alone, not while bleeding.
 *              Under 40%: State.Winded. Under 15%: State.Exhausted (no sprinting). At 0: State.Collapsed for a moment.
 *   Composure  comes back slowly; pain wears it down.
 *              Under 50%: State.Uneasy. Under 20%: State.Terrified. At 0: State.Broken for a moment.
 *   Pain       what is felt is Pain less PainTolerance. Low, medium and high each bring their modifiers
 *              (State.InPain, .Medium, .High); from medium the character groans aloud and loses Composure; at high
 *              it may black out (State.Unconscious).
 *
 * Every number is in Project Settings > Vaesen Rules.
 */
UCLASS(ClassGroup = (Vaesen))
class VAESENGAME_API UVaesenVitalsComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	UVaesenVitalsComponent();

	virtual void BeginPlay() override;
	virtual void TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction) override;

	/** Server: takes Stamina (a swing, a climb), more or less by what the character's condition makes of it. Returns what was taken. */
	float SpendStamina(float Amount);

	/** Server: takes Composure (a fright, the Sight). */
	void LoseComposure(float Amount);

	/**
	 * Server: whether the character can do something delicate now (a lock, surgery, a ritual, the Sight). Always in
	 * little pain; in medium pain or worse it is a Resolve + Concentration check, and failing it is no.
	 */
	bool CanDoDelicateTask();

	/**
	 * Server: something frightening of Fear 1 to 3, met with Companions others near. A Resolve + Nerve check; failing
	 * it costs Composure in full, holding a share of it. Returns whether the character held. Composure at 0 breaks.
	 */
	bool Frighten(int32 Fear, int32 Companions);

private:
	/** Puts a state on or takes it off: its tag and its modifiers, as one condition. */
	void SetState(const FGameplayTag& State, bool bOn, TConstArrayView<FVaesenStatModifier> Modifiers);

	/** The state for Seconds, with nothing but its tag. */
	void StartTimedState(const FGameplayTag& State, float Seconds);

	void TickStamina(float DeltaTime);
	void TickComposure(float DeltaTime);
	void TickPain(float DeltaTime);

	UPROPERTY()
	TObjectPtr<AVaesenBaseCharacter> Character;

	UPROPERTY()
	TObjectPtr<UAbilitySystemComponent> AbilitySystem;

	UPROPERTY()
	TObjectPtr<const UVaesenAttributeSet> Attributes;

	TMap<FGameplayTag, FActiveGameplayEffectHandle> States;

	/** World time before which Stamina does not come back. */
	float StaminaRestsUntil = 0.0f;
	float NextGroanAt = 0.0f;
	float NextBlackoutCheckAt = 0.0f;
};
