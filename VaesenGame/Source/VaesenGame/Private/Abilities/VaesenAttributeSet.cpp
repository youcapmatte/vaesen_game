#include "Abilities/VaesenAttributeSet.h"

#include "Abilities/VaesenGameplayTags.h"
#include "GameplayEffectExtension.h"
#include "Net/UnrealNetwork.h"

UVaesenAttributeSet::UVaesenAttributeSet()
{
	// An ordinary person, until the record says who this is.
	InitPhysique(4.0f);
	InitPrecision(4.0f);
	InitLogic(4.0f);
	InitEmpathy(4.0f);
	InitResolve(4.0f);
	InitSight(1.0f);
}

void UVaesenAttributeSet::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);

#define VAESEN_REPLICATE(Name) DOREPLIFETIME_CONDITION_NOTIFY(UVaesenAttributeSet, Name, COND_None, REPNOTIFY_Always)
	VAESEN_REPLICATE(Physique);
	VAESEN_REPLICATE(Precision);
	VAESEN_REPLICATE(Logic);
	VAESEN_REPLICATE(Empathy);
	VAESEN_REPLICATE(Resolve);
	VAESEN_REPLICATE(Sight);
	VAESEN_REPLICATE(Stamina);
	VAESEN_REPLICATE(MaxStamina);
	VAESEN_REPLICATE(Composure);
	VAESEN_REPLICATE(MaxComposure);
	VAESEN_REPLICATE(Pain);
	VAESEN_REPLICATE(PainTolerance);
#undef VAESEN_REPLICATE
}

#define VAESEN_ON_REP(Name) \
	void UVaesenAttributeSet::OnRep_##Name(const FGameplayAttributeData& Old) { GAMEPLAYATTRIBUTE_REPNOTIFY(UVaesenAttributeSet, Name, Old); }
VAESEN_ON_REP(Physique)
VAESEN_ON_REP(Precision)
VAESEN_ON_REP(Logic)
VAESEN_ON_REP(Empathy)
VAESEN_ON_REP(Resolve)
VAESEN_ON_REP(Sight)
VAESEN_ON_REP(Stamina)
VAESEN_ON_REP(MaxStamina)
VAESEN_ON_REP(Composure)
VAESEN_ON_REP(MaxComposure)
VAESEN_ON_REP(Pain)
VAESEN_ON_REP(PainTolerance)
#undef VAESEN_ON_REP

const TArray<TPair<FGameplayTag, FGameplayAttribute>>& UVaesenAttributeSet::CoreAttributes()
{
	static const TArray<TPair<FGameplayTag, FGameplayAttribute>> Attributes = {
		{ VaesenTags::Attribute_Physique, GetPhysiqueAttribute() },
		{ VaesenTags::Attribute_Precision, GetPrecisionAttribute() },
		{ VaesenTags::Attribute_Logic, GetLogicAttribute() },
		{ VaesenTags::Attribute_Empathy, GetEmpathyAttribute() },
		{ VaesenTags::Attribute_Resolve, GetResolveAttribute() },
		{ VaesenTags::Attribute_Sight, GetSightAttribute() },
	};
	return Attributes;
}

FGameplayAttribute UVaesenAttributeSet::AttributeOf(const FGameplayTag& AttributeTag)
{
	for (const TPair<FGameplayTag, FGameplayAttribute>& One : CoreAttributes())
	{
		if (One.Key == AttributeTag)
		{
			return One.Value;
		}
	}
	return FGameplayAttribute();
}

float UVaesenAttributeSet::Clamped(const FGameplayAttribute& Attribute, float Value) const
{
	if (Attribute == GetStaminaAttribute())
	{
		return FMath::Clamp(Value, 0.0f, FMath::Max(GetMaxStamina(), 0.0f));
	}
	if (Attribute == GetComposureAttribute())
	{
		return FMath::Clamp(Value, 0.0f, FMath::Max(GetMaxComposure(), 0.0f));
	}
	if (Attribute == GetPainAttribute())
	{
		return FMath::Clamp(Value, 0.0f, MaxPain);
	}
	if (Attribute == GetMaxStaminaAttribute() || Attribute == GetMaxComposureAttribute() || Attribute == GetPainToleranceAttribute())
	{
		return FMath::Max(Value, 0.0f);
	}
	// The six attributes. An injury can lower one, but never below the bottom of the scale.
	return FMath::Clamp(Value, MinAttribute, MaxAttribute);
}

void UVaesenAttributeSet::PreAttributeChange(const FGameplayAttribute& Attribute, float& NewValue)
{
	Super::PreAttributeChange(Attribute, NewValue);
	NewValue = Clamped(Attribute, NewValue);
}

void UVaesenAttributeSet::PreAttributeBaseChange(const FGameplayAttribute& Attribute, float& NewValue) const
{
	Super::PreAttributeBaseChange(Attribute, NewValue);
	// Pain and the derived three are sums of modifiers on a base of 0; the base itself is never anything else.
	if (Attribute != GetPainAttribute())
	{
		NewValue = Clamped(Attribute, NewValue);
	}
}

void UVaesenAttributeSet::PostAttributeChange(const FGameplayAttribute& Attribute, float OldValue, float NewValue)
{
	Super::PostAttributeChange(Attribute, OldValue, NewValue);

	// A pool never holds more than it can: a lower Physique or Resolve takes the top off.
	UAbilitySystemComponent* const AbilitySystem = GetOwningAbilitySystemComponent();
	if (!AbilitySystem || !AbilitySystem->IsOwnerActorAuthoritative())
	{
		return;
	}
	if (Attribute == GetMaxStaminaAttribute() && GetStamina() > NewValue)
	{
		AbilitySystem->SetNumericAttributeBase(GetStaminaAttribute(), NewValue);
	}
	else if (Attribute == GetMaxComposureAttribute() && GetComposure() > NewValue)
	{
		AbilitySystem->SetNumericAttributeBase(GetComposureAttribute(), NewValue);
	}
}

void UVaesenAttributeSet::PostGameplayEffectExecute(const FGameplayEffectModCallbackData& Data)
{
	Super::PostGameplayEffectExecute(Data);

	// What an instant or periodic effect did to a pool's base value (bleeding, a fright, a rest).
	const FGameplayAttribute& Attribute = Data.EvaluatedData.Attribute;
	if (Attribute == GetStaminaAttribute())
	{
		SetStamina(Clamped(Attribute, GetStamina()));
	}
	else if (Attribute == GetComposureAttribute())
	{
		SetComposure(Clamped(Attribute, GetComposure()));
	}
}
