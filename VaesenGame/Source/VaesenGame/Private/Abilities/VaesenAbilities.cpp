#include "Abilities/VaesenAbilities.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenVitalsComponent.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Engine/World.h"
#include "TimerManager.h"

namespace VaesenAbilities
{
	static bool CannotAct(const UAbilitySystemComponent& AbilitySystem)
	{
		static const FGameplayTagContainer Unable = FGameplayTagContainer::CreateFromArray(TArray<FGameplayTag>{
			VaesenTags::State_Unconscious, VaesenTags::State_Downed, VaesenTags::State_Collapsed, VaesenTags::State_Broken });
		return AbilitySystem.HasAnyMatchingGameplayTags(Unable);
	}
}

UVaesenTreatAbility::UVaesenTreatAbility()
{
	InstancingPolicy = EGameplayAbilityInstancingPolicy::InstancedPerActor;
	NetExecutionPolicy = EGameplayAbilityNetExecutionPolicy::ServerOnly;
}

void UVaesenTreatAbility::ListenForTrigger()
{
	FAbilityTriggerData& Data = AbilityTriggers.AddDefaulted_GetRef();
	Data.TriggerTag = Trigger;
	Data.TriggerSource = EGameplayAbilityTriggerSource::GameplayEvent;
}

UVaesenFirstAidAbility::UVaesenFirstAidAbility()
{
	Treatment = EVaesenTreatment::FirstAid;
	Skill = VaesenTags::Skill_FirstAid;
	CheckType = VaesenTags::Check_FirstAid;
	Trigger = VaesenTags::Ability_FirstAid;
	ListenForTrigger();
}

UVaesenSurgeryAbility::UVaesenSurgeryAbility()
{
	Treatment = EVaesenTreatment::Surgery;
	Skill = VaesenTags::Skill_Surgery;
	CheckType = VaesenTags::Check_Surgery;
	Trigger = VaesenTags::Ability_Surgery;
	ListenForTrigger();
}

bool UVaesenTreatAbility::CanGoOn() const
{
	const AVaesenBaseCharacter* const Treater = Cast<AVaesenBaseCharacter>(GetAvatarActorFromActorInfo());
	const AVaesenBaseCharacter* const Target = Patient.Get();
	return Treater && Target && !VaesenAbilities::CannotAct(*Treater->GetAbilitySystemComponent())
		&& FVector::DistSquared(Treater->GetActorLocation(), Target->GetActorLocation()) <= FMath::Square(UVaesenRulesSettings::Get()->TreatRange);
}

void UVaesenTreatAbility::ActivateAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
	const FGameplayAbilityActivationInfo ActivationInfo, const FGameplayEventData* TriggerEventData)
{
	AVaesenBaseCharacter* const Treater = Cast<AVaesenBaseCharacter>(ActorInfo->AvatarActor.Get());
	Patient = TriggerEventData ? const_cast<AVaesenBaseCharacter*>(Cast<AVaesenBaseCharacter>(TriggerEventData->Target.Get())) : nullptr;
	InjuryKey = TriggerEventData ? FMath::RoundToInt32(TriggerEventData->EventMagnitude) : 0;

	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UVaesenInjuryComponent* const Injuries = Patient.IsValid() ? Patient->GetInjuries() : nullptr;
	const FVaesenActiveInjury* const Injury = Injuries ? Injuries->FindInjury(InjuryKey) : nullptr;
	const FVaesenInjuryDefinition* const Definition = Injury ? Rules->FindInjury(Injury->InjuryId) : nullptr;

	// Something to do: an untreated injury this treatment is enough for, or (first aid) a downed patient to stabilise.
	const bool bTreats = Definition && !Injury->bTreated && Definition->RequiredTreatment != EVaesenTreatment::None && (uint8)Treatment >= (uint8)Definition->RequiredTreatment;
	const bool bStabilises = InjuryKey == 0 && Treatment == EVaesenTreatment::FirstAid && Injuries && Injuries->IsDowned() && Patient.Get() != Treater;
	const bool bOnSelf = Patient.Get() == Treater;
	if (!Treater || !Treater->HasAuthority() || !(bTreats || bStabilises) || !CanGoOn() || (Treatment == EVaesenTreatment::Surgery && bOnSelf)
		|| !CommitAbility(Handle, ActorInfo, ActivationInfo))
	{
		EndAbility(Handle, ActorInfo, ActivationInfo, true, true);
		return;
	}
	// A steady hand is needed for the knife.
	if (Treatment == EVaesenTreatment::Surgery && Treater->GetVitals() && !Treater->GetVitals()->CanDoDelicateTask())
	{
		EndAbility(Handle, ActorInfo, ActivationInfo, true, true);
		return;
	}

	const float Speed = FMath::Max(0.05f, Treater->GetAbilitySystemComponent()->GetNumericAttribute(UVaesenConditionSet::GetInteractionSpeedMultiplierAttribute()));
	const float Seconds = (Treatment == EVaesenTreatment::Surgery ? Rules->SurgerySeconds : Rules->FirstAidSeconds) / Speed;
	GetWorld()->GetTimerManager().SetTimer(Timer, this, &UVaesenTreatAbility::Finish, FMath::Max(0.1f, Seconds), false);
}

void UVaesenTreatAbility::Finish()
{
	AVaesenBaseCharacter* const Treater = Cast<AVaesenBaseCharacter>(GetAvatarActorFromActorInfo());
	UVaesenInjuryComponent* const Injuries = Patient.IsValid() ? Patient->GetInjuries() : nullptr;
	if (Treater && Injuries && CanGoOn())
	{
		const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
		const FVaesenActiveInjury* const Injury = Injuries->FindInjury(InjuryKey);
		const int32 Level = Injury ? (int32)Injury->Severity : (int32)EVaesenInjurySeverity::Serious;
		const float Difficulty = Rules->TreatmentDifficulty.IsEmpty() ? 60.0f : Rules->TreatmentDifficulty[FMath::Clamp(Level, 0, Rules->TreatmentDifficulty.Num() - 1)];
		const FVaesenCheckResult Check = UVaesenCheckLibrary::PerformCheck(Treater, FGameplayTag(), Skill, Difficulty, 0.0f, CheckType);
		if (Check.bSuccess)
		{
			if (Injury)
			{
				Injuries->TreatInjury(InjuryKey, Treatment);
			}
			// Hands on the wound: whoever is down is no longer dying of it.
			Injuries->Stabilise();
		}
		else if (Check.Tier == EVaesenCheckTier::CriticalFail && Injury)
		{
			Injuries->WorsenInjury(InjuryKey);
		}
	}
	EndAbility(CurrentSpecHandle, CurrentActorInfo, CurrentActivationInfo, true, false);
}

void UVaesenTreatAbility::EndAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
	const FGameplayAbilityActivationInfo ActivationInfo, bool bReplicateEndAbility, bool bWasCancelled)
{
	if (const UWorld* const World = GetWorld())
	{
		World->GetTimerManager().ClearTimer(Timer);
	}
	Patient.Reset();
	Super::EndAbility(Handle, ActorInfo, ActivationInfo, bReplicateEndAbility, bWasCancelled);
}

UVaesenFocusAbility::UVaesenFocusAbility()
{
	InstancingPolicy = EGameplayAbilityInstancingPolicy::InstancedPerActor;
	NetExecutionPolicy = EGameplayAbilityNetExecutionPolicy::ServerOnly;
	FAbilityTriggerData& Data = AbilityTriggers.AddDefaulted_GetRef();
	Data.TriggerTag = VaesenTags::Ability_Focus;
	Data.TriggerSource = EGameplayAbilityTriggerSource::GameplayEvent;
	// CancelAbilities finds it by this.
	FGameplayTagContainer Tags;
	Tags.AddTag(VaesenTags::Ability_Focus);
	SetAssetTags(Tags);
}

void UVaesenFocusAbility::ActivateAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
	const FGameplayAbilityActivationInfo ActivationInfo, const FGameplayEventData* TriggerEventData)
{
	AVaesenBaseCharacter* const Character = Cast<AVaesenBaseCharacter>(ActorInfo->AvatarActor.Get());
	UAbilitySystemComponent* const AbilitySystem = ActorInfo->AbilitySystemComponent.Get();
	if (!Character || !AbilitySystem || !Character->HasAuthority() || AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Terrified)
		|| !Character->GetVitals() || !Character->GetVitals()->CanDoDelicateTask() || !CommitAbility(Handle, ActorInfo, ActivationInfo))
	{
		EndAbility(Handle, ActorInfo, ActivationInfo, true, true);
		return;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	Focused = VaesenConditions::Apply(*AbilitySystem, Rules->FocusModifiers, FGameplayTagContainer(VaesenTags::State_Focused));
	GetWorld()->GetTimerManager().SetTimer(Timer, this, &UVaesenFocusAbility::Drain, 0.5f, true);
}

void UVaesenFocusAbility::Drain()
{
	AVaesenBaseCharacter* const Character = Cast<AVaesenBaseCharacter>(GetAvatarActorFromActorInfo());
	const UAbilitySystemComponent* const AbilitySystem = GetAbilitySystemComponentFromActorInfo();
	if (Character && AbilitySystem && Character->GetVitals())
	{
		Character->GetVitals()->LoseComposure(UVaesenRulesSettings::Get()->FocusComposurePerSecond * 0.5f);
	}
	if (!Character || !AbilitySystem || AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Terrified) || VaesenAbilities::CannotAct(*AbilitySystem))
	{
		EndAbility(CurrentSpecHandle, CurrentActorInfo, CurrentActivationInfo, true, false);
	}
}

void UVaesenFocusAbility::EndAbility(const FGameplayAbilitySpecHandle Handle, const FGameplayAbilityActorInfo* ActorInfo,
	const FGameplayAbilityActivationInfo ActivationInfo, bool bReplicateEndAbility, bool bWasCancelled)
{
	if (const UWorld* const World = GetWorld())
	{
		World->GetTimerManager().ClearTimer(Timer);
	}
	if (UAbilitySystemComponent* const AbilitySystem = ActorInfo ? ActorInfo->AbilitySystemComponent.Get() : nullptr)
	{
		VaesenConditions::Remove(*AbilitySystem, Focused);
	}
	Super::EndAbility(Handle, ActorInfo, ActivationInfo, bReplicateEndAbility, bWasCancelled);
}
