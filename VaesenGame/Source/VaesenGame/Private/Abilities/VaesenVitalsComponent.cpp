#include "Abilities/VaesenVitalsComponent.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenSkillComponent.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Characters/VaesenCharacterMovementComponent.h"

UVaesenVitalsComponent::UVaesenVitalsComponent()
{
	PrimaryComponentTick.bCanEverTick = true;
	PrimaryComponentTick.bStartWithTickEnabled = false;
	// Pools move slowly: four times a second is plenty, on any number of characters.
	PrimaryComponentTick.TickInterval = 0.25f;
}

void UVaesenVitalsComponent::BeginPlay()
{
	Super::BeginPlay();
	Character = Cast<AVaesenBaseCharacter>(GetOwner());
	if (Character && Character->HasAuthority())
	{
		AbilitySystem = Character->GetAbilitySystemComponent();
		Attributes = Character->GetAttributes();
		SetComponentTickEnabled(AbilitySystem && Attributes);
	}
}

void UVaesenVitalsComponent::SetState(const FGameplayTag& State, bool bOn, TConstArrayView<FVaesenStatModifier> Modifiers)
{
	FActiveGameplayEffectHandle& Handle = States.FindOrAdd(State);
	// A timed state ends by itself: its handle then names nothing.
	const bool bIsOn = Handle.IsValid() && AbilitySystem->GetActiveGameplayEffect(Handle) != nullptr;
	if (bOn && !bIsOn)
	{
		Handle = VaesenConditions::Apply(*AbilitySystem, Modifiers, FGameplayTagContainer(State));
	}
	else if (!bOn && bIsOn)
	{
		VaesenConditions::Remove(*AbilitySystem, Handle);
	}
}

void UVaesenVitalsComponent::StartTimedState(const FGameplayTag& State, float Seconds)
{
	if (Seconds > 0.0f && !AbilitySystem->HasMatchingGameplayTag(State))
	{
		VaesenConditions::Apply(*AbilitySystem, {}, FGameplayTagContainer(State), Seconds);
	}
}

void UVaesenVitalsComponent::TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction)
{
	Super::TickComponent(DeltaTime, TickType, ThisTickFunction);
	if (!AbilitySystem || !Attributes)
	{
		return;
	}
	TickStamina(DeltaTime);
	TickComposure(DeltaTime);
	TickPain(DeltaTime);
}

float UVaesenVitalsComponent::SpendStamina(float Amount)
{
	if (!AbilitySystem || !Attributes || Amount <= 0.0f)
	{
		return 0.0f;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UVaesenSkillComponent* const Skills = Character->FindComponentByClass<UVaesenSkillComponent>();
	const float Endurance = Skills ? Skills->GetSkill(VaesenTags::Skill_Endurance) / 100.0f : 0.0f;
	const float Drain = AbilitySystem->GetNumericAttribute(UVaesenConditionSet::GetStaminaDrainMultiplierAttribute());
	const float Taken = FMath::Min(Attributes->GetStamina(), Amount * Drain * (1.0f - Rules->EnduranceDrainReduction * Endurance));
	AbilitySystem->ApplyModToAttribute(UVaesenAttributeSet::GetStaminaAttribute(), EGameplayModOp::Additive, -Taken);
	StaminaRestsUntil = GetWorld()->GetTimeSeconds() + Rules->StaminaRegenDelay;
	return Taken;
}

void UVaesenVitalsComponent::LoseComposure(float Amount)
{
	if (AbilitySystem && Attributes && Amount > 0.0f)
	{
		AbilitySystem->ApplyModToAttribute(UVaesenAttributeSet::GetComposureAttribute(), EGameplayModOp::Additive, -FMath::Min(Attributes->GetComposure(), Amount));
	}
}

void UVaesenVitalsComponent::TickStamina(float DeltaTime)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(Character->GetCharacterMovement());
	const float Now = GetWorld()->GetTimeSeconds();

	if (Movement && Movement->IsSprinting() && Movement->IsMovingOnGround() && !Movement->Velocity.IsNearlyZero(10.0))
	{
		SpendStamina(Rules->SprintStaminaPerSecond * DeltaTime);
	}
	else if (Now >= StaminaRestsUntil && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Bleeding) && Attributes->GetStamina() < Attributes->GetMaxStamina())
	{
		AbilitySystem->ApplyModToAttribute(UVaesenAttributeSet::GetStaminaAttribute(), EGameplayModOp::Additive,
			FMath::Min(Rules->StaminaRegenPerSecond * DeltaTime, Attributes->GetMaxStamina() - Attributes->GetStamina()));
	}

	const float Share = Attributes->GetMaxStamina() > 0.0f ? Attributes->GetStamina() / Attributes->GetMaxStamina() : 1.0f;
	SetState(VaesenTags::State_Winded, Share < Rules->WindedBelow, Rules->WindedModifiers);
	SetState(VaesenTags::State_Exhausted, Share < Rules->ExhaustedBelow, Rules->ExhaustedModifiers);

	// Nothing left: down on a knee for a moment. Breath starts coming back halfway through, so the character gets up
	// with a little (unless it bleeds: then it goes down, UVaesenInjuryComponent).
	if (Attributes->GetStamina() <= 0.0f && Attributes->GetMaxStamina() > 0.0f && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Collapsed))
	{
		StartTimedState(VaesenTags::State_Collapsed, Rules->CollapseSeconds);
		AbilitySystem->ExecuteGameplayCue(VaesenTags::Cue_Collapse);
		StaminaRestsUntil = Now + Rules->CollapseSeconds * 0.5f;
	}
}

void UVaesenVitalsComponent::TickComposure(float DeltaTime)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();

	if (AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_InPain_Medium))
	{
		LoseComposure(Rules->PainComposurePerSecond * DeltaTime);
	}
	else if (Attributes->GetComposure() < Attributes->GetMaxComposure() && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Broken))
	{
		AbilitySystem->ApplyModToAttribute(UVaesenAttributeSet::GetComposureAttribute(), EGameplayModOp::Additive,
			FMath::Min(Rules->ComposureRegenPerSecond * DeltaTime, Attributes->GetMaxComposure() - Attributes->GetComposure()));
	}

	const float Share = Attributes->GetMaxComposure() > 0.0f ? Attributes->GetComposure() / Attributes->GetMaxComposure() : 1.0f;
	SetState(VaesenTags::State_Uneasy, Share < Rules->UneasyBelow, Rules->UneasyModifiers);
	SetState(VaesenTags::State_Terrified, Share < Rules->TerrifiedBelow, Rules->TerrifiedModifiers);

	// The nerve breaks: frozen for a moment, then back with a little of it.
	if (Attributes->GetComposure() <= 0.0f && Attributes->GetMaxComposure() > 0.0f && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Broken))
	{
		StartTimedState(VaesenTags::State_Broken, Rules->BrokenSeconds);
		AbilitySystem->SetNumericAttributeBase(UVaesenAttributeSet::GetComposureAttribute(), Attributes->GetMaxComposure() * Rules->BrokenRecoverShare);
	}
}

void UVaesenVitalsComponent::TickPain(float DeltaTime)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const float Felt = Attributes->GetEffectivePain();
	const float Now = GetWorld()->GetTimeSeconds();

	// One level at a time: each has all its own modifiers.
	const bool bHigh = Felt >= Rules->PainHigh;
	const bool bMedium = !bHigh && Felt >= Rules->PainMedium;
	const bool bLow = !bHigh && !bMedium && Felt >= Rules->PainLow;
	SetState(VaesenTags::State_InPain, bLow, Rules->PainLowModifiers);
	SetState(VaesenTags::State_InPain_Medium, bMedium, Rules->PainMediumModifiers);
	SetState(VaesenTags::State_InPain_High, bHigh, Rules->PainHighModifiers);

	if (!bMedium && !bHigh)
	{
		NextGroanAt = 0.0f;
		NextBlackoutCheckAt = 0.0f;
		return;
	}

	// A groan nobody chose to make: heard by those who listen for the character.
	if (NextGroanAt <= 0.0f)
	{
		NextGroanAt = Now + FMath::FRandRange(Rules->GroanEveryMin, FMath::Max(Rules->GroanEveryMin, Rules->GroanEveryMax));
	}
	else if (Now >= NextGroanAt && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Unconscious))
	{
		AbilitySystem->ExecuteGameplayCue(VaesenTags::Cue_Groan);
		Character->MakeNoise(Rules->GroanLoudness, Character, Character->GetActorLocation());
		NextGroanAt = 0.0f;
	}

	if (!bHigh || AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Unconscious))
	{
		NextBlackoutCheckAt = 0.0f;
	}
	else if (NextBlackoutCheckAt <= 0.0f)
	{
		NextBlackoutCheckAt = Now + Rules->BlackoutCheckEvery;
	}
	else if (Now >= NextBlackoutCheckAt)
	{
		NextBlackoutCheckAt = Now + Rules->BlackoutCheckEvery;
		if (!UVaesenCheckLibrary::PerformCheck(Character, VaesenTags::Attribute_Resolve, VaesenTags::Skill_Nerve, Rules->BlackoutDifficulty, 0.0f, VaesenTags::Check_Blackout).bSuccess)
		{
			StartTimedState(VaesenTags::State_Unconscious, Rules->UnconsciousSeconds);
			AbilitySystem->ExecuteGameplayCue(VaesenTags::Cue_Blackout);
		}
	}
}

bool UVaesenVitalsComponent::CanDoDelicateTask()
{
	if (!AbilitySystem)
	{
		return true;
	}
	const FGameplayTagContainer Unable = FGameplayTagContainer::CreateFromArray(TArray<FGameplayTag>{ VaesenTags::State_Unconscious, VaesenTags::State_Downed, VaesenTags::State_Collapsed, VaesenTags::State_Broken });
	if (AbilitySystem->HasAnyMatchingGameplayTags(Unable))
	{
		return false;
	}
	if (!AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_InPain_Medium) && !AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_InPain_High))
	{
		return true;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const float Penalty = AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Terrified) ? -Rules->TerrifiedConcentrationPenalty : 0.0f;
	return UVaesenCheckLibrary::PerformCheck(Character, VaesenTags::Attribute_Resolve, VaesenTags::Skill_Concentration, Rules->ConcentrationDifficulty, Penalty, VaesenTags::Check_Concentration).bSuccess;
}

bool UVaesenVitalsComponent::Frighten(int32 Fear, int32 Companions)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	if (!AbilitySystem || Rules->FearDifficulty.IsEmpty() || Rules->FearComposureLoss.IsEmpty())
	{
		return true;
	}
	const float Difficulty = Rules->FearDifficulty[FMath::Clamp(Fear - 1, 0, Rules->FearDifficulty.Num() - 1)];
	const float Loss = Rules->FearComposureLoss[FMath::Clamp(Fear - 1, 0, Rules->FearComposureLoss.Num() - 1)];
	const float Ease = Rules->FearCompanionEase * FMath::Clamp(Companions, 0, 3);
	const bool bHeld = UVaesenCheckLibrary::PerformCheck(Character, VaesenTags::Attribute_Resolve, VaesenTags::Skill_Nerve, Difficulty - Ease, 0.0f, VaesenTags::Check_Fear).bSuccess;
	LoseComposure(bHeld ? Loss * Rules->FearHeldShare : Loss);
	return bHeld;
}
