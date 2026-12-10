#include "Abilities/VaesenRulesSettings.h"

#include "Abilities/VaesenGameplayTags.h"

UVaesenRulesSettings::UVaesenRulesSettings()
{
	// This setting's skills and archetypes, until Config/DefaultGame.ini lists others.
	for (const VaesenTags::FSkill& Skill : VaesenTags::AllSkills())
	{
		FVaesenSkillDefinition& Definition = Skills.AddDefaulted_GetRef();
		Definition.Tag = Skill.Tag;
		Definition.GoverningAttribute = Skill.Attribute;
		// "Skill.Logic.Language.OldNorse" is called "Old Norse".
		FString Name = Skill.Tag.GetTagName().ToString();
		int32 Dot = INDEX_NONE;
		if (Name.FindLastChar(TEXT('.'), Dot))
		{
			Name.RightChopInline(Dot + 1);
		}
		Definition.DisplayName = FText::FromString(FName::NameToDisplayString(Name, false));
	}

	const TPair<const TCHAR*, FGameplayTag> Keys[] = {
		{ TEXT("Academic"), VaesenTags::Attribute_Logic }, { TEXT("Doctor"), VaesenTags::Attribute_Logic },
		{ TEXT("Hunter"), VaesenTags::Attribute_Precision }, { TEXT("Occultist"), VaesenTags::Attribute_Empathy },
		{ TEXT("Officer"), VaesenTags::Attribute_Precision }, { TEXT("Priest"), VaesenTags::Attribute_Resolve },
		{ TEXT("Private Detective"), VaesenTags::Attribute_Logic }, { TEXT("Servant"), VaesenTags::Attribute_Physique },
		{ TEXT("Vagabond"), VaesenTags::Attribute_Physique }, { TEXT("Writer"), VaesenTags::Attribute_Empathy },
	};
	for (const TPair<const TCHAR*, FGameplayTag>& Key : Keys)
	{
		FVaesenArchetype& Archetype = Archetypes.AddDefaulted_GetRef();
		Archetype.Id = Key.Key;
		Archetype.KeyAttribute = Key.Value;
	}

	using namespace VaesenTags;
	WindedModifiers = { { Stat_Sway, 0.25f } };
	ExhaustedModifiers = { { Stat_Sway, 0.5f }, { Stat_InteractionSpeed, -0.2f }, { Stat_MeleeDamage, -0.2f } };
	UneasyModifiers = { { Stat_Sway, 0.15f } };
	TerrifiedModifiers = { { Stat_Sway, 0.3f }, { Stat_Logic, -2.0f } };
	PainLowModifiers = { { Stat_Sway, 0.2f }, { Stat_ReloadSpeed, -0.15f }, { Stat_InteractionSpeed, -0.15f } };
	PainMediumModifiers = { { Stat_Sway, 0.4f }, { Stat_ReloadSpeed, -0.3f }, { Stat_InteractionSpeed, -0.3f }, { Stat_Noise, 0.3f } };
	PainHighModifiers = { { Stat_Sway, 0.6f }, { Stat_ReloadSpeed, -0.5f }, { Stat_InteractionSpeed, -0.5f }, { Stat_Noise, 0.5f }, { Stat_MoveSpeed, -0.2f } };
	FearDifficulty = { 50.0f, 75.0f, 100.0f };
	FearComposureLoss = { 20.0f, 40.0f, 60.0f };
	FocusModifiers = { { Stat_Sway, -0.5f }, { Stat_MoveSpeed, -0.5f } };
	TreatmentDifficulty = { 40.0f, 55.0f, 70.0f, 85.0f, 85.0f };
	DulledSkills.AddTag(Skill_Vigilance);
	DulledSkills.AddTag(Skill_Investigation);
	{
		FVaesenRemedy& Laudanum = Remedies.AddDefaulted_GetRef();
		Laudanum.Effect = Effect_Laudanum;
		Laudanum.Modifiers = { { Stat_Pain, -30.0f } };
		Laudanum.GrantedTags.AddTag(State_Dulled);
		Laudanum.Seconds = 600.0f;
		FVaesenRemedy& Yarrow = Remedies.AddDefaulted_GetRef();
		Yarrow.Effect = Effect_Yarrow;
		Yarrow.bStopsBleeding = true;
	}
	AddDefaultInjuries();
}

const FVaesenRemedy* UVaesenRulesSettings::FindRemedy(const FGameplayTag& Effect) const
{
	return Remedies.FindByPredicate([&Effect](const FVaesenRemedy& Remedy) { return Remedy.Effect == Effect; });
}

const FVaesenSkillDefinition* UVaesenRulesSettings::FindSkill(const FGameplayTag& Tag) const
{
	return Skills.FindByPredicate([&Tag](const FVaesenSkillDefinition& Skill) { return Skill.Tag == Tag; });
}

const FVaesenArchetype* UVaesenRulesSettings::FindArchetype(const FString& Id) const
{
	return Archetypes.FindByPredicate([&Id](const FVaesenArchetype& Archetype) { return Archetype.Id.Equals(Id, ESearchCase::IgnoreCase); });
}

const FVaesenInjuryDefinition* UVaesenRulesSettings::FindInjury(FName Id) const
{
	return Injuries.FindByPredicate([Id](const FVaesenInjuryDefinition& Injury) { return Injury.Id == Id; });
}

FGameplayTag UVaesenRulesSettings::LocationOfBone(FName Bone) const
{
	const FString Name = Bone.ToString();
	for (const FVaesenBoneLocation& One : BoneLocations)
	{
		if (!One.BoneNamePart.IsEmpty() && Name.Contains(One.BoneNamePart, ESearchCase::IgnoreCase))
		{
			return One.Location;
		}
	}
	return VaesenTags::Injury_Location_Torso;
}

void UVaesenRulesSettings::AddDefaultInjuries()
{
	using namespace VaesenTags;
	typedef EVaesenInjurySeverity S;
	typedef EVaesenTreatment T;
	const float Day = 24.0f * 60.0f;

	const auto Injury = [this](const TCHAR* Id, const TCHAR* Name, const FGameplayTag& Type, std::initializer_list<FGameplayTag> Where, S Severity,
		float Pain, float Bleed, float HealMinutes, T Treatment, std::initializer_list<FVaesenStatModifier> Changes = {}, std::initializer_list<FGameplayTag> Tags = {}) -> FVaesenInjuryDefinition&
	{
		FVaesenInjuryDefinition& One = Injuries.AddDefaulted_GetRef();
		One.Id = Id;
		One.DisplayName = FText::FromString(Name);
		One.Type = Type;
		for (const FGameplayTag& Place : Where)
		{
			One.AllowedLocations.AddTag(Place);
		}
		One.Severity = Severity;
		One.Pain = Pain;
		One.BleedPerSecond = Bleed;
		One.HealMinutes = HealMinutes;
		One.RequiredTreatment = Treatment;
		One.Modifiers = Changes;
		for (const FGameplayTag& Tag : Tags)
		{
			One.GrantedTags.AddTag(Tag);
		}
		return One;
	};
	const FGameplayTag Head = Injury_Location_Head, Torso = Injury_Location_Torso, Arm = Injury_Location_Arm, Leg = Injury_Location_Leg;

	Injury(TEXT("Bruise"), TEXT("Bruise"), Injury_Type_Bruise, {}, S::Minor, 6.0f, 0.0f, 2 * Day, T::None);
	Injury(TEXT("Cut"), TEXT("Cut"), Injury_Type_Cut, {}, S::Minor, 8.0f, 0.5f, 3 * Day, T::FirstAid);
	Injury(TEXT("SprainLeg"), TEXT("Sprained leg"), Injury_Type_Sprain, { Leg }, S::Minor, 15.0f, 0.0f, 5 * Day, T::FirstAid,
		{ { Stat_MoveSpeed, -0.3f }, { Stat_Noise, 0.3f } }, { Injury_Block_Sprint, Injury_Block_Jump }).DowngradeOnTreatment = TEXT("StrappedLeg");
	Injury(TEXT("StrappedLeg"), TEXT("Strapped leg"), Injury_Type_Sprain, { Leg }, S::Minor, 8.0f, 0.0f, 3 * Day, T::None,
		{ { Stat_MoveSpeed, -0.1f } }, { Injury_Block_Sprint });
	Injury(TEXT("SprainArm"), TEXT("Sprained arm"), Injury_Type_Sprain, { Arm }, S::Minor, 12.0f, 0.0f, 5 * Day, T::FirstAid,
		{ { Stat_ReloadSpeed, -0.15f }, { Stat_MeleeDamage, -0.1f } });
	{
		FVaesenInjuryDefinition& One = Injury(TEXT("DeepCutArm"), TEXT("Deep cut in the arm"), Injury_Type_DeepCut, { Arm }, S::Moderate, 20.0f, 1.5f, 10 * Day, T::FirstAid,
			{ { Stat_ReloadSpeed, -0.25f }, { Stat_MeleeDamage, -0.2f } });
		One.WorsensInto = TEXT("Infection");
		One.WorsensAfterMinutes = 2 * Day;
		One.DowngradeOnTreatment = TEXT("Cut");
	}
	{
		FVaesenInjuryDefinition& One = Injury(TEXT("DeepCut"), TEXT("Deep cut"), Injury_Type_DeepCut, { Head, Torso, Leg }, S::Moderate, 20.0f, 1.5f, 10 * Day, T::FirstAid);
		One.WorsensInto = TEXT("Infection");
		One.WorsensAfterMinutes = 2 * Day;
		One.DowngradeOnTreatment = TEXT("Cut");
	}
	Injury(TEXT("Infection"), TEXT("Infected wound"), Injury_Type_Infection, {}, S::Serious, 30.0f, 0.0f, 14 * Day, T::Surgery,
		{ { Stat_Physique, -1.0f }, { Stat_StaminaDrain, 0.25f } });
	Injury(TEXT("CrackedRib"), TEXT("Cracked rib"), Injury_Type_CrackedRib, { Torso }, S::Moderate, 20.0f, 0.0f, 21 * Day, T::None,
		{ { Stat_StaminaDrain, 0.5f }, { Stat_Noise, 0.2f } });
	Injury(TEXT("Concussion"), TEXT("Concussion"), Injury_Type_Concussion, { Head }, S::Moderate, 15.0f, 0.0f, 7 * Day, T::None,
		{ { Stat_Logic, -2.0f } });
	Injury(TEXT("FractureLeg"), TEXT("Broken leg"), Injury_Type_Fracture, { Leg }, S::Serious, 40.0f, 0.0f, 42 * Day, T::Surgery,
		{ { Stat_MoveSpeed, -0.6f }, { Stat_Noise, 0.3f } }, { Injury_Block_Sprint, Injury_Block_Jump, Injury_Block_Climb }).DowngradeOnTreatment = TEXT("SetLeg");
	Injury(TEXT("SetLeg"), TEXT("Splinted leg"), Injury_Type_Fracture, { Leg }, S::Moderate, 20.0f, 0.0f, 30 * Day, T::None,
		{ { Stat_MoveSpeed, -0.4f } }, { Injury_Block_Sprint, Injury_Block_Jump, Injury_Block_Climb });
	Injury(TEXT("FractureArm"), TEXT("Broken arm"), Injury_Type_Fracture, { Arm }, S::Serious, 35.0f, 0.0f, 42 * Day, T::Surgery,
		{ { Stat_ReloadSpeed, -0.5f }, { Stat_MeleeDamage, -0.3f } }, { Injury_Block_TwoHanded, Injury_Block_Climb }).DowngradeOnTreatment = TEXT("SetArm");
	Injury(TEXT("SetArm"), TEXT("Splinted arm"), Injury_Type_Fracture, { Arm }, S::Moderate, 15.0f, 0.0f, 30 * Day, T::None,
		{ { Stat_ReloadSpeed, -0.5f } }, { Injury_Block_TwoHanded, Injury_Block_Climb });
	{
		FVaesenInjuryDefinition& One = Injury(TEXT("GunshotArm"), TEXT("Gunshot wound in the arm"), Injury_Type_Gunshot, { Arm }, S::Serious, 50.0f, 3.0f, 30 * Day, T::Surgery,
			{ { Stat_ReloadSpeed, -0.5f }, { Stat_MeleeDamage, -0.3f } }, { Injury_Block_TwoHanded, Injury_Block_Climb });
		One.WorsensInto = TEXT("Infection");
		One.WorsensAfterMinutes = Day;
		One.DowngradeOnTreatment = TEXT("DeepCutArm");
	}
	{
		FVaesenInjuryDefinition& One = Injury(TEXT("GunshotLeg"), TEXT("Gunshot wound in the leg"), Injury_Type_Gunshot, { Leg }, S::Serious, 50.0f, 3.0f, 30 * Day, T::Surgery,
			{ { Stat_MoveSpeed, -0.6f } }, { Injury_Block_Sprint, Injury_Block_Jump, Injury_Block_Climb });
		One.WorsensInto = TEXT("Infection");
		One.WorsensAfterMinutes = Day;
		One.DowngradeOnTreatment = TEXT("DeepCut");
	}
	Injury(TEXT("GunshotTorso"), TEXT("Gunshot wound in the body"), Injury_Type_Gunshot, { Torso }, S::Critical, 60.0f, 4.0f, 40 * Day, T::Surgery,
		{ { Stat_StaminaDrain, 0.5f } }).DowngradeOnTreatment = TEXT("DeepCut");
	Injury(TEXT("GunshotHead"), TEXT("Gunshot wound in the head"), Injury_Type_Gunshot, { Head }, S::Critical, 70.0f, 4.0f, 60 * Day, T::Surgery,
		{ { Stat_Logic, -2.0f } }).DowngradeOnTreatment = TEXT("Concussion");
	Injury(TEXT("CrushedBody"), TEXT("Crushed"), Injury_Type_Fracture, { Torso }, S::Critical, 60.0f, 2.0f, 60 * Day, T::Surgery,
		{ { Stat_StaminaDrain, 0.5f }, { Stat_MoveSpeed, -0.4f } }, { Injury_Block_Sprint, Injury_Block_Jump, Injury_Block_Climb }).DowngradeOnTreatment = TEXT("CrackedRib");
	Injury(TEXT("BurnHands"), TEXT("Burned hands"), Injury_Type_Burn, { Arm }, S::Moderate, 25.0f, 0.0f, 14 * Day, T::FirstAid, { { Stat_Precision, -2.0f } });
	Injury(TEXT("BurnFeet"), TEXT("Burned feet"), Injury_Type_Burn, { Leg }, S::Moderate, 25.0f, 0.0f, 14 * Day, T::FirstAid, { { Stat_MoveSpeed, -0.15f } });
	Injury(TEXT("FrostbiteHands"), TEXT("Frostbitten hands"), Injury_Type_Frostbite, { Arm }, S::Moderate, 20.0f, 0.0f, 14 * Day, T::FirstAid, { { Stat_Precision, -2.0f } });
	Injury(TEXT("FrostbiteFeet"), TEXT("Frostbitten feet"), Injury_Type_Frostbite, { Leg }, S::Moderate, 20.0f, 0.0f, 14 * Day, T::FirstAid, { { Stat_MoveSpeed, -0.15f } });
	Injury(TEXT("SeveredArm"), TEXT("Lost arm"), Injury_Type_Severed, { Arm }, S::Permanent, 25.0f, 5.0f, 0.0f, T::Surgery,
		{ { Stat_ReloadSpeed, -0.6f }, { Stat_MeleeDamage, -0.3f } }, { Injury_Block_TwoHanded, Injury_Block_Climb });
	Injury(TEXT("LostEye"), TEXT("Lost eye"), Injury_Type_LostEye, { Head }, S::Permanent, 10.0f, 1.0f, 0.0f, T::FirstAid,
		{ { Stat_FieldOfView, -0.2f }, { Stat_Sway, 0.3f } });

	const auto Row = [this](const FGameplayTag& Source, const FGameplayTag& Where, S Severity, const TCHAR* Id, float Weight = 1.0f)
	{
		FVaesenInjuryTableRow& One = InjuryTable.AddDefaulted_GetRef();
		One.Source = Source;
		One.Location = Where;
		One.Severity = Severity;
		One.Injury = Id;
		One.Weight = Weight;
	};
	const FGameplayTag Anywhere;

	// A fall: mostly the legs.
	Row(Injury_Source_Fall, Leg, S::Minor, TEXT("SprainLeg"), 6.0f);
	Row(Injury_Source_Fall, Arm, S::Minor, TEXT("SprainArm"), 2.0f);
	Row(Injury_Source_Fall, Anywhere, S::Minor, TEXT("Bruise"), 2.0f);
	Row(Injury_Source_Fall, Leg, S::Moderate, TEXT("SprainLeg"), 4.0f);
	Row(Injury_Source_Fall, Torso, S::Moderate, TEXT("CrackedRib"), 3.0f);
	Row(Injury_Source_Fall, Head, S::Moderate, TEXT("Concussion"), 2.0f);
	Row(Injury_Source_Fall, Leg, S::Serious, TEXT("FractureLeg"), 6.0f);
	Row(Injury_Source_Fall, Arm, S::Serious, TEXT("FractureArm"), 3.0f);
	Row(Injury_Source_Fall, Torso, S::Critical, TEXT("CrushedBody"));

	// Blades.
	Row(Injury_Source_Melee, Anywhere, S::Minor, TEXT("Cut"));
	Row(Injury_Source_Melee, Arm, S::Moderate, TEXT("DeepCutArm"));
	Row(Injury_Source_Melee, Anywhere, S::Moderate, TEXT("DeepCut"));
	Row(Injury_Source_Melee, Arm, S::Serious, TEXT("DeepCutArm"));
	Row(Injury_Source_Melee, Anywhere, S::Serious, TEXT("DeepCut"));
	Row(Injury_Source_Melee, Torso, S::Critical, TEXT("CrushedBody"));
	Row(Injury_Source_Melee, Anywhere, S::Critical, TEXT("DeepCut"));
	Row(Injury_Source_Melee, Arm, S::Permanent, TEXT("SeveredArm"));
	Row(Injury_Source_Melee, Head, S::Permanent, TEXT("LostEye"));

	// Fists, clubs, hooves.
	Row(Injury_Source_Blunt, Anywhere, S::Minor, TEXT("Bruise"));
	Row(Injury_Source_Blunt, Head, S::Moderate, TEXT("Concussion"));
	Row(Injury_Source_Blunt, Torso, S::Moderate, TEXT("CrackedRib"));
	Row(Injury_Source_Blunt, Arm, S::Moderate, TEXT("SprainArm"));
	Row(Injury_Source_Blunt, Leg, S::Moderate, TEXT("SprainLeg"));
	Row(Injury_Source_Blunt, Arm, S::Serious, TEXT("FractureArm"));
	Row(Injury_Source_Blunt, Leg, S::Serious, TEXT("FractureLeg"));
	Row(Injury_Source_Blunt, Head, S::Serious, TEXT("Concussion"));
	Row(Injury_Source_Blunt, Torso, S::Serious, TEXT("CrackedRib"));
	Row(Injury_Source_Blunt, Anywhere, S::Critical, TEXT("CrushedBody"));

	// Bullets.
	Row(Injury_Source_Bullet, Anywhere, S::Minor, TEXT("Cut"));
	Row(Injury_Source_Bullet, Arm, S::Moderate, TEXT("DeepCutArm"));
	Row(Injury_Source_Bullet, Anywhere, S::Moderate, TEXT("DeepCut"));
	Row(Injury_Source_Bullet, Arm, S::Serious, TEXT("GunshotArm"));
	Row(Injury_Source_Bullet, Leg, S::Serious, TEXT("GunshotLeg"));
	Row(Injury_Source_Bullet, Torso, S::Serious, TEXT("GunshotTorso"));
	Row(Injury_Source_Bullet, Head, S::Serious, TEXT("GunshotHead"));
	Row(Injury_Source_Bullet, Torso, S::Critical, TEXT("GunshotTorso"));
	Row(Injury_Source_Bullet, Head, S::Critical, TEXT("GunshotHead"));
	Row(Injury_Source_Bullet, Arm, S::Critical, TEXT("GunshotArm"));
	Row(Injury_Source_Bullet, Leg, S::Critical, TEXT("GunshotLeg"));
	Row(Injury_Source_Bullet, Arm, S::Permanent, TEXT("SeveredArm"));
	Row(Injury_Source_Bullet, Head, S::Permanent, TEXT("LostEye"));

	// Fire and cold.
	Row(Injury_Source_Fire, Arm, S::Moderate, TEXT("BurnHands"));
	Row(Injury_Source_Fire, Leg, S::Moderate, TEXT("BurnFeet"));
	Row(Injury_Source_Cold, Arm, S::Moderate, TEXT("FrostbiteHands"));
	Row(Injury_Source_Cold, Leg, S::Moderate, TEXT("FrostbiteFeet"));

	// The mannequin's and the MetaHuman's bone names.
	const TPair<const TCHAR*, FGameplayTag> Bones[] = {
		{ TEXT("head"), Head }, { TEXT("neck"), Head },
		{ TEXT("arm_l"), Injury_Location_Arm_Left }, { TEXT("hand_l"), Injury_Location_Arm_Left }, { TEXT("clavicle_l"), Injury_Location_Arm_Left },
		{ TEXT("arm_r"), Injury_Location_Arm_Right }, { TEXT("hand_r"), Injury_Location_Arm_Right }, { TEXT("clavicle_r"), Injury_Location_Arm_Right },
		{ TEXT("thigh_l"), Injury_Location_Leg_Left }, { TEXT("calf_l"), Injury_Location_Leg_Left }, { TEXT("foot_l"), Injury_Location_Leg_Left },
		{ TEXT("thigh_r"), Injury_Location_Leg_Right }, { TEXT("calf_r"), Injury_Location_Leg_Right }, { TEXT("foot_r"), Injury_Location_Leg_Right },
		{ TEXT("spine"), Torso }, { TEXT("pelvis"), Torso },
	};
	for (const TPair<const TCHAR*, FGameplayTag>& Bone : Bones)
	{
		FVaesenBoneLocation& One = BoneLocations.AddDefaulted_GetRef();
		One.BoneNamePart = Bone.Key;
		One.Location = Bone.Value;
	}
}
