#pragma once

#include "CoreMinimal.h"
#include "GameplayTagContainer.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenCheck.generated.h"

class UCurveFloat;
class UVaesenRulesSettings;

UENUM(BlueprintType)
enum class EVaesenCheckTier : uint8
{
	CriticalFail,
	Fail,
	Success,
	CriticalSuccess
};

/** How a check went. Never shown to the player as numbers: what follows from it is what they see. */
USTRUCT(BlueprintType)
struct FVaesenCheckResult
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Check")
	bool bSuccess = false;

	/** By how much: the chance (per cent) less the roll. 0 or more for a success, below 0 for a failure. */
	UPROPERTY(BlueprintReadOnly, Category = "Check")
	int32 Margin = 0;

	UPROPERTY(BlueprintReadOnly, Category = "Check")
	EVaesenCheckTier Tier = EVaesenCheckTier::Fail;

	/** Attribute x 10 + skill + modifiers. */
	UPROPERTY(BlueprintReadOnly, Category = "Check")
	float Score = 0.0f;

	/** Per cent, whole. */
	UPROPERTY(BlueprintReadOnly, Category = "Check")
	int32 Chance = 0;

	/** 1 to 100. */
	UPROPERTY(BlueprintReadOnly, Category = "Check")
	int32 Roll = 0;
};

/** The numbers a check is decided by; Project Settings > Vaesen Rules > Checks unless a test says otherwise. */
struct VAESENGAME_API FVaesenCheckRules
{
	float ChanceAtEven = 50.0f;
	float ChancePerPoint = 0.5f;
	float MinChance = 5.0f;
	float MaxChance = 95.0f;
	int32 CriticalSuccessMargin = 40;
	int32 CriticalFailMargin = 40;
	/** Per cent by score less difficulty, instead of the straight line of the first two. */
	const UCurveFloat* ChanceCurve = nullptr;

	static FVaesenCheckRules FromSettings();
};

/** One check as it is logged: for tuning, the guild's figures and, later, learning by doing. Keep the fields stable. */
struct FVaesenCheckLogEntry
{
	FDateTime At;
	FString InvestigatorId;
	/** The account playing the investigator when it was made; empty if unknown. */
	FString PlayerId;
	FString WorldId;
	FGameplayTag CheckType;
	FGameplayTag Attribute;
	FGameplayTag Skill;
	float Difficulty = 0.0f;
	FVaesenCheckResult Result;
};

/** The arithmetic of a check, with nothing of the game in it. */
namespace VaesenCheck
{
	VAESENGAME_API float Score(float Attribute, float Skill, float Modifiers);

	/** Per cent, whole, inside the rules' least and most. */
	VAESENGAME_API int32 Chance(float Score, float Difficulty, const FVaesenCheckRules& Rules);

	/** Roll is 1 to 100: at most the chance succeeds. */
	VAESENGAME_API FVaesenCheckResult Resolve(float Score, float Difficulty, int32 Roll, const FVaesenCheckRules& Rules);
}

DECLARE_MULTICAST_DELEGATE_OneParam(FVaesenCheckLogged, const FVaesenCheckLogEntry&);

/**
 * The one check everything uses: injuries, Sight, nerve, and people later (Docs/Stats-And-Injuries.md).
 *
 *   score  = attribute x 10 + skill (0 to 100) + modifiers        roughly 10 to 200
 *   chance = 50% + 0.5% for each point of score over the difficulty, never under 5% nor over 95%
 *   a roll of 1 to 100 at most the chance succeeds; the margin is the chance less the roll.
 *
 * Server only. The player never sees a roll; every check is logged (LogVaesenRules, and OnCheckLogged).
 */
UCLASS()
class VAESENGAME_API UVaesenCheckLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * Investigator is a character (anything with an ability system component). AttributeTag is Attribute.Physique...;
	 * left unset with a skill, it is the skill's governing attribute. SkillTag may be unset: the attribute alone.
	 * On a machine that is not the server it fails without rolling.
	 */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Rules", meta = (AutoCreateRefTerm = "AttributeTag,SkillTag,CheckType"))
	static FVaesenCheckResult PerformCheck(const AActor* Investigator, const FGameplayTag& AttributeTag, const FGameplayTag& SkillTag,
		float Difficulty, float Modifiers, const FGameplayTag& CheckType);

	/** The score Investigator would make the check with, on any machine that knows its attributes (skills: server and owner). */
	static float ScoreOf(const AActor* Investigator, const FGameplayTag& AttributeTag, const FGameplayTag& SkillTag, float Modifiers);

	/**
	 * A hook, not yet used: what an investigator's approach to an NPC comes to. Today the NPC director decides how
	 * people answer (Docs/NPC-Dialogue.md); when it asks the game, this is what answers. ApproachSkill is
	 * Skill.Persuasion, .Manipulation, .Intimidation, .Inquiry...; its governing attribute is used.
	 */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Rules")
	static FVaesenCheckResult ResolveSocialCheck(const AActor* Investigator, const AActor* Npc, FGameplayTag ApproachSkill, float Difficulty, float Modifiers);

	/** Every check made on this server, as it is made. */
	static FVaesenCheckLogged OnCheckLogged;
};

DECLARE_LOG_CATEGORY_EXTERN(LogVaesenRules, Log, All);
