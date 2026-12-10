#include "Abilities/VaesenRulesDebug.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenCombatComponent.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryChecks.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenVitalsComponent.h"
#include "Engine/World.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/PlayerController.h"
#include "Abilities/VaesenSkillComponent.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Engine/Engine.h"
#include "HAL/IConsoleManager.h"

#if !UE_BUILD_SHIPPING

namespace VaesenRulesDebug
{
	static TAutoConsoleVariable<int32> CVarShowStats(TEXT("Vaesen.ShowStats"), 0,
		TEXT("1: show the character's attributes, pools, pain, states and skills on screen. Development builds only."));

	static void Line(int32& Key, const FColor& Colour, const FString& Text)
	{
		// A message with a key replaces the last with that key, and 0 seconds keeps it for one frame.
		GEngine->AddOnScreenDebugMessage(Key++, 0.0f, Colour, Text);
	}
}

void VaesenRulesDebug::DrawOverlay(const AVaesenPlayerCharacter& Character)
{
	const UAbilitySystemComponent* const AbilitySystem = Character.GetAbilitySystemComponent();
	const UVaesenAttributeSet* const Attributes = Character.GetAttributes();
	if (CVarShowStats.GetValueOnGameThread() == 0 || !GEngine || !AbilitySystem || !Attributes)
	{
		return;
	}

	int32 Key = 0x5AE5E00;
	Line(Key, FColor::White, FString::Printf(TEXT("Physique %.0f  Precision %.0f  Logic %.0f  Empathy %.0f  Resolve %.0f  Sight %.0f"),
		Attributes->GetPhysique(), Attributes->GetPrecision(), Attributes->GetLogic(), Attributes->GetEmpathy(), Attributes->GetResolve(), Attributes->GetSight()));
	Line(Key, FColor::Green, FString::Printf(TEXT("Stamina %.0f / %.0f    Composure %.0f / %.0f"),
		Attributes->GetStamina(), Attributes->GetMaxStamina(), Attributes->GetComposure(), Attributes->GetMaxComposure()));
	Line(Key, FColor::Orange, FString::Printf(TEXT("Pain %.0f, tolerance %.0f, felt %.0f"),
		Attributes->GetPain(), Attributes->GetPainTolerance(), Attributes->GetEffectivePain()));

	FGameplayTagContainer Owned;
	AbilitySystem->GetOwnedGameplayTags(Owned);
	Line(Key, FColor::Yellow, FString::Printf(TEXT("Tags: %s"), Owned.IsEmpty() ? TEXT("none") : *Owned.ToStringSimple()));

	FString SkillText;
	for (const FVaesenSkillValue& Skill : Character.GetSkills()->GetSkills())
	{
		SkillText += FString::Printf(TEXT("%s%s %d"), SkillText.IsEmpty() ? TEXT("") : TEXT(", "), *Skill.Skill.ToString().RightChop(6), Skill.Value);
	}
	Line(Key, FColor::Cyan, FString::Printf(TEXT("Skills: %s"), SkillText.IsEmpty() ? TEXT("none") : *SkillText));

	const auto Of = [AbilitySystem](const FGameplayAttribute& Attribute) { return AbilitySystem->GetNumericAttribute(Attribute); };
	Line(Key, FColor::Silver, FString::Printf(TEXT("Speed x%.2f  Sway x%.2f (%.2f deg)  Reload x%.2f  Interact x%.2f  Melee x%.2f  Drain x%.2f  Noise x%.2f  FOV x%.2f"),
		Of(UVaesenConditionSet::GetMoveSpeedMultiplierAttribute()), Of(UVaesenConditionSet::GetSwayMultiplierAttribute()), Character.GetCombat()->GetSwayDegrees(),
		Of(UVaesenConditionSet::GetReloadSpeedMultiplierAttribute()), Of(UVaesenConditionSet::GetInteractionSpeedMultiplierAttribute()),
		Of(UVaesenConditionSet::GetMeleeDamageMultiplierAttribute()), Of(UVaesenConditionSet::GetStaminaDrainMultiplierAttribute()),
		Of(UVaesenConditionSet::GetNoiseMultiplierAttribute()), Of(UVaesenConditionSet::GetFieldOfViewMultiplierAttribute())));
	Line(Key, FColor::Silver, FString::Printf(TEXT("Rounds %d%s   Speed %.0f cm/s"), Character.GetCombat()->GetLoadedRounds(),
		Character.GetCombat()->IsReloading() ? TEXT(" (reloading)") : TEXT(""), Character.GetVelocity().Size2D()));

	for (const FVaesenActiveInjury& Injury : Character.GetInjuries()->GetInjuries())
	{
		Line(Key, FColor::Red, FString::Printf(TEXT("#%d %s at %s, %s%s%s, %s"), Injury.Key, *Injury.InjuryId.ToString(), *Injury.Location.ToString().RightChop(16),
			*UVaesenInjuryComponent::SeverityName(Injury.Severity), Injury.bTreated ? TEXT(", treated") : TEXT(""), Injury.bBleeding ? TEXT(", bleeding") : TEXT(""),
			Injury.bPermanent ? TEXT("permanent") : *FString::Printf(TEXT("%.1f days left"), Injury.RemainingHealMinutes / 1440.0f)));
	}
}

void VaesenRulesDebug::Run(AVaesenPlayerCharacter& Character, const FString& Command)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	if (!Character.HasAuthority() || !(GIsEditor || Rules->bAllowRulesDebugCommands))
	{
		return;
	}
	TArray<FString> Words;
	Command.ParseIntoArrayWS(Words);
	if (Words.IsEmpty())
	{
		return;
	}
	const FString Verb = Words[0].ToLower();
	const FString First = Words.IsValidIndex(1) ? Words[1] : FString();
	const float Number = FCString::Atof(*First);
	UVaesenInjuryComponent* const Injuries = Character.GetInjuries();
	UAbilitySystemComponent* const AbilitySystem = Character.GetAbilitySystemComponent();
	UE_LOG(LogVaesenRules, Log, TEXT("Rules debug on %s: %s"), *Character.GetName(), *Command);

	if (Verb == TEXT("injure"))
	{
		const FGameplayTag Where = Words.IsValidIndex(2) ? FGameplayTag::RequestGameplayTag(FName(*(TEXT("Injury.Location.") + Words[2])), false) : FGameplayTag();
		Injuries->AddInjury(FName(*First), Where);
	}
	else if (Verb == TEXT("hit"))
	{
		const FGameplayTag Source = First.Equals(TEXT("bullet"), ESearchCase::IgnoreCase) ? VaesenTags::Injury_Source_Bullet
			: First.Equals(TEXT("blunt"), ESearchCase::IgnoreCase) ? VaesenTags::Injury_Source_Blunt : VaesenTags::Injury_Source_Melee;
		UVaesenInjuryChecks::ResolveHit(&Character, Source, Words.IsValidIndex(2) ? FCString::Atof(*Words[2]) : 1.0f,
			Words.IsValidIndex(3) ? FName(*Words[3]) : NAME_None, nullptr);
	}
	else if (Verb == TEXT("fall"))
	{
		// The speed a fall from that height ends at.
		const float Gravity = FMath::Abs(Character.GetWorld()->GetGravityZ() * Character.GetCharacterMovement()->GravityScale);
		UVaesenInjuryChecks::ResolveLanding(&Character, FMath::Sqrt(2.0f * Gravity * FMath::Max(0.0f, Number)), nullptr);
	}
	else if (Verb == TEXT("hazard"))
	{
		UVaesenInjuryChecks::ResolveHazard(&Character, First.Equals(TEXT("cold"), ESearchCase::IgnoreCase) ? VaesenTags::Injury_Source_Cold : VaesenTags::Injury_Source_Fire,
			VaesenTags::Attribute_Physique, VaesenTags::Skill_Survival, Words.IsValidIndex(2) ? FCString::Atof(*Words[2]) : 60.0f, FGameplayTag());
	}
	else if (Verb == TEXT("stamina"))
	{
		AbilitySystem->SetNumericAttributeBase(UVaesenAttributeSet::GetStaminaAttribute(), Number);
	}
	else if (Verb == TEXT("composure"))
	{
		AbilitySystem->SetNumericAttributeBase(UVaesenAttributeSet::GetComposureAttribute(), Number);
	}
	else if (Verb == TEXT("frighten"))
	{
		Character.GetVitals()->Frighten(FMath::Max(1, (int32)Number), 0);
	}
	else if (Verb == TEXT("treat") || Verb == TEXT("surgery"))
	{
		TArray<int32> Keys;
		for (const FVaesenActiveInjury& Injury : Injuries->GetInjuries())
		{
			Keys.Add(Injury.Key);
		}
		for (const int32 Key : Keys)
		{
			Injuries->TreatInjury(Key, Verb == TEXT("surgery") ? EVaesenTreatment::Surgery : EVaesenTreatment::FirstAid);
		}
	}
	else if (Verb == TEXT("stopbleeding"))
	{
		Injuries->StopBleeding();
	}
	else if (Verb == TEXT("time"))
	{
		Injuries->PassTime(Number);
	}
	else if (Verb == TEXT("down"))
	{
		Injuries->GoDown();
	}
	else if (Verb == TEXT("stabilise"))
	{
		Injuries->Stabilise();
	}
	else if (Verb == TEXT("heal"))
	{
		Injuries->RestoreFromJson({});
		Injuries->Stabilise();
	}
}

namespace VaesenRulesDebug
{
	static FAutoConsoleCommandWithWorldAndArgs RulesCommand(TEXT("Vaesen.Rules"),
		TEXT("Asks the server to do something to your character: injure <id> [place], hit <melee|blunt|bullet> <damage> [bone], fall <cm>, hazard <fire|cold> <difficulty>, stamina <n>, composure <n>, frighten <1-3>, treat, surgery, stopbleeding, time <minutes>, down, stabilise, heal."),
		FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
		{
			const APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
			if (AVaesenPlayerCharacter* const Character = Player ? Cast<AVaesenPlayerCharacter>(Player->GetPawn()) : nullptr)
			{
				Character->ServerRulesDebug(FString::Join(Args, TEXT(" ")));
			}
		}));
}

#else

void VaesenRulesDebug::DrawOverlay(const AVaesenPlayerCharacter&)
{
}

void VaesenRulesDebug::Run(AVaesenPlayerCharacter&, const FString&)
{
}

#endif
