#pragma once

#include "CoreMinimal.h"
#include "NativeGameplayTags.h"

/**
 * The gameplay tags the rules use (Docs/Stats-And-Injuries.md). Native, so code and data name the same things.
 *
 * Skills are one list (VAESEN_SKILLS): name in code, tag, governing attribute. That list is this setting's; another
 * setting brings its own tags and its own rows in Project Settings > Vaesen Rules > Skills.
 */
#define VAESEN_SKILLS(X) \
	X(Brawling, "Skill.Physique.Brawling", Physique) \
	X(MeleeWeapons, "Skill.Physique.MeleeWeapons", Physique) \
	X(Athletics, "Skill.Physique.Athletics", Physique) \
	X(Swimming, "Skill.Physique.Swimming", Physique) \
	X(Endurance, "Skill.Physique.Endurance", Physique) \
	X(Pistol, "Skill.Precision.Pistol", Precision) \
	X(Rifle, "Skill.Precision.Rifle", Precision) \
	X(Shotgun, "Skill.Precision.Shotgun", Precision) \
	X(Stealth, "Skill.Precision.Stealth", Precision) \
	X(Lockpicking, "Skill.Precision.Lockpicking", Precision) \
	X(SleightOfHand, "Skill.Precision.SleightOfHand", Precision) \
	X(FirstAid, "Skill.Precision.FirstAid", Precision) \
	X(Surgery, "Skill.Precision.Surgery", Precision) \
	X(Mechanics, "Skill.Precision.Mechanics", Precision) \
	X(Investigation, "Skill.Logic.Investigation", Logic) \
	X(Vigilance, "Skill.Logic.Vigilance", Logic) \
	X(Folklore, "Skill.Logic.Folklore", Logic) \
	X(Theology, "Skill.Logic.Theology", Logic) \
	X(NaturalScience, "Skill.Logic.NaturalScience", Logic) \
	X(History, "Skill.Logic.History", Logic) \
	X(Law, "Skill.Logic.Law", Logic) \
	X(Medicine, "Skill.Logic.Medicine", Logic) \
	X(Herbalism, "Skill.Logic.Herbalism", Logic) \
	X(Alchemy, "Skill.Logic.Alchemy", Logic) \
	X(Forgery, "Skill.Logic.Forgery", Logic) \
	X(Language_Latin, "Skill.Logic.Language.Latin", Logic) \
	X(Language_German, "Skill.Logic.Language.German", Logic) \
	X(Language_French, "Skill.Logic.Language.French", Logic) \
	X(Language_Finnish, "Skill.Logic.Language.Finnish", Logic) \
	X(Language_Sami, "Skill.Logic.Language.Sami", Logic) \
	X(Language_OldNorse, "Skill.Logic.Language.OldNorse", Logic) \
	X(Persuasion, "Skill.Empathy.Persuasion", Empathy) \
	X(Manipulation, "Skill.Empathy.Manipulation", Empathy) \
	X(Intimidation, "Skill.Empathy.Intimidation", Empathy) \
	X(Inquiry, "Skill.Empathy.Inquiry", Empathy) \
	X(Observation, "Skill.Empathy.Observation", Empathy) \
	X(Inspiration, "Skill.Empathy.Inspiration", Empathy) \
	X(Performance, "Skill.Empathy.Performance", Empathy) \
	X(Etiquette_Nobility, "Skill.Empathy.Etiquette.Nobility", Empathy) \
	X(Etiquette_Clergy, "Skill.Empathy.Etiquette.Clergy", Empathy) \
	X(Etiquette_Bourgeoisie, "Skill.Empathy.Etiquette.Bourgeoisie", Empathy) \
	X(Etiquette_Rural, "Skill.Empathy.Etiquette.Rural", Empathy) \
	X(Nerve, "Skill.Resolve.Nerve", Resolve) \
	X(Faith, "Skill.Resolve.Faith", Resolve) \
	X(Concentration, "Skill.Resolve.Concentration", Resolve) \
	X(Riding, "Skill.Travel.Riding", Physique) \
	X(Driving, "Skill.Travel.Driving", Precision) \
	X(Boating, "Skill.Travel.Boating", Physique) \
	X(Tracking, "Skill.Travel.Tracking", Logic) \
	X(Survival, "Skill.Travel.Survival", Logic)

/**
 * What a condition (a state, an injury, a remedy) can change: name in code, tag, attribute set, attribute. The tag
 * names it in data ("Stat.MoveSpeed -0.3") and carries the amount into the one effect class that applies them all
 * (UVaesenConditionEffect). The first eight are multipliers that rest at 1; the others are the character's own.
 */
#define VAESEN_STATS(X) \
	X(MoveSpeed, "Stat.MoveSpeed", UVaesenConditionSet, MoveSpeedMultiplier) \
	X(Sway, "Stat.Sway", UVaesenConditionSet, SwayMultiplier) \
	X(ReloadSpeed, "Stat.ReloadSpeed", UVaesenConditionSet, ReloadSpeedMultiplier) \
	X(InteractionSpeed, "Stat.InteractionSpeed", UVaesenConditionSet, InteractionSpeedMultiplier) \
	X(MeleeDamage, "Stat.MeleeDamage", UVaesenConditionSet, MeleeDamageMultiplier) \
	X(StaminaDrain, "Stat.StaminaDrain", UVaesenConditionSet, StaminaDrainMultiplier) \
	X(Noise, "Stat.Noise", UVaesenConditionSet, NoiseMultiplier) \
	X(FieldOfView, "Stat.FieldOfView", UVaesenConditionSet, FieldOfViewMultiplier) \
	X(Pain, "Stat.Pain", UVaesenAttributeSet, Pain) \
	X(Physique, "Stat.Physique", UVaesenAttributeSet, Physique) \
	X(Precision, "Stat.Precision", UVaesenAttributeSet, Precision) \
	X(Logic, "Stat.Logic", UVaesenAttributeSet, Logic) \
	X(Empathy, "Stat.Empathy", UVaesenAttributeSet, Empathy) \
	X(Resolve, "Stat.Resolve", UVaesenAttributeSet, Resolve)

namespace VaesenTags
{
#define VAESEN_DECLARE_STAT(Name, Tag, Set, Attribute) VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Stat_##Name);
	VAESEN_STATS(VAESEN_DECLARE_STAT)
#undef VAESEN_DECLARE_STAT

	/** Carried by an effect's spec: how long it lasts (seconds), how much Stamina a wound takes each second. */
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Data_Duration);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Data_Bleed);

	// How the character is doing. Nothing of it is shown as a bar: the tags drive modifiers, cues and what is allowed.
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Winded);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Exhausted);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Collapsed);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Uneasy);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Terrified);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Broken);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Bleeding);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_InPain);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_InPain_Medium);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_InPain_High);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Downed);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Unconscious);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Dulled);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_Focused);
	/** Went down and was not stabilised: out of this mystery (unconscious until it ends). */
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(State_TakenOut);

	// The events that start the abilities every character has.
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Ability_FirstAid);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Ability_Surgery);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Ability_Focus);

	// What a remedy does (a consumable's Effects), beside the item tags of DefaultGameplayTags.ini.
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Effect_Laudanum);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Effect_Yarrow);

	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Head);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Torso);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Arm);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Arm_Left);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Arm_Right);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Leg);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Leg_Left);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Location_Leg_Right);

	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Bruise);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Cut);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_DeepCut);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Sprain);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Fracture);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Gunshot);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Concussion);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Burn);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Frostbite);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Severed);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_LostEye);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_CrackedRib);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Type_Infection);

	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Severity_Minor);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Severity_Moderate);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Severity_Serious);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Severity_Critical);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Severity_Permanent);

	/** What an injury forbids, so an ability lists a few tags and not every injury. */
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Block_Sprint);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Block_Jump);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Block_TwoHanded);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Block_Climb);

	/** Where an injury came from: picks its check and its table. */
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Fall);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Melee);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Blunt);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Bullet);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Fire);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Cold);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Injury_Source_Vaesen);

	// Cues: what is seen and heard of a state. The tags are sent; the sights and sounds for them are not made yet.
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Cue_Groan);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Cue_Collapse);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Cue_Injured);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Cue_Blackout);

	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Physique);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Precision);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Logic);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Empathy);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Resolve);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Attribute_Sight);

#define VAESEN_DECLARE_SKILL(Name, Tag, Attribute) VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Skill_##Name);
	VAESEN_SKILLS(VAESEN_DECLARE_SKILL)
#undef VAESEN_DECLARE_SKILL

	/** A skill of this setting and the attribute it goes with. */
	struct FSkill
	{
		FGameplayTag Tag;
		FGameplayTag Attribute;
	};
	VAESENGAME_API const TArray<FSkill>& AllSkills();

	/** What a check is for: logged with it. */
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Debug);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Injury);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Blackout);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Concentration);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_FirstAid);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Surgery);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Fear);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Focus);
	VAESENGAME_API UE_DECLARE_GAMEPLAY_TAG_EXTERN(Check_Social);
}
