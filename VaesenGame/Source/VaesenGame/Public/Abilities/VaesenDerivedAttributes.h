#pragma once

#include "CoreMinimal.h"
#include "GameplayEffect.h"
#include "GameplayModMagnitudeCalculation.h"
#include "VaesenDerivedAttributes.generated.h"

/** Base + PerPoint x one attribute of the character, the two numbers from Project Settings > Vaesen Rules > Pools. */
UCLASS(Abstract)
class VAESENGAME_API UVaesenDerivedCalculation : public UGameplayModMagnitudeCalculation
{
	GENERATED_BODY()

public:
	virtual float CalculateBaseMagnitude_Implementation(const FGameplayEffectSpec& Spec) const override;

protected:
	void Capture(const FGameplayAttribute& Attribute);
	virtual void GetNumbers(float& OutBase, float& OutPerPoint) const PURE_VIRTUAL(UVaesenDerivedCalculation::GetNumbers, );

private:
	FGameplayEffectAttributeCaptureDefinition Source;
};

/** MaxStamina = 50 + Physique x 10. */
UCLASS()
class VAESENGAME_API UVaesenMaxStaminaCalculation : public UVaesenDerivedCalculation
{
	GENERATED_BODY()

public:
	UVaesenMaxStaminaCalculation();

protected:
	virtual void GetNumbers(float& OutBase, float& OutPerPoint) const override;
};

/** MaxComposure = 50 + Resolve x 10. */
UCLASS()
class VAESENGAME_API UVaesenMaxComposureCalculation : public UVaesenDerivedCalculation
{
	GENERATED_BODY()

public:
	UVaesenMaxComposureCalculation();

protected:
	virtual void GetNumbers(float& OutBase, float& OutPerPoint) const override;
};

/** PainTolerance = Resolve x 5. */
UCLASS()
class VAESENGAME_API UVaesenPainToleranceCalculation : public UVaesenDerivedCalculation
{
	GENERATED_BODY()

public:
	UVaesenPainToleranceCalculation();

protected:
	virtual void GetNumbers(float& OutBase, float& OutPerPoint) const override;
};

/**
 * On every character for as long as it lives: MaxStamina, MaxComposure and PainTolerance from Physique and Resolve.
 * They follow the attribute at once when it changes (an injury that lowers Physique lowers MaxStamina). Added on top
 * of a base of 0, so other effects can still add to or take from them.
 */
UCLASS()
class VAESENGAME_API UVaesenDerivedAttributesEffect : public UGameplayEffect
{
	GENERATED_BODY()

public:
	UVaesenDerivedAttributesEffect();
};
