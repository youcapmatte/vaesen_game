#include "Abilities/VaesenConditions.h"

#include "Abilities/VaesenGameplayTags.h"
#include "Net/UnrealNetwork.h"

UVaesenConditionSet::UVaesenConditionSet()
{
	InitMoveSpeedMultiplier(1.0f);
	InitSwayMultiplier(1.0f);
	InitReloadSpeedMultiplier(1.0f);
	InitInteractionSpeedMultiplier(1.0f);
	InitMeleeDamageMultiplier(1.0f);
	InitStaminaDrainMultiplier(1.0f);
	InitNoiseMultiplier(1.0f);
	InitFieldOfViewMultiplier(1.0f);
}

#define VAESEN_CONDITIONS(X) X(MoveSpeedMultiplier) X(SwayMultiplier) X(ReloadSpeedMultiplier) X(InteractionSpeedMultiplier) \
	X(MeleeDamageMultiplier) X(StaminaDrainMultiplier) X(NoiseMultiplier) X(FieldOfViewMultiplier)

void UVaesenConditionSet::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
#define VAESEN_REPLICATE(Name) DOREPLIFETIME_CONDITION_NOTIFY(UVaesenConditionSet, Name, COND_None, REPNOTIFY_Always);
	VAESEN_CONDITIONS(VAESEN_REPLICATE)
#undef VAESEN_REPLICATE
}

#define VAESEN_ON_REP(Name) \
	void UVaesenConditionSet::OnRep_##Name(const FGameplayAttributeData& Old) { GAMEPLAYATTRIBUTE_REPNOTIFY(UVaesenConditionSet, Name, Old); }
VAESEN_CONDITIONS(VAESEN_ON_REP)
#undef VAESEN_ON_REP
#undef VAESEN_CONDITIONS

void UVaesenConditionSet::PreAttributeChange(const FGameplayAttribute& Attribute, float& NewValue)
{
	Super::PreAttributeChange(Attribute, NewValue);
	// However many conditions pile up, nothing turns backwards or stops outright by multiplier alone.
	NewValue = FMath::Clamp(NewValue, 0.05f, 10.0f);
}

namespace VaesenConditions
{
	struct FStat
	{
		FGameplayTag Tag;
		FGameplayAttribute Attribute;
	};

	static const TArray<FStat>& Stats()
	{
#define VAESEN_LIST_STAT(Name, Tag, Set, Field) { VaesenTags::Stat_##Name, Set::Get##Field##Attribute() },
		static const TArray<FStat> All = { VAESEN_STATS(VAESEN_LIST_STAT) };
#undef VAESEN_LIST_STAT
		return All;
	}

	static FGameplayEffectModifierMagnitude CarriedBy(const FGameplayTag& DataTag)
	{
		FSetByCallerFloat Carried;
		Carried.DataTag = DataTag;
		return FGameplayEffectModifierMagnitude(Carried);
	}
}

FGameplayAttribute VaesenConditions::AttributeOf(const FGameplayTag& Stat)
{
	const FStat* const Found = Stats().FindByPredicate([&Stat](const FStat& One) { return One.Tag == Stat; });
	return Found ? Found->Attribute : FGameplayAttribute();
}

UVaesenConditionEffect::UVaesenConditionEffect()
{
	DurationPolicy = EGameplayEffectDurationType::Infinite;
	for (const VaesenConditions::FStat& Stat : VaesenConditions::Stats())
	{
		FGameplayModifierInfo& Modifier = Modifiers.AddDefaulted_GetRef();
		Modifier.Attribute = Stat.Attribute;
		Modifier.ModifierOp = EGameplayModOp::Additive;
		Modifier.ModifierMagnitude = VaesenConditions::CarriedBy(Stat.Tag);
	}
}

UVaesenTimedConditionEffect::UVaesenTimedConditionEffect()
{
	DurationPolicy = EGameplayEffectDurationType::HasDuration;
	DurationMagnitude = VaesenConditions::CarriedBy(VaesenTags::Data_Duration);
}

UVaesenBleedingEffect::UVaesenBleedingEffect()
{
	DurationPolicy = EGameplayEffectDurationType::Infinite;
	Period = FScalableFloat(1.0f);
	bExecutePeriodicEffectOnApplication = false;

	FGameplayModifierInfo& Modifier = Modifiers.AddDefaulted_GetRef();
	Modifier.Attribute = UVaesenAttributeSet::GetStaminaAttribute();
	Modifier.ModifierOp = EGameplayModOp::Additive;
	Modifier.ModifierMagnitude = VaesenConditions::CarriedBy(VaesenTags::Data_Bleed);
}

FActiveGameplayEffectHandle VaesenConditions::Apply(UAbilitySystemComponent& AbilitySystem, TConstArrayView<FVaesenStatModifier> Modifiers,
	const FGameplayTagContainer& GrantedTags, float Seconds, TSubclassOf<UGameplayEffect> EffectClass)
{
	if (!AbilitySystem.IsOwnerActorAuthoritative())
	{
		return FActiveGameplayEffectHandle();
	}
	if (!EffectClass)
	{
		EffectClass = Seconds > 0.0f ? UVaesenTimedConditionEffect::StaticClass() : UVaesenConditionEffect::StaticClass();
	}

	const FGameplayEffectSpecHandle Spec = AbilitySystem.MakeOutgoingSpec(EffectClass, 1.0f, AbilitySystem.MakeEffectContext());
	if (!Spec.IsValid())
	{
		return FActiveGameplayEffectHandle();
	}
	for (const FStat& Stat : Stats())
	{
		float Amount = 0.0f;
		for (const FVaesenStatModifier& Modifier : Modifiers)
		{
			Amount += Modifier.Stat == Stat.Tag ? Modifier.Amount : 0.0f;
		}
		Spec.Data->SetSetByCallerMagnitude(Stat.Tag, Amount);
	}
	Spec.Data->SetSetByCallerMagnitude(VaesenTags::Data_Duration, FMath::Max(Seconds, 0.0f));
	Spec.Data->DynamicGrantedTags.AppendTags(GrantedTags);
	return AbilitySystem.ApplyGameplayEffectSpecToSelf(*Spec.Data);
}

FActiveGameplayEffectHandle VaesenConditions::ApplyBleeding(UAbilitySystemComponent& AbilitySystem, float StaminaPerSecond)
{
	if (!AbilitySystem.IsOwnerActorAuthoritative() || StaminaPerSecond <= 0.0f)
	{
		return FActiveGameplayEffectHandle();
	}
	const FGameplayEffectSpecHandle Spec = AbilitySystem.MakeOutgoingSpec(UVaesenBleedingEffect::StaticClass(), 1.0f, AbilitySystem.MakeEffectContext());
	if (!Spec.IsValid())
	{
		return FActiveGameplayEffectHandle();
	}
	Spec.Data->SetSetByCallerMagnitude(VaesenTags::Data_Bleed, -StaminaPerSecond);
	Spec.Data->DynamicGrantedTags.AddTag(VaesenTags::State_Bleeding);
	return AbilitySystem.ApplyGameplayEffectSpecToSelf(*Spec.Data);
}

void VaesenConditions::Remove(UAbilitySystemComponent& AbilitySystem, FActiveGameplayEffectHandle& Handle)
{
	if (Handle.IsValid())
	{
		AbilitySystem.RemoveActiveGameplayEffect(Handle);
		Handle.Invalidate();
	}
}
