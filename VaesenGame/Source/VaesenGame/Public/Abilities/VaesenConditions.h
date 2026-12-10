#pragma once

#include "CoreMinimal.h"
#include "AbilitySystemComponent.h"
#include "AttributeSet.h"
#include "GameplayEffect.h"
#include "Abilities/VaesenAttributeSet.h"
#include "VaesenConditions.generated.h"

/**
 * What states, injuries and remedies push up and down, each a multiplier that rests at 1: 0.7 is "30% slower".
 * Nothing sets them directly; conditions add to them (UVaesenConditionEffect), and movement, weapons and the camera
 * read them. Every character has one.
 */
UCLASS()
class VAESENGAME_API UVaesenConditionSet : public UAttributeSet
{
	GENERATED_BODY()

public:
	UVaesenConditionSet();

	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;
	virtual void PreAttributeChange(const FGameplayAttribute& Attribute, float& NewValue) override;

	/** Speed on foot. */
	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_MoveSpeedMultiplier, Category = "Condition")
	FGameplayAttributeData MoveSpeedMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, MoveSpeedMultiplier)

	/** How much a held weapon's aim wanders. Never whether an aimed shot hits. */
	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_SwayMultiplier, Category = "Condition")
	FGameplayAttributeData SwayMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, SwayMultiplier)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_ReloadSpeedMultiplier, Category = "Condition")
	FGameplayAttributeData ReloadSpeedMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, ReloadSpeedMultiplier)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_InteractionSpeedMultiplier, Category = "Condition")
	FGameplayAttributeData InteractionSpeedMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, InteractionSpeedMultiplier)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_MeleeDamageMultiplier, Category = "Condition")
	FGameplayAttributeData MeleeDamageMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, MeleeDamageMultiplier)

	/** How fast sprinting, striking and the like use Stamina up. */
	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_StaminaDrainMultiplier, Category = "Condition")
	FGameplayAttributeData StaminaDrainMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, StaminaDrainMultiplier)

	/** How loud the character's steps and breath are to those who listen. */
	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_NoiseMultiplier, Category = "Condition")
	FGameplayAttributeData NoiseMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, NoiseMultiplier)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_FieldOfViewMultiplier, Category = "Condition")
	FGameplayAttributeData FieldOfViewMultiplier;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenConditionSet, FieldOfViewMultiplier)

protected:
	UFUNCTION() void OnRep_MoveSpeedMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_SwayMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_ReloadSpeedMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_InteractionSpeedMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_MeleeDamageMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_StaminaDrainMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_NoiseMultiplier(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_FieldOfViewMultiplier(const FGameplayAttributeData& Old);
};

/** One change a condition makes: "Stat.MoveSpeed -0.3" is 30% slower, "Stat.Logic -2" two points of Logic, "Stat.Pain 15" pain. */
USTRUCT(BlueprintType)
struct FVaesenStatModifier
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Modifier", meta = (Categories = "Stat"))
	FGameplayTag Stat;

	/** Added. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Modifier")
	float Amount = 0.0f;

	FVaesenStatModifier() = default;
	FVaesenStatModifier(const FGameplayTag& InStat, float InAmount) : Stat(InStat), Amount(InAmount) {}
};

/**
 * The one effect every condition is: a state (winded), an injury (a sprained leg), a remedy (laudanum). What it
 * changes and which tags it gives are not in the class but in each application of it, taken from data: the amounts
 * ride on the spec (one for each stat of VAESEN_STATS, 0 for those the condition leaves alone) and the tags are the
 * spec's granted tags. So a new injury is a row in Project Settings > Vaesen Rules, never a new class.
 * Lasts until taken off. Apply with VaesenConditions::Apply.
 */
UCLASS()
class VAESENGAME_API UVaesenConditionEffect : public UGameplayEffect
{
	GENERATED_BODY()

public:
	UVaesenConditionEffect();
};

/** The same, ending by itself after the seconds its spec carries (Data.Duration). */
UCLASS()
class VAESENGAME_API UVaesenTimedConditionEffect : public UVaesenConditionEffect
{
	GENERATED_BODY()

public:
	UVaesenTimedConditionEffect();
};

/**
 * A bleeding wound: takes Stamina every second (how much is the spec's Data.Bleed) and gives State.Bleeding, until
 * taken off. One for each wound, so several bleed faster.
 */
UCLASS()
class VAESENGAME_API UVaesenBleedingEffect : public UGameplayEffect
{
	GENERATED_BODY()

public:
	UVaesenBleedingEffect();
};

namespace VaesenConditions
{
	/** The attribute a stat tag names, or an invalid one. */
	VAESENGAME_API FGameplayAttribute AttributeOf(const FGameplayTag& Stat);

	/**
	 * Server: puts a condition on the character and returns its handle (for taking it off). Seconds of 0 or less: it
	 * lasts until taken off. EffectClass is for an injury that brings its own class; it must read the same amounts.
	 */
	VAESENGAME_API FActiveGameplayEffectHandle Apply(UAbilitySystemComponent& AbilitySystem, TConstArrayView<FVaesenStatModifier> Modifiers,
		const FGameplayTagContainer& GrantedTags, float Seconds = 0.0f, TSubclassOf<UGameplayEffect> EffectClass = nullptr);

	/** Server: a wound that takes StaminaPerSecond until the handle is taken off. */
	VAESENGAME_API FActiveGameplayEffectHandle ApplyBleeding(UAbilitySystemComponent& AbilitySystem, float StaminaPerSecond);

	VAESENGAME_API void Remove(UAbilitySystemComponent& AbilitySystem, FActiveGameplayEffectHandle& Handle);
}
