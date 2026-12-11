#pragma once

#include "CoreMinimal.h"
#include "Engine/DeveloperSettings.h"
#include "GameplayTagContainer.h"
#include "Abilities/VaesenInjuryTypes.h"
#include "Chaos/ChaosEngineInterface.h"
#include "VaesenRulesSettings.generated.h"

class UCurveFloat;
class UGameplayAbility;
class UVaesenItem;

/** A skill of the setting (Docs/Stats-And-Injuries.md). Its value, 0 to 100, is each investigator's own. */
USTRUCT(BlueprintType)
struct FVaesenSkillDefinition
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Skill", meta = (Categories = "Skill"))
	FGameplayTag Tag;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Skill")
	FText DisplayName;

	/** The attribute a check of the skill is made with unless the check names another. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Skill", meta = (Categories = "Attribute"))
	FGameplayTag GoverningAttribute;

	/** The setting it belongs to ("vaesen"). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Skill")
	FName Setting = TEXT("vaesen");
};

/**
 * What the game gives a character of a class. Its starting attributes and skills are the API's (it writes them into
 * the record when the character is made: "Characters:Archetypes"); here is what only the game knows.
 */
USTRUCT(BlueprintType)
struct FVaesenArchetype
{
	GENERATED_BODY()

	/** The class as the API names it ("Occultist", "Private Detective"). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Archetype")
	FString Id;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Archetype", meta = (Categories = "Attribute"))
	FGameplayTag KeyAttribute;

	/** What a new character of the class carries. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Archetype")
	TArray<TSoftClassPtr<UVaesenItem>> StartingKit;

	/** Its signature talent. None yet for any of them. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Archetype")
	TSoftClassPtr<UGameplayAbility> SignatureTalent;
};

/** What a consumable's effect does to whoever takes it (Project Settings > Vaesen Rules > Remedies). */
USTRUCT(BlueprintType)
struct FVaesenRemedy
{
	GENERATED_BODY()

	/** The item effect it answers to (Effect.Laudanum). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Remedy", meta = (Categories = "Effect"))
	FGameplayTag Effect;

	/** Each amount is multiplied by the item effect's Magnitude. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Remedy", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> Modifiers;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Remedy", meta = (Categories = "State"))
	FGameplayTagContainer GrantedTags;

	/** How long it lasts where the item effect gives no Duration of its own. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Remedy", meta = (ClampMin = "0", Units = "s"))
	float Seconds = 0.0f;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Remedy")
	bool bStopsBleeding = false;
};

/**
 * The numbers of the rules: checks, pools, thresholds. Edit in Project Settings > Game > Vaesen Rules; saved to
 * Config/DefaultGame.ini. Nothing in the rules' code is a number that is not here.
 */
UCLASS(Config = Game, DefaultConfig, meta = (DisplayName = "Vaesen Rules"))
class VAESENGAME_API UVaesenRulesSettings : public UDeveloperSettings
{
	GENERATED_BODY()

public:
	UVaesenRulesSettings();

	static const UVaesenRulesSettings* Get() { return GetDefault<UVaesenRulesSettings>(); }

	virtual FName GetCategoryName() const override { return TEXT("Game"); }

	// --- Checks: score = attribute x 10 + skill + modifiers, against a difficulty on the same scale.

	/** Chance of success (per cent) when the score equals the difficulty. */
	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "0", ClampMax = "100"))
	float ChanceAtEven = 50.0f;

	/** Per cent gained for each point of score over the difficulty (and lost for each under). */
	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "0"))
	float ChancePerPoint = 0.5f;

	/** Used instead of the two above when set: per cent of success (Y) by score less difficulty (X). */
	UPROPERTY(Config, EditAnywhere, Category = "Checks")
	TSoftObjectPtr<UCurveFloat> ChanceCurve;

	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "0", ClampMax = "100"))
	float MinChance = 5.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "0", ClampMax = "100"))
	float MaxChance = 95.0f;

	/** A success by at least this margin is a critical success. */
	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "1"))
	int32 CriticalSuccessMargin = 40;

	/** A failure by at least this margin is a critical failure. */
	UPROPERTY(Config, EditAnywhere, Category = "Checks", meta = (ClampMin = "1"))
	int32 CriticalFailMargin = 40;

	// --- Pools.

	UPROPERTY(Config, EditAnywhere, Category = "Pools")
	float MaxStaminaBase = 50.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pools")
	float MaxStaminaPerPhysique = 10.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pools")
	float MaxComposureBase = 50.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pools")
	float MaxComposurePerResolve = 10.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pools")
	float PainTolerancePerResolve = 5.0f;

	// --- Stamina: drained by sprinting, striking and bleeding; comes back by itself when left alone.

	/** Speed while sprinting, as a multiple of the walking speed. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "1"))
	float SprintSpeedMultiplier = 1.6f;

	/** The same while winded. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "1"))
	float WindedSprintSpeedMultiplier = 1.35f;

	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0"))
	float SprintStaminaPerSecond = 8.0f;

	/** How much of the drain an Endurance of 100 takes away (0.5: half). */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0", ClampMax = "1"))
	float EnduranceDrainReduction = 0.5f;

	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0"))
	float StaminaRegenPerSecond = 6.0f;

	/** Seconds after the last drain before it starts coming back. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0", Units = "s"))
	float StaminaRegenDelay = 2.0f;

	/** Below this share of MaxStamina: State.Winded. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0", ClampMax = "1"))
	float WindedBelow = 0.4f;

	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> WindedModifiers;

	/** Below this share: State.Exhausted, and no sprinting. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0", ClampMax = "1"))
	float ExhaustedBelow = 0.15f;

	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> ExhaustedModifiers;

	/** At 0: State.Collapsed for this long, unable to move. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0", Units = "s"))
	float CollapseSeconds = 4.0f;

	/** Added to the difficulty of an injury check made while exhausted. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina")
	float ExhaustedInjuryDifficulty = 20.0f;

	/** What one swing of a weapon or a fist costs. */
	UPROPERTY(Config, EditAnywhere, Category = "Stamina", meta = (ClampMin = "0"))
	float MeleeStaminaCost = 8.0f;

	// --- Composure: drained by fear, horror, deep use of the Sight and pain.

	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0"))
	float ComposureRegenPerSecond = 0.5f;

	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0", ClampMax = "1"))
	float UneasyBelow = 0.5f;

	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> UneasyModifiers;

	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0", ClampMax = "1"))
	float TerrifiedBelow = 0.2f;

	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> TerrifiedModifiers;

	/** Taken from the score of a Concentration check made while terrified. */
	UPROPERTY(Config, EditAnywhere, Category = "Composure")
	float TerrifiedConcentrationPenalty = 20.0f;

	/** At 0: State.Broken for this long. The character freezes (it will run instead once the Fear check is merged). */
	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0", Units = "s"))
	float BrokenSeconds = 6.0f;

	/** The share of MaxComposure a character comes back to after breaking. */
	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0", ClampMax = "1"))
	float BrokenRecoverShare = 0.25f;

	/** The difficulty of a fright of Fear 1, 2 and 3 (Resolve + Nerve); what a failure costs in Composure is the next. */
	UPROPERTY(Config, EditAnywhere, Category = "Composure")
	TArray<float> FearDifficulty;

	UPROPERTY(Config, EditAnywhere, Category = "Composure")
	TArray<float> FearComposureLoss;

	/** The share of the loss a character who holds still takes. */
	UPROPERTY(Config, EditAnywhere, Category = "Composure", meta = (ClampMin = "0", ClampMax = "1"))
	float FearHeldShare = 0.25f;

	/** Taken from a fright's difficulty for each companion near (three at most). */
	UPROPERTY(Config, EditAnywhere, Category = "Composure")
	float FearCompanionEase = 5.0f;

	// --- Pain: what is felt is Pain less PainTolerance.

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0"))
	float PainLow = 10.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> PainLowModifiers;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0"))
	float PainMedium = 35.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> PainMediumModifiers;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0"))
	float PainHigh = 70.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> PainHighModifiers;

	/** Composure lost each second in medium pain or worse. */
	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0"))
	float PainComposurePerSecond = 0.5f;

	/** In medium pain or worse the character groans, this often at most and at least (seconds), for others to hear. */
	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "1", Units = "s"))
	float GroanEveryMin = 8.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "1", Units = "s"))
	float GroanEveryMax = 20.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0"))
	float GroanLoudness = 0.6f;

	/** What a delicate task (a lock, surgery, a ritual, the Sight) is checked against in medium pain: Resolve + Concentration. */
	UPROPERTY(Config, EditAnywhere, Category = "Pain")
	float ConcentrationDifficulty = 60.0f;

	/** In high pain, this often (seconds) a Resolve + Nerve check against BlackoutDifficulty; failing it blacks the character out. */
	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "1", Units = "s"))
	float BlackoutCheckEvery = 10.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain")
	float BlackoutDifficulty = 60.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Pain", meta = (ClampMin = "0", Units = "s"))
	float UnconsciousSeconds = 15.0f;

	// --- Fighting. Whether an attack lands is the player's aim; these are what the character adds.

	/** How far the aim of a firearm wanders (degrees to either side) for a character with no Precision or Firearms to speak of. */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0"))
	float SwayDegrees = 1.5f;

	/** The share of it left at Precision 10 and Firearms 100. */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", ClampMax = "1"))
	float SteadiestSwayShare = 0.2f;

	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", Units = "s"))
	float ReloadSeconds = 3.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", Units = "s"))
	float FirearmCooldown = 0.6f;

	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", Units = "s"))
	float MeleeCooldown = 0.8f;

	/** How wide a blow is (cm). */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "1", Units = "cm"))
	float MeleeRadius = 25.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0"))
	float UnarmedDamage = 1.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", Units = "cm"))
	float UnarmedRange = 120.0f;

	/** How loud a shot is, for those who listen (1: ordinary hearing range). */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0"))
	float GunshotLoudness = 3.0f;

	/** How far from the character a player's machine may say its view was when it attacked (cm); farther is refused. */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting", meta = (ClampMin = "0", Units = "cm"))
	float MaxAimOriginDistance = 600.0f;

	/** Lets players' machines ask the server for injuries, frights and the like (the Vaesen.* console commands). Never in a shipping build; in the editor always. */
	UPROPERTY(Config, EditAnywhere, Category = "Fighting")
	bool bAllowRulesDebugCommands = false;

	// --- Treatment and remedies.

	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (ClampMin = "0", Units = "s"))
	float FirstAidSeconds = 6.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (ClampMin = "0", Units = "s"))
	float SurgerySeconds = 20.0f;

	/** How near the patient the treater has to be, and stay (cm). */
	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (ClampMin = "0", Units = "cm"))
	float TreatRange = 250.0f;

	/** The difficulty of treating a Minor, Moderate, Serious, Critical and Permanent injury. Stabilising is as a Serious one. */
	UPROPERTY(Config, EditAnywhere, Category = "Treatment")
	TArray<float> TreatmentDifficulty;

	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (TitleProperty = "Effect"))
	TArray<FVaesenRemedy> Remedies;

	/** With State.Dulled (laudanum), checks of these skills are made at DulledPenalty less. */
	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (Categories = "Skill"))
	FGameplayTagContainer DulledSkills;

	UPROPERTY(Config, EditAnywhere, Category = "Treatment")
	float DulledPenalty = 20.0f;

	/** In-world minutes of healing for each real minute a character spends between mysteries. */
	UPROPERTY(Config, EditAnywhere, Category = "Treatment", meta = (ClampMin = "0"))
	float DowntimeMinutesPerRealMinute = 1.0f;

	const FVaesenRemedy* FindRemedy(const FGameplayTag& Effect) const;

	// --- The Sight and focus.

	/** What holding focus changes, and what it costs in Composure each second. */
	UPROPERTY(Config, EditAnywhere, Category = "Sight And Focus", meta = (TitleProperty = "Stat"))
	TArray<FVaesenStatModifier> FocusModifiers;

	UPROPERTY(Config, EditAnywhere, Category = "Sight And Focus", meta = (ClampMin = "0"))
	float FocusComposurePerSecond = 2.0f;

	/** Composure it costs to look with the Sight on purpose, and what each point of glamour over the character's Sight adds. */
	UPROPERTY(Config, EditAnywhere, Category = "Sight And Focus", meta = (ClampMin = "0"))
	float SightComposureCost = 5.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Sight And Focus", meta = (ClampMin = "0"))
	float SightComposureCostPerGap = 5.0f;

	// --- Injuries.

	/** A fall from under this height (cm) is never checked. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Falls", meta = (ClampMin = "0", Units = "cm"))
	float SafeFallHeight = 300.0f;

	/** A fall from this height or more is a critical injury without a check. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Falls", meta = (ClampMin = "0", Units = "cm"))
	float LethalFallHeight = 1200.0f;

	/** The difficulty at the safe height, and what each metre over it adds. Physique + Athletics. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Falls")
	float FallDifficultyBase = 40.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Falls")
	float FallDifficultyPerMetre = 15.0f;

	/** Added to a fall's difficulty by what was landed on (the physical material's surface type); none: 0. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Falls")
	TMap<TEnumAsByte<EPhysicalSurface>, float> SurfaceFallDifficulty;

	/** The difficulty of a hit of no damage, and what each point of damage adds. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Hits")
	float HitDifficultyBase = 40.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Hits")
	float HitDifficultyPerDamage = 20.0f;

	/** Taken from a hit's damage for each point of protection of what is worn where it lands. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Hits", meta = (ClampMin = "0"))
	float DamagePerArmorPoint = 0.5f;

	/** A bullet that hits always wounds: a passed check is a Minor wound, not none. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Hits")
	bool bBulletsAlwaysWound = true;

	/** A check failed by more than this is Moderate; by more than the next, Serious; by more than the last, Critical. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Severity", meta = (ClampMin = "0"))
	int32 ModerateFromMargin = 15;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Severity", meta = (ClampMin = "0"))
	int32 SeriousFromMargin = 35;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Severity", meta = (ClampMin = "0"))
	int32 CriticalFromMargin = 60;

	/** How often a critical failure that is Serious or worse leaves something permanent, where the table has such a row. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Severity", meta = (ClampMin = "0", ClampMax = "1"))
	float PermanentChance = 0.05f;

	/** A treated injury heals this many times faster. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Healing", meta = (ClampMin = "1"))
	float TreatedHealRate = 2.0f;

	/** In-world minutes a real second where the world has no clock of its own. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Healing", meta = (ClampMin = "0"))
	float MinutesPerSecondWithoutClock = 1.0f;

	/**
	 * In-world minutes a real second where the world's clock keeps real time (the castle, Uppsala): injuries there heal
	 * and worsen as if a day took two hours, not twenty-four.
	 */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Healing", meta = (ClampMin = "0"))
	float MinutesPerSecondInRealTime = 0.2f;

	/** Speed of a downed character, crawling, as a multiple of walking. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Downed", meta = (ClampMin = "0", ClampMax = "1"))
	float DownedSpeedMultiplier = 0.25f;

	/** A downed character nobody stabilises within this long is taken out of the mystery. */
	UPROPERTY(Config, EditAnywhere, Category = "Injuries|Downed", meta = (ClampMin = "0", Units = "s"))
	float DownedSeconds = 180.0f;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries", meta = (TitleProperty = "Id"))
	TArray<FVaesenInjuryDefinition> Injuries;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries", meta = (TitleProperty = "Injury"))
	TArray<FVaesenInjuryTableRow> InjuryTable;

	UPROPERTY(Config, EditAnywhere, Category = "Injuries", meta = (TitleProperty = "BoneNamePart"))
	TArray<FVaesenBoneLocation> BoneLocations;

	const FVaesenInjuryDefinition* FindInjury(FName Id) const;

	/** Where a bone is; the torso for one nothing names. */
	FGameplayTag LocationOfBone(FName Bone) const;

	// --- What the setting has.

	UPROPERTY(Config, EditAnywhere, Category = "Skills", meta = (TitleProperty = "Tag"))
	TArray<FVaesenSkillDefinition> Skills;

	UPROPERTY(Config, EditAnywhere, Category = "Archetypes", meta = (TitleProperty = "Id"))
	TArray<FVaesenArchetype> Archetypes;

	const FVaesenSkillDefinition* FindSkill(const FGameplayTag& Tag) const;
	const FVaesenArchetype* FindArchetype(const FString& Id) const;

private:
	void AddDefaultInjuries();
};
