#pragma once

#include "CoreMinimal.h"
#include "AbilitySystemComponent.h"
#include "AttributeSet.h"
#include "VaesenAttributeSet.generated.h"

#define VAESEN_ATTRIBUTE_ACCESSORS(ClassName, PropertyName) \
	GAMEPLAYATTRIBUTE_PROPERTY_GETTER(ClassName, PropertyName) \
	GAMEPLAYATTRIBUTE_VALUE_GETTER(PropertyName) \
	GAMEPLAYATTRIBUTE_VALUE_SETTER(PropertyName) \
	GAMEPLAYATTRIBUTE_VALUE_INITTER(PropertyName)

/**
 * What a character is and how it is doing (Docs/Stats-And-Injuries.md). Every character has one, players and NPCs.
 *
 * The six attributes are 1 to 10 and come from the investigator's record (the API), which belongs to the guild.
 * Sight is one of them but never grows like the others.
 *
 * The pools: Stamina (0 to MaxStamina) and Composure (0 to MaxComposure), full when a mystery starts, and Pain
 * (0 to 100), which is only ever the sum of what injuries and remedies add to it. MaxStamina, MaxComposure and
 * PainTolerance follow from Physique and Resolve by the formulas in Project Settings > Vaesen Rules
 * (UVaesenDerivedAttributesEffect); their base values stay 0. Nothing here is shown to the player as a bar.
 */
UCLASS()
class VAESENGAME_API UVaesenAttributeSet : public UAttributeSet
{
	GENERATED_BODY()

public:
	static constexpr float MinAttribute = 1.0f;
	static constexpr float MaxAttribute = 10.0f;
	static constexpr float MaxPain = 100.0f;

	UVaesenAttributeSet();

	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;
	virtual void PreAttributeChange(const FGameplayAttribute& Attribute, float& NewValue) override;
	virtual void PreAttributeBaseChange(const FGameplayAttribute& Attribute, float& NewValue) const override;
	virtual void PostAttributeChange(const FGameplayAttribute& Attribute, float OldValue, float NewValue) override;
	virtual void PostGameplayEffectExecute(const struct FGameplayEffectModCallbackData& Data) override;

	/** The attribute a tag names (Attribute.Physique...), or an invalid one. */
	static FGameplayAttribute AttributeOf(const FGameplayTag& AttributeTag);

	/** The six attributes with their tags, in the order they are listed everywhere. */
	static const TArray<TPair<FGameplayTag, FGameplayAttribute>>& CoreAttributes();

	/** Pain that is felt: Pain less PainTolerance, never below 0. */
	float GetEffectivePain() const { return FMath::Max(0.0f, GetPain() - GetPainTolerance()); }

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Physique, Category = "Attributes")
	FGameplayAttributeData Physique;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Physique)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Precision, Category = "Attributes")
	FGameplayAttributeData Precision;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Precision)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Logic, Category = "Attributes")
	FGameplayAttributeData Logic;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Logic)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Empathy, Category = "Attributes")
	FGameplayAttributeData Empathy;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Empathy)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Resolve, Category = "Attributes")
	FGameplayAttributeData Resolve;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Resolve)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Sight, Category = "Attributes")
	FGameplayAttributeData Sight;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Sight)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Stamina, Category = "Pools")
	FGameplayAttributeData Stamina;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Stamina)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_MaxStamina, Category = "Pools")
	FGameplayAttributeData MaxStamina;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, MaxStamina)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Composure, Category = "Pools")
	FGameplayAttributeData Composure;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Composure)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_MaxComposure, Category = "Pools")
	FGameplayAttributeData MaxComposure;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, MaxComposure)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_Pain, Category = "Pools")
	FGameplayAttributeData Pain;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, Pain)

	UPROPERTY(BlueprintReadOnly, ReplicatedUsing = OnRep_PainTolerance, Category = "Pools")
	FGameplayAttributeData PainTolerance;
	VAESEN_ATTRIBUTE_ACCESSORS(UVaesenAttributeSet, PainTolerance)

protected:
	UFUNCTION() void OnRep_Physique(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Precision(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Logic(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Empathy(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Resolve(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Sight(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Stamina(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_MaxStamina(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Composure(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_MaxComposure(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_Pain(const FGameplayAttributeData& Old);
	UFUNCTION() void OnRep_PainTolerance(const FGameplayAttributeData& Old);

private:
	/** The value kept inside what the attribute may be. */
	float Clamped(const FGameplayAttribute& Attribute, float Value) const;
};
