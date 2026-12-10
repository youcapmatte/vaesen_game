#include "Abilities/VaesenGameplayTags.h"

namespace VaesenTags
{
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Physique, "Attribute.Physique", "Strength and toughness");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Precision, "Attribute.Precision", "Steady hands and fine work");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Logic, "Attribute.Logic", "Knowledge and reasoning");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Empathy, "Attribute.Empathy", "Reading and moving people");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Resolve, "Attribute.Resolve", "Nerve, and bearing pain");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Attribute_Sight, "Attribute.Sight", "Seeing vaesen; grows only from meeting them");

#define VAESEN_DEFINE_SKILL(Name, Tag, Attribute) UE_DEFINE_GAMEPLAY_TAG(Skill_##Name, Tag);
	VAESEN_SKILLS(VAESEN_DEFINE_SKILL)
#undef VAESEN_DEFINE_SKILL

	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Check_Debug, "Check.Debug", "A check asked for from the console");
	UE_DEFINE_GAMEPLAY_TAG(Check_Injury, "Check.Injury");
	UE_DEFINE_GAMEPLAY_TAG(Check_Blackout, "Check.Blackout");
	UE_DEFINE_GAMEPLAY_TAG(Check_Concentration, "Check.Concentration");
	UE_DEFINE_GAMEPLAY_TAG(Check_FirstAid, "Check.FirstAid");
	UE_DEFINE_GAMEPLAY_TAG(Check_Surgery, "Check.Surgery");
	UE_DEFINE_GAMEPLAY_TAG(Check_Fear, "Check.Fear");
	UE_DEFINE_GAMEPLAY_TAG(Check_Focus, "Check.Focus");
	UE_DEFINE_GAMEPLAY_TAG(Check_Social, "Check.Social");

#define VAESEN_DEFINE_STAT(Name, Tag, Set, Attribute) UE_DEFINE_GAMEPLAY_TAG(Stat_##Name, Tag);
	VAESEN_STATS(VAESEN_DEFINE_STAT)
#undef VAESEN_DEFINE_STAT

	UE_DEFINE_GAMEPLAY_TAG(Data_Duration, "Data.Duration");
	UE_DEFINE_GAMEPLAY_TAG(Data_Bleed, "Data.Bleed");

	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Winded, "State.Winded", "Stamina low: breathing hard");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Exhausted, "State.Exhausted", "Stamina nearly gone: cannot sprint");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Collapsed, "State.Collapsed", "Stamina gone: down on a knee for a moment");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Uneasy, "State.Uneasy", "Composure low");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Terrified, "State.Terrified", "Composure nearly gone");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Broken, "State.Broken", "Composure gone: the nerve breaks for a moment");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Bleeding, "State.Bleeding", "A wound is bleeding");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_InPain, "State.InPain", "Pain over what the character can shrug off");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_InPain_Medium, "State.InPain.Medium", "Pain that breaks delicate work");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_InPain_High, "State.InPain.High", "Pain that can black the character out");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Downed, "State.Downed", "Down and crawling until someone stabilises them");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Unconscious, "State.Unconscious", "Out cold");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Dulled, "State.Dulled", "Senses dulled by a remedy (laudanum)");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_Focused, "State.Focused", "Holding focus");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(State_TakenOut, "State.TakenOut", "Went down and was not stabilised: out of this mystery");
	UE_DEFINE_GAMEPLAY_TAG(Ability_FirstAid, "Ability.FirstAid");
	UE_DEFINE_GAMEPLAY_TAG(Ability_Surgery, "Ability.Surgery");
	UE_DEFINE_GAMEPLAY_TAG(Ability_Focus, "Ability.Focus");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Effect_Laudanum, "Effect.Laudanum", "Takes pain away and dulls the senses");
	UE_DEFINE_GAMEPLAY_TAG_COMMENT(Effect_Yarrow, "Effect.Yarrow", "Stops bleeding");

	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Head, "Injury.Location.Head");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Torso, "Injury.Location.Torso");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Arm, "Injury.Location.Arm");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Arm_Left, "Injury.Location.Arm.Left");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Arm_Right, "Injury.Location.Arm.Right");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Leg, "Injury.Location.Leg");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Leg_Left, "Injury.Location.Leg.Left");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Location_Leg_Right, "Injury.Location.Leg.Right");

	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Bruise, "Injury.Type.Bruise");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Cut, "Injury.Type.Cut");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_DeepCut, "Injury.Type.DeepCut");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Sprain, "Injury.Type.Sprain");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Fracture, "Injury.Type.Fracture");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Gunshot, "Injury.Type.Gunshot");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Concussion, "Injury.Type.Concussion");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Burn, "Injury.Type.Burn");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Frostbite, "Injury.Type.Frostbite");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Severed, "Injury.Type.Severed");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_LostEye, "Injury.Type.LostEye");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_CrackedRib, "Injury.Type.CrackedRib");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Type_Infection, "Injury.Type.Infection");

	UE_DEFINE_GAMEPLAY_TAG(Injury_Severity_Minor, "Injury.Severity.Minor");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Severity_Moderate, "Injury.Severity.Moderate");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Severity_Serious, "Injury.Severity.Serious");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Severity_Critical, "Injury.Severity.Critical");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Severity_Permanent, "Injury.Severity.Permanent");

	UE_DEFINE_GAMEPLAY_TAG(Injury_Block_Sprint, "Injury.Block.Sprint");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Block_Jump, "Injury.Block.Jump");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Block_TwoHanded, "Injury.Block.TwoHanded");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Block_Climb, "Injury.Block.Climb");

	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Fall, "Injury.Source.Fall");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Melee, "Injury.Source.Melee");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Blunt, "Injury.Source.Blunt");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Bullet, "Injury.Source.Bullet");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Fire, "Injury.Source.Fire");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Cold, "Injury.Source.Cold");
	UE_DEFINE_GAMEPLAY_TAG(Injury_Source_Vaesen, "Injury.Source.Vaesen");

	UE_DEFINE_GAMEPLAY_TAG(Cue_Groan, "GameplayCue.Vaesen.Groan");
	UE_DEFINE_GAMEPLAY_TAG(Cue_Collapse, "GameplayCue.Vaesen.Collapse");
	UE_DEFINE_GAMEPLAY_TAG(Cue_Injured, "GameplayCue.Vaesen.Injured");
	UE_DEFINE_GAMEPLAY_TAG(Cue_Blackout, "GameplayCue.Vaesen.Blackout");

	const TArray<FSkill>& AllSkills()
	{
#define VAESEN_LIST_SKILL(Name, Tag, Attribute) { Skill_##Name, Attribute_##Attribute },
		static const TArray<FSkill> Skills = { VAESEN_SKILLS(VAESEN_LIST_SKILL) };
#undef VAESEN_LIST_SKILL
		return Skills;
	}
}
