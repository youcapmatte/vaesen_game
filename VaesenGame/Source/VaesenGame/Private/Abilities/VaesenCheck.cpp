#include "Abilities/VaesenCheck.h"

#include "Abilities/VaesenGameplayTags.h"
#include "AbilitySystemComponent.h"
#include "AbilitySystemGlobals.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenSkillComponent.h"
#include "Curves/CurveFloat.h"
#include "GameFramework/Pawn.h"
#include "GameFramework/PlayerState.h"
#include "Player/VaesenPlayerState.h"

DEFINE_LOG_CATEGORY(LogVaesenRules);

FVaesenCheckLogged UVaesenCheckLibrary::OnCheckLogged;

FVaesenCheckRules FVaesenCheckRules::FromSettings()
{
	const UVaesenRulesSettings* const Settings = UVaesenRulesSettings::Get();
	FVaesenCheckRules Rules;
	Rules.ChanceAtEven = Settings->ChanceAtEven;
	Rules.ChancePerPoint = Settings->ChancePerPoint;
	Rules.MinChance = Settings->MinChance;
	Rules.MaxChance = Settings->MaxChance;
	Rules.CriticalSuccessMargin = Settings->CriticalSuccessMargin;
	Rules.CriticalFailMargin = Settings->CriticalFailMargin;
	Rules.ChanceCurve = Settings->ChanceCurve.LoadSynchronous();
	return Rules;
}

float VaesenCheck::Score(float Attribute, float Skill, float Modifiers)
{
	return Attribute * 10.0f + FMath::Clamp(Skill, 0.0f, 100.0f) + Modifiers;
}

int32 VaesenCheck::Chance(float Score, float Difficulty, const FVaesenCheckRules& Rules)
{
	const float Over = Score - Difficulty;
	const float PerCent = Rules.ChanceCurve ? Rules.ChanceCurve->GetFloatValue(Over) : Rules.ChanceAtEven + Rules.ChancePerPoint * Over;
	return FMath::RoundToInt(FMath::Clamp(PerCent, Rules.MinChance, FMath::Max(Rules.MinChance, Rules.MaxChance)));
}

FVaesenCheckResult VaesenCheck::Resolve(float Score, float Difficulty, int32 Roll, const FVaesenCheckRules& Rules)
{
	FVaesenCheckResult Result;
	Result.Score = Score;
	Result.Chance = Chance(Score, Difficulty, Rules);
	Result.Roll = FMath::Clamp(Roll, 1, 100);
	Result.Margin = Result.Chance - Result.Roll;
	Result.bSuccess = Result.Margin >= 0;
	Result.Tier = Result.bSuccess
		? (Result.Margin >= Rules.CriticalSuccessMargin ? EVaesenCheckTier::CriticalSuccess : EVaesenCheckTier::Success)
		: (-Result.Margin >= Rules.CriticalFailMargin ? EVaesenCheckTier::CriticalFail : EVaesenCheckTier::Fail);
	return Result;
}

float UVaesenCheckLibrary::ScoreOf(const AActor* Investigator, const FGameplayTag& AttributeTag, const FGameplayTag& SkillTag, float Modifiers)
{
	FGameplayTag Attribute = AttributeTag;
	if (!Attribute.IsValid() && SkillTag.IsValid())
	{
		if (const FVaesenSkillDefinition* const Skill = UVaesenRulesSettings::Get()->FindSkill(SkillTag))
		{
			Attribute = Skill->GoverningAttribute;
		}
	}

	float AttributeValue = 0.0f;
	const UAbilitySystemComponent* const AbilitySystem = UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(Investigator);
	const FGameplayAttribute Which = UVaesenAttributeSet::AttributeOf(Attribute);
	if (AbilitySystem && Which.IsValid())
	{
		AttributeValue = AbilitySystem->GetNumericAttribute(Which);
	}

	const UVaesenSkillComponent* const Skills = Investigator ? Investigator->FindComponentByClass<UVaesenSkillComponent>() : nullptr;
	const float SkillValue = Skills && SkillTag.IsValid() ? (float)Skills->GetSkill(SkillTag) : 0.0f;
	return VaesenCheck::Score(AttributeValue, SkillValue, Modifiers);
}

FVaesenCheckResult UVaesenCheckLibrary::PerformCheck(const AActor* Investigator, const FGameplayTag& AttributeTag, const FGameplayTag& SkillTag,
	float Difficulty, float Modifiers, const FGameplayTag& CheckType)
{
	if (!Investigator || !Investigator->HasAuthority())
	{
		return FVaesenCheckResult();
	}

	// Dulled senses (laudanum) for the skills that need them sharp.
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UAbilitySystemComponent* const AbilitySystem = UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(Investigator);
	if (AbilitySystem && SkillTag.IsValid() && Rules->DulledSkills.HasTagExact(SkillTag) && AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Dulled))
	{
		Modifiers -= Rules->DulledPenalty;
	}

	const float Score = ScoreOf(Investigator, AttributeTag, SkillTag, Modifiers);
	const FVaesenCheckResult Result = VaesenCheck::Resolve(Score, Difficulty, FMath::RandRange(1, 100), FVaesenCheckRules::FromSettings());

	FVaesenCheckLogEntry Entry;
	Entry.At = FDateTime::UtcNow();
	Entry.CheckType = CheckType;
	Entry.Attribute = AttributeTag;
	Entry.Skill = SkillTag;
	Entry.Difficulty = Difficulty;
	Entry.Result = Result;
	Entry.WorldId = Investigator->GetWorld() ? Investigator->GetWorld()->GetMapName() : FString();
	const APawn* const Pawn = Cast<APawn>(Investigator);
	if (const AVaesenPlayerState* const State = Pawn ? Pawn->GetPlayerState<AVaesenPlayerState>() : nullptr)
	{
		Entry.InvestigatorId = State->GetCharacterId();
		Entry.PlayerId = State->GetPlayerSessionId();
	}
	if (Entry.InvestigatorId.IsEmpty())
	{
		Entry.InvestigatorId = Investigator->GetName();
	}

	UE_LOG(LogVaesenRules, Log, TEXT("Check %s by %s: %s %s score %.0f against %.0f, chance %d, rolled %d, margin %d (%s)"),
		*CheckType.ToString(), *Entry.InvestigatorId, *AttributeTag.ToString(), *SkillTag.ToString(), Score, Difficulty,
		Result.Chance, Result.Roll, Result.Margin, *UEnum::GetValueAsString(Result.Tier));
	OnCheckLogged.Broadcast(Entry);
	return Result;
}

FVaesenCheckResult UVaesenCheckLibrary::ResolveSocialCheck(const AActor* Investigator, const AActor* Npc, FGameplayTag ApproachSkill, float Difficulty, float Modifiers)
{
	return PerformCheck(Investigator, FGameplayTag(), ApproachSkill, Difficulty, Modifiers, VaesenTags::Check_Social);
}
