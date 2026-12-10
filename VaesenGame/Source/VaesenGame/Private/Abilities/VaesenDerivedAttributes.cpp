#include "Abilities/VaesenDerivedAttributes.h"

#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenRulesSettings.h"

void UVaesenDerivedCalculation::Capture(const FGameplayAttribute& Attribute)
{
	// Not a snapshot: the result follows the attribute for as long as the effect is on.
	Source = FGameplayEffectAttributeCaptureDefinition(Attribute, EGameplayEffectAttributeCaptureSource::Target, false);
	RelevantAttributesToCapture.Add(Source);
}

float UVaesenDerivedCalculation::CalculateBaseMagnitude_Implementation(const FGameplayEffectSpec& Spec) const
{
	float Value = 0.0f;
	GetCapturedAttributeMagnitude(Source, Spec, FAggregatorEvaluateParameters(), Value);
	float Base = 0.0f;
	float PerPoint = 0.0f;
	GetNumbers(Base, PerPoint);
	return Base + PerPoint * Value;
}

UVaesenMaxStaminaCalculation::UVaesenMaxStaminaCalculation()
{
	Capture(UVaesenAttributeSet::GetPhysiqueAttribute());
}

void UVaesenMaxStaminaCalculation::GetNumbers(float& OutBase, float& OutPerPoint) const
{
	OutBase = UVaesenRulesSettings::Get()->MaxStaminaBase;
	OutPerPoint = UVaesenRulesSettings::Get()->MaxStaminaPerPhysique;
}

UVaesenMaxComposureCalculation::UVaesenMaxComposureCalculation()
{
	Capture(UVaesenAttributeSet::GetResolveAttribute());
}

void UVaesenMaxComposureCalculation::GetNumbers(float& OutBase, float& OutPerPoint) const
{
	OutBase = UVaesenRulesSettings::Get()->MaxComposureBase;
	OutPerPoint = UVaesenRulesSettings::Get()->MaxComposurePerResolve;
}

UVaesenPainToleranceCalculation::UVaesenPainToleranceCalculation()
{
	Capture(UVaesenAttributeSet::GetResolveAttribute());
}

void UVaesenPainToleranceCalculation::GetNumbers(float& OutBase, float& OutPerPoint) const
{
	OutBase = 0.0f;
	OutPerPoint = UVaesenRulesSettings::Get()->PainTolerancePerResolve;
}

UVaesenDerivedAttributesEffect::UVaesenDerivedAttributesEffect()
{
	DurationPolicy = EGameplayEffectDurationType::Infinite;

	const auto Add = [this](const FGameplayAttribute& Attribute, TSubclassOf<UGameplayModMagnitudeCalculation> Calculation)
	{
		FCustomCalculationBasedFloat Magnitude;
		Magnitude.CalculationClassMagnitude = Calculation;
		FGameplayModifierInfo& Modifier = Modifiers.AddDefaulted_GetRef();
		Modifier.Attribute = Attribute;
		Modifier.ModifierOp = EGameplayModOp::Additive;
		Modifier.ModifierMagnitude = FGameplayEffectModifierMagnitude(Magnitude);
	};
	Add(UVaesenAttributeSet::GetMaxStaminaAttribute(), UVaesenMaxStaminaCalculation::StaticClass());
	Add(UVaesenAttributeSet::GetMaxComposureAttribute(), UVaesenMaxComposureCalculation::StaticClass());
	Add(UVaesenAttributeSet::GetPainToleranceAttribute(), UVaesenPainToleranceCalculation::StaticClass());
}
