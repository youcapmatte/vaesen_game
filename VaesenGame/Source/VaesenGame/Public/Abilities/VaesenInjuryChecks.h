#pragma once

#include "CoreMinimal.h"
#include "GameplayTagContainer.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenInjuryTypes.h"
#include "VaesenInjuryChecks.generated.h"

class AVaesenBaseCharacter;
class UPhysicalMaterial;
class UVaesenRulesSettings;

/** What came of something that could have hurt a character. */
USTRUCT(BlueprintType)
struct FVaesenInjuryOutcome
{
	GENERATED_BODY()

	/** None: unhurt. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FName InjuryId;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FGameplayTag Location;

	/** The injury's key on the character; 0 if unhurt. */
	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	int32 Key = 0;

	UPROPERTY(BlueprintReadOnly, Category = "Injury")
	FVaesenCheckResult Check;
};

/** The parts of an injury check that are only arithmetic and tables, for tests. */
namespace VaesenInjuryRules
{
	/** The height (cm) a character fell to land at Speed (cm/s) under Gravity (cm/s2, either sign). */
	VAESENGAME_API float FallHeight(float Speed, float Gravity);

	/** How bad an injury a check that failed by Margin (below 0) is. */
	VAESENGAME_API EVaesenInjurySeverity SeverityOf(int32 Margin, const UVaesenRulesSettings& Rules);

	/**
	 * A row of the table for the source at this severity, by weight: at Location if it is set (rows for that place or
	 * for anywhere), else any row. With no row that bad, the next milder ones are tried. Roll is 0 to under 1.
	 */
	VAESENGAME_API const FVaesenInjuryTableRow* PickRow(const UVaesenRulesSettings& Rules, const FGameplayTag& Source, const FGameplayTag& Location,
		EVaesenInjurySeverity Severity, float Roll);
}

/**
 * Whatever can hurt a character comes through here (Docs/Stats-And-Injuries.md): a landing, a blow, a bullet, fire,
 * cold, a vaesen. Each is a check (UVaesenCheckLibrary); how far it fails says how bad the injury is, a table says
 * which, and the character's injury component gets it. Server only.
 *
 *   Landed       Physique + Athletics   against the height fallen and what was landed on
 *   Blade        Physique (+ Endurance) against the damage; the bone hit says where
 *   Blunt        Physique + Endurance   against the damage
 *   Bullet       Physique               against the damage, less what is worn there; a hit always wounds
 *   Fire, cold   Physique + Survival    against how bad it is
 *
 * Exhaustion makes all of them harder. Permanent injuries come only from critical failures, and then seldom.
 */
UCLASS()
class VAESENGAME_API UVaesenInjuryChecks : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/** The character landed at FallSpeed (cm/s, downward) on Surface. Under the safe height nothing happens. */
	static FVaesenInjuryOutcome ResolveLanding(AVaesenBaseCharacter* Character, float FallSpeed, const UPhysicalMaterial* Surface);

	/**
	 * The character was hit: Source is Injury.Source.Melee, .Blunt or .Bullet, Bone the bone the hit landed on (none:
	 * the body). Damage is the weapon's, as dealt.
	 */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Rules")
	static FVaesenInjuryOutcome ResolveHit(AVaesenBaseCharacter* Character, FGameplayTag Source, float Damage, FName Bone, AActor* Attacker);

	/** Fire, cold or what a vaesen does: a check of the named attribute and skill against Difficulty; failing it takes from the source's table. */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Rules")
	static FVaesenInjuryOutcome ResolveHazard(AVaesenBaseCharacter* Character, FGameplayTag Source, FGameplayTag Attribute, FGameplayTag Skill,
		float Difficulty, FGameplayTag Location);

private:
	static FVaesenInjuryOutcome Injure(AVaesenBaseCharacter& Character, const FGameplayTag& Source, const FGameplayTag& Location,
		const FVaesenCheckResult& Check, bool bWoundsAnyway);
};
