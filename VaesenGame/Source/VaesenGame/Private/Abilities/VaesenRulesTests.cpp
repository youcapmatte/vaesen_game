#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryChecks.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Misc/AutomationTest.h"

#if WITH_DEV_AUTOMATION_TESTS

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenCheckArithmeticTest, "Vaesen.Rules.Check.Arithmetic",
	EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ServerContext | EAutomationTestFlags::EngineFilter)

bool FVaesenCheckArithmeticTest::RunTest(const FString& Parameters)
{
	// The spec's own numbers, whatever the project's settings say.
	const FVaesenCheckRules Rules;

	TestEqual(TEXT("Score is attribute x 10 + skill + modifiers"), VaesenCheck::Score(6.0f, 40.0f, -10.0f), 90.0f);
	TestEqual(TEXT("A skill counts to 100 at most"), VaesenCheck::Score(1.0f, 250.0f, 0.0f), 110.0f);

	TestEqual(TEXT("Even odds when the score is the difficulty"), VaesenCheck::Chance(80.0f, 80.0f, Rules), 50);
	TestEqual(TEXT("Half a per cent for each point over"), VaesenCheck::Chance(100.0f, 80.0f, Rules), 60);
	TestEqual(TEXT("Never above 95"), VaesenCheck::Chance(200.0f, 10.0f, Rules), 95);
	TestEqual(TEXT("Never below 5"), VaesenCheck::Chance(10.0f, 200.0f, Rules), 5);

	FVaesenCheckResult Result = VaesenCheck::Resolve(100.0f, 80.0f, 60, Rules);
	TestTrue(TEXT("A roll of the chance succeeds"), Result.bSuccess);
	TestEqual(TEXT("With no margin"), Result.Margin, 0);
	TestEqual(TEXT("As an ordinary success"), Result.Tier, EVaesenCheckTier::Success);

	Result = VaesenCheck::Resolve(100.0f, 80.0f, 61, Rules);
	TestFalse(TEXT("One over the chance fails"), Result.bSuccess);
	TestEqual(TEXT("By one"), Result.Margin, -1);
	TestEqual(TEXT("As an ordinary failure"), Result.Tier, EVaesenCheckTier::Fail);

	TestEqual(TEXT("A success by 40 is critical"), VaesenCheck::Resolve(100.0f, 80.0f, 20, Rules).Tier, EVaesenCheckTier::CriticalSuccess);
	TestEqual(TEXT("A failure by 40 is critical"), VaesenCheck::Resolve(100.0f, 80.0f, 100, Rules).Tier, EVaesenCheckTier::CriticalFail);
	TestFalse(TEXT("The best odds still fail on 96"), VaesenCheck::Resolve(200.0f, 10.0f, 96, Rules).bSuccess);
	TestTrue(TEXT("The worst odds still succeed on 5"), VaesenCheck::Resolve(10.0f, 200.0f, 5, Rules).bSuccess);
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenRulesDataTest, "Vaesen.Rules.Data",
	EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ServerContext | EAutomationTestFlags::EngineFilter)

bool FVaesenRulesDataTest::RunTest(const FString& Parameters)
{
	const UVaesenRulesSettings* const Settings = UVaesenRulesSettings::Get();
	TestTrue(TEXT("The setting has its skills"), Settings->Skills.Num() >= VaesenTags::AllSkills().Num());
	for (const FVaesenSkillDefinition& Skill : Settings->Skills)
	{
		TestTrue(*FString::Printf(TEXT("%s has a governing attribute"), *Skill.Tag.ToString()), UVaesenAttributeSet::AttributeOf(Skill.GoverningAttribute).IsValid());
	}
	const FVaesenSkillDefinition* const OldNorse = Settings->FindSkill(VaesenTags::Skill_Language_OldNorse);
	TestTrue(TEXT("Old Norse is a skill"), OldNorse != nullptr);
	TestEqual(TEXT("With a name to show"), OldNorse ? OldNorse->DisplayName.ToString() : FString(), FString(TEXT("Old Norse")));
	TestEqual(TEXT("Ten archetypes"), Settings->Archetypes.Num(), 10);
	TestEqual(TEXT("Six attributes"), UVaesenAttributeSet::CoreAttributes().Num(), 6);
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenInjuryRulesTest, "Vaesen.Rules.Injuries",
	EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ServerContext | EAutomationTestFlags::EngineFilter)

bool FVaesenInjuryRulesTest::RunTest(const FString& Parameters)
{
	// The class defaults: the rules as written, whatever the project's ini has changed.
	const UVaesenRulesSettings& Rules = *NewObject<UVaesenRulesSettings>();

	// A fall of 3 m under 980 cm/s2 ends at about 767 cm/s.
	TestTrue(TEXT("Height from landing speed"), FMath::IsNearlyEqual(VaesenInjuryRules::FallHeight(766.8f, -980.0f), 300.0f, 1.0f));
	TestEqual(TEXT("No gravity, no fall"), VaesenInjuryRules::FallHeight(500.0f, 0.0f), 0.0f);

	TestEqual(TEXT("A narrow failure is minor"), VaesenInjuryRules::SeverityOf(-5, Rules), EVaesenInjurySeverity::Minor);
	TestEqual(TEXT("Past the first margin, moderate"), VaesenInjuryRules::SeverityOf(-(Rules.ModerateFromMargin + 1), Rules), EVaesenInjurySeverity::Moderate);
	TestEqual(TEXT("Past the second, serious"), VaesenInjuryRules::SeverityOf(-(Rules.SeriousFromMargin + 1), Rules), EVaesenInjurySeverity::Serious);
	TestEqual(TEXT("Past the last, critical"), VaesenInjuryRules::SeverityOf(-(Rules.CriticalFromMargin + 1), Rules), EVaesenInjurySeverity::Critical);

	// Every injury is whole, and everything it points at is there.
	for (const FVaesenInjuryDefinition& Injury : Rules.Injuries)
	{
		const FString Name = Injury.Id.ToString();
		TestTrue(*FString::Printf(TEXT("%s has a type"), *Name), Injury.Type.IsValid());
		TestTrue(*FString::Printf(TEXT("%s worsens into something there is"), *Name), Injury.WorsensInto.IsNone() || Rules.FindInjury(Injury.WorsensInto));
		TestTrue(*FString::Printf(TEXT("%s is treated into something there is"), *Name), Injury.DowngradeOnTreatment.IsNone() || Rules.FindInjury(Injury.DowngradeOnTreatment));
		TestTrue(*FString::Printf(TEXT("%s heals unless permanent"), *Name), (Injury.Severity == EVaesenInjurySeverity::Permanent) == (Injury.HealMinutes <= 0.0f));
		for (const FVaesenStatModifier& Modifier : Injury.Modifiers)
		{
			TestTrue(*FString::Printf(TEXT("%s changes a stat there is (%s)"), *Name, *Modifier.Stat.ToString()), VaesenConditions::AttributeOf(Modifier.Stat).IsValid());
		}
	}
	for (const FVaesenInjuryTableRow& Row : Rules.InjuryTable)
	{
		const FVaesenInjuryDefinition* const Injury = Rules.FindInjury(Row.Injury);
		TestTrue(*FString::Printf(TEXT("The table's %s is an injury"), *Row.Injury.ToString()), Injury != nullptr);
		TestTrue(*FString::Printf(TEXT("The table's %s can be where its row puts it"), *Row.Injury.ToString()),
			!Injury || !Row.Location.IsValid() || Injury->AllowsLocation(Row.Location));
	}

	// The spec's examples.
	const FVaesenInjuryDefinition* const Sprain = Rules.FindInjury(TEXT("SprainLeg"));
	TestTrue(TEXT("A sprained leg stops sprinting and jumping"), Sprain && Sprain->GrantedTags.HasTagExact(VaesenTags::Injury_Block_Sprint) && Sprain->GrantedTags.HasTagExact(VaesenTags::Injury_Block_Jump));
	const FVaesenInjuryDefinition* const BrokenArm = Rules.FindInjury(TEXT("FractureArm"));
	TestTrue(TEXT("A broken arm stops two-handed weapons"), BrokenArm && BrokenArm->GrantedTags.HasTagExact(VaesenTags::Injury_Block_TwoHanded));

	// Picking from the table.
	const FVaesenInjuryTableRow* Row = VaesenInjuryRules::PickRow(Rules, VaesenTags::Injury_Source_Bullet, VaesenTags::Injury_Location_Leg_Left, EVaesenInjurySeverity::Serious, 0.5f);
	TestEqual(TEXT("A serious bullet in the leg is a gunshot wound in the leg"), Row ? Row->Injury : NAME_None, FName(TEXT("GunshotLeg")));
	Row = VaesenInjuryRules::PickRow(Rules, VaesenTags::Injury_Source_Fire, VaesenTags::Injury_Location_Arm_Right, EVaesenInjurySeverity::Critical, 0.5f);
	TestEqual(TEXT("With no row that bad, the next milder"), Row ? Row->Injury : NAME_None, FName(TEXT("BurnHands")));
	Row = VaesenInjuryRules::PickRow(Rules, VaesenTags::Injury_Source_Fall, VaesenTags::Injury_Location_Leg, EVaesenInjurySeverity::Permanent, 0.5f);
	TestNull(TEXT("A fall leaves nothing permanent"), Row);
	Row = VaesenInjuryRules::PickRow(Rules, VaesenTags::Injury_Source_Fall, FGameplayTag(), EVaesenInjurySeverity::Minor, 0.0f);
	TestEqual(TEXT("The first row by weight"), Row ? Row->Injury : NAME_None, FName(TEXT("SprainLeg")));
	Row = VaesenInjuryRules::PickRow(Rules, VaesenTags::Injury_Source_Fall, FGameplayTag(), EVaesenInjurySeverity::Minor, 0.99f);
	TestEqual(TEXT("The last row by weight"), Row ? Row->Injury : NAME_None, FName(TEXT("Bruise")));

	TestEqual(TEXT("A thigh is a leg"), Rules.LocationOfBone(TEXT("thigh_l")), VaesenTags::Injury_Location_Leg_Left.GetTag());
	TestEqual(TEXT("A lower arm is an arm"), Rules.LocationOfBone(TEXT("lowerarm_r")), VaesenTags::Injury_Location_Arm_Right.GetTag());
	TestEqual(TEXT("Anything else is the body"), Rules.LocationOfBone(TEXT("root")), VaesenTags::Injury_Location_Torso.GetTag());

	TestTrue(TEXT("Laudanum is a remedy"), Rules.FindRemedy(VaesenTags::Effect_Laudanum) != nullptr);
	const FVaesenRemedy* const Yarrow = Rules.FindRemedy(VaesenTags::Effect_Yarrow);
	TestTrue(TEXT("Yarrow stops bleeding"), Yarrow && Yarrow->bStopsBleeding);
	return true;
}

#endif
