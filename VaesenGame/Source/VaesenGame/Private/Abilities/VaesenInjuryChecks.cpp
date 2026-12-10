#include "Abilities/VaesenInjuryChecks.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Characters/VaesenBaseCharacter.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Items/VaesenArmorItem.h"
#include "PhysicalMaterials/PhysicalMaterial.h"

float VaesenInjuryRules::FallHeight(float Speed, float Gravity)
{
	// v2 = 2 g h
	const float G = FMath::Abs(Gravity);
	return G > 0.0f ? Speed * Speed / (2.0f * G) : 0.0f;
}

EVaesenInjurySeverity VaesenInjuryRules::SeverityOf(int32 Margin, const UVaesenRulesSettings& Rules)
{
	const int32 By = -Margin;
	return By > Rules.CriticalFromMargin ? EVaesenInjurySeverity::Critical
		: By > Rules.SeriousFromMargin ? EVaesenInjurySeverity::Serious
		: By > Rules.ModerateFromMargin ? EVaesenInjurySeverity::Moderate
		: EVaesenInjurySeverity::Minor;
}

const FVaesenInjuryTableRow* VaesenInjuryRules::PickRow(const UVaesenRulesSettings& Rules, const FGameplayTag& Source, const FGameplayTag& Location,
	EVaesenInjurySeverity Severity, float Roll)
{
	// A permanent injury is never the fallback of anything, nor falls back to anything: only its own rows.
	const int32 Mildest = Severity == EVaesenInjurySeverity::Permanent ? (int32)Severity : 0;
	for (int32 Level = (int32)Severity; Level >= Mildest; --Level)
	{
		TArray<const FVaesenInjuryTableRow*> Rows;
		float Total = 0.0f;
		for (const FVaesenInjuryTableRow& Row : Rules.InjuryTable)
		{
			const FVaesenInjuryDefinition* const Injury = Rules.FindInjury(Row.Injury);
			const bool bThere = !Location.IsValid() || (Row.Location.IsValid() ? Location.MatchesTag(Row.Location) : (Injury && Injury->AllowsLocation(Location)));
			if (Row.Source == Source && (int32)Row.Severity == Level && Row.Weight > 0.0f && Injury && bThere)
			{
				Rows.Add(&Row);
				Total += Row.Weight;
			}
		}
		float At = FMath::Clamp(Roll, 0.0f, 0.9999f) * Total;
		for (const FVaesenInjuryTableRow* Row : Rows)
		{
			At -= Row->Weight;
			if (At < 0.0f)
			{
				return Row;
			}
		}
	}
	return nullptr;
}

FVaesenInjuryOutcome UVaesenInjuryChecks::Injure(AVaesenBaseCharacter& Character, const FGameplayTag& Source, const FGameplayTag& Location,
	const FVaesenCheckResult& Check, bool bWoundsAnyway)
{
	FVaesenInjuryOutcome Outcome;
	Outcome.Check = Check;
	UVaesenInjuryComponent* const Injuries = Character.FindComponentByClass<UVaesenInjuryComponent>();
	if (!Injuries || (Check.bSuccess && !bWoundsAnyway))
	{
		return Outcome;
	}

	const UVaesenRulesSettings& Rules = *UVaesenRulesSettings::Get();
	const EVaesenInjurySeverity Severity = Check.bSuccess ? EVaesenInjurySeverity::Minor : VaesenInjuryRules::SeverityOf(Check.Margin, Rules);

	// Seldom, and only out of the worst: something that never heals.
	const FVaesenInjuryTableRow* Row = nullptr;
	if (Check.Tier == EVaesenCheckTier::CriticalFail && Severity >= EVaesenInjurySeverity::Serious && FMath::FRand() < Rules.PermanentChance)
	{
		Row = VaesenInjuryRules::PickRow(Rules, Source, Location, EVaesenInjurySeverity::Permanent, FMath::FRand());
	}
	if (!Row)
	{
		Row = VaesenInjuryRules::PickRow(Rules, Source, Location, Severity, FMath::FRand());
	}
	if (!Row)
	{
		return Outcome;
	}

	Outcome.InjuryId = Row->Injury;
	Outcome.Key = Injuries->AddInjury(Row->Injury, Location.IsValid() ? Location : Row->Location);
	if (const FVaesenActiveInjury* const Injury = Injuries->FindInjury(Outcome.Key))
	{
		Outcome.Location = Injury->Location;
	}
	return Outcome;
}

FVaesenInjuryOutcome UVaesenInjuryChecks::ResolveLanding(AVaesenBaseCharacter* Character, float FallSpeed, const UPhysicalMaterial* Surface)
{
	if (!Character || !Character->HasAuthority())
	{
		return FVaesenInjuryOutcome();
	}
	const UVaesenRulesSettings& Rules = *UVaesenRulesSettings::Get();
	const float Height = VaesenInjuryRules::FallHeight(FallSpeed, Character->GetWorld()->GetGravityZ() * Character->GetCharacterMovement()->GravityScale);
	if (Height < Rules.SafeFallHeight)
	{
		return FVaesenInjuryOutcome();
	}

	if (Height >= Rules.LethalFallHeight)
	{
		// No check: as bad as a fall gets. (Not death: down, to be stabilised.)
		FVaesenCheckResult Lost;
		Lost.Margin = -100;
		Lost.Tier = EVaesenCheckTier::CriticalFail;
		return Injure(*Character, VaesenTags::Injury_Source_Fall, FGameplayTag(), Lost, false);
	}

	float Difficulty = Rules.FallDifficultyBase + Rules.FallDifficultyPerMetre * (Height - Rules.SafeFallHeight) / 100.0f;
	if (const float* const BySurface = Surface ? Rules.SurfaceFallDifficulty.Find(Surface->SurfaceType) : nullptr)
	{
		Difficulty += *BySurface;
	}
	if (Character->GetAbilitySystemComponent()->HasMatchingGameplayTag(VaesenTags::State_Exhausted))
	{
		Difficulty += Rules.ExhaustedInjuryDifficulty;
	}
	const FVaesenCheckResult Check = UVaesenCheckLibrary::PerformCheck(Character, VaesenTags::Attribute_Physique, VaesenTags::Skill_Athletics, Difficulty, 0.0f, VaesenTags::Check_Injury);
	return Injure(*Character, VaesenTags::Injury_Source_Fall, FGameplayTag(), Check, false);
}

FVaesenInjuryOutcome UVaesenInjuryChecks::ResolveHit(AVaesenBaseCharacter* Character, FGameplayTag Source, float Damage, FName Bone, AActor* Attacker)
{
	if (!Character || !Character->HasAuthority())
	{
		return FVaesenInjuryOutcome();
	}
	const UVaesenRulesSettings& Rules = *UVaesenRulesSettings::Get();
	const FGameplayTag Location = Rules.LocationOfBone(Bone);

	// What is worn where it lands takes some of it.
	static const TPair<FGameplayTag, EVaesenEquipmentSlot> Covers[] = {
		{ VaesenTags::Injury_Location_Head, EVaesenEquipmentSlot::Head }, { VaesenTags::Injury_Location_Torso, EVaesenEquipmentSlot::Chest },
		{ VaesenTags::Injury_Location_Arm, EVaesenEquipmentSlot::Chest }, { VaesenTags::Injury_Location_Leg, EVaesenEquipmentSlot::Legs },
	};
	for (const TPair<FGameplayTag, EVaesenEquipmentSlot>& Cover : Covers)
	{
		const UVaesenArmorItem* const Worn = Location.MatchesTag(Cover.Key) && Character->GetEquipment() ? Cast<UVaesenArmorItem>(Character->GetEquipment()->GetItemInSlot(Cover.Value)) : nullptr;
		if (Worn)
		{
			Damage = FMath::Max(0.0f, Damage - Worn->Protection * Rules.DamagePerArmorPoint);
		}
	}

	float Difficulty = Rules.HitDifficultyBase + Rules.HitDifficultyPerDamage * Damage;
	if (Character->GetAbilitySystemComponent()->HasMatchingGameplayTag(VaesenTags::State_Exhausted))
	{
		Difficulty += Rules.ExhaustedInjuryDifficulty;
	}
	const bool bBullet = Source == VaesenTags::Injury_Source_Bullet;
	const FVaesenCheckResult Check = UVaesenCheckLibrary::PerformCheck(Character, VaesenTags::Attribute_Physique,
		bBullet ? FGameplayTag() : VaesenTags::Skill_Endurance, Difficulty, 0.0f, VaesenTags::Check_Injury);
	return Injure(*Character, Source, Location, Check, bBullet && Rules.bBulletsAlwaysWound);
}

FVaesenInjuryOutcome UVaesenInjuryChecks::ResolveHazard(AVaesenBaseCharacter* Character, FGameplayTag Source, FGameplayTag Attribute, FGameplayTag Skill,
	float Difficulty, FGameplayTag Location)
{
	if (!Character || !Character->HasAuthority())
	{
		return FVaesenInjuryOutcome();
	}
	if (Character->GetAbilitySystemComponent()->HasMatchingGameplayTag(VaesenTags::State_Exhausted))
	{
		Difficulty += UVaesenRulesSettings::Get()->ExhaustedInjuryDifficulty;
	}
	const FVaesenCheckResult Check = UVaesenCheckLibrary::PerformCheck(Character, Attribute.IsValid() ? Attribute : VaesenTags::Attribute_Physique,
		Skill, Difficulty, 0.0f, VaesenTags::Check_Injury);
	return Injure(*Character, Source, Location, Check, false);
}
