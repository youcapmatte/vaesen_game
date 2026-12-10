#pragma once

#include "CoreMinimal.h"
#include "GameplayTagContainer.h"
#include "Abilities/VaesenConditions.h"
#include "VaesenInjuryTypes.generated.h"

class UGameplayEffect;

UENUM(BlueprintType)
enum class EVaesenInjurySeverity : uint8
{
	Minor,
	Moderate,
	Serious,
	Critical,
	/** Never heals. Rare by rule: only from the worst failures, and then seldom. */
	Permanent
};

UENUM(BlueprintType)
enum class EVaesenTreatment : uint8
{
	None,
	FirstAid,
	Surgery
};

/**
 * A kind of injury (Docs/Stats-And-Injuries.md): a sprained leg, a deep cut in an arm. A row in Project Settings >
 * Vaesen Rules > Injuries. A character who has it carries one condition effect with its modifiers, its pain and its
 * tags (type, location, severity, and what it blocks), and a bleeding effect beside it if it bleeds.
 */
USTRUCT(BlueprintType)
struct FVaesenInjuryDefinition
{
	GENERATED_BODY()

	/** What the record and the tables call it ("SprainLeg"). Never changed once characters can have it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FName Id;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FText DisplayName;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Type"))
	FGameplayTag Type;

	/** Where it can be. Injury.Location.Leg stands for both legs. Empty: anywhere. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Location"))
	FGameplayTagContainer AllowedLocations;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	EVaesenInjurySeverity Severity = EVaesenInjurySeverity::Minor;

	/** Added to Pain for as long as it lasts. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (ClampMin = "0"))
	float Pain = 0.0f;

	/** Stamina lost each second until the bleeding is stopped; 0 for a wound that does not bleed. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (ClampMin = "0"))
	float BleedPerSecond = 0.0f;

	/** In-world minutes until it is gone; 0 for one that never heals. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (ClampMin = "0"))
	float HealMinutes = 0.0f;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	EVaesenTreatment RequiredTreatment = EVaesenTreatment::None;

	/** What it becomes if nobody treats it within WorsensAfterMinutes; none for one that only heals. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FName WorsensInto;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (ClampMin = "0"))
	float WorsensAfterMinutes = 0.0f;

	/** What its treatment turns it into; none for one that stays what it is, treated. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FName DowngradeOnTreatment;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> Modifiers;

	/** Injury.Block.Sprint and the like. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Block,State"))
	FGameplayTagContainer GrantedTags;

	/** Played while it lasts (a limp, a clutched arm). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "GameplayCue"))
	FGameplayTagContainer Cues;

	/** Only for an injury that needs more than the common effect can say; empty otherwise. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	TSoftClassPtr<UGameplayEffect> EffectClass;

	bool AllowsLocation(const FGameplayTag& Location) const { return AllowedLocations.IsEmpty() || Location.MatchesAny(AllowedLocations); }
};

/** One line of the injury tables: from this source, there, this bad, it may be that injury. */
USTRUCT(BlueprintType)
struct FVaesenInjuryTableRow
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Source"))
	FGameplayTag Source;

	/** Unset: anywhere the injury can be. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Location"))
	FGameplayTag Location;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	EVaesenInjurySeverity Severity = EVaesenInjurySeverity::Minor;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FName Injury;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (ClampMin = "0"))
	float Weight = 1.0f;
};

/** Which part of the body a bone belongs to: a bone whose name contains BoneNamePart (any case) is there. First match wins. */
USTRUCT(BlueprintType)
struct FVaesenBoneLocation
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury")
	FString BoneNamePart;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Injury", meta = (Categories = "Injury.Location"))
	FGameplayTag Location;
};

/** An injury a character has. */
USTRUCT(BlueprintType)
struct FVaesenActiveInjury
{
	GENERATED_BODY()

	/** Its own number on this character, for as long as it lasts. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	int32 Key = 0;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FName InjuryId;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FGameplayTag Location;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	EVaesenInjurySeverity Severity = EVaesenInjurySeverity::Minor;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	bool bTreated = false;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	bool bBleeding = false;

	/** In-world minutes left; not counted for a permanent one. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	float RemainingHealMinutes = 0.0f;

	/** In-world minutes until it worsens, untreated; 0 for one that does not. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	float WorsensInMinutes = 0.0f;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	bool bPermanent = false;

	/** The mystery (world) it was got in. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FString AppliedAtMysteryId;

	// Server only.
	FActiveGameplayEffectHandle Effect;
	FActiveGameplayEffectHandle Bleeding;
};
