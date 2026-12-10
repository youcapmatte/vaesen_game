#include "Abilities/VaesenSkillComponent.h"

#include "Net/UnrealNetwork.h"

UVaesenSkillComponent::UVaesenSkillComponent()
{
	PrimaryComponentTick.bCanEverTick = false;
	SetIsReplicatedByDefault(true);
}

void UVaesenSkillComponent::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME_CONDITION(UVaesenSkillComponent, Skills, COND_OwnerOnly);
}

int32 UVaesenSkillComponent::GetSkill(FGameplayTag Skill) const
{
	const FVaesenSkillValue* const Found = Skills.FindByPredicate([&Skill](const FVaesenSkillValue& One) { return One.Skill == Skill; });
	return Found ? Found->Value : 0;
}

void UVaesenSkillComponent::SetSkill(FGameplayTag Skill, int32 Value)
{
	if (!Skill.IsValid() || !GetOwner() || !GetOwner()->HasAuthority())
	{
		return;
	}
	FVaesenSkillValue* Found = Skills.FindByPredicate([&Skill](const FVaesenSkillValue& One) { return One.Skill == Skill; });
	if (!Found)
	{
		Found = &Skills.AddDefaulted_GetRef();
		Found->Skill = Skill;
	}
	Found->Value = FMath::Clamp(Value, 0, 100);
}

void UVaesenSkillComponent::SetSkills(const TMap<FGameplayTag, int32>& InSkills)
{
	Skills.Reset();
	for (const TPair<FGameplayTag, int32>& One : InSkills)
	{
		SetSkill(One.Key, One.Value);
	}
}
