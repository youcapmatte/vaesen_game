#include "Abilities/VaesenInjuryComponent.h"

#include "AbilitySystemComponent.h"
#include "AbilitySystemGlobals.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenRuleLogSubsystem.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Net/UnrealNetwork.h"
#include "World/VaesenWorldTime.h"

namespace VaesenInjuries
{
	static FGameplayTag SeverityTag(EVaesenInjurySeverity Severity)
	{
		switch (Severity)
		{
		case EVaesenInjurySeverity::Minor:    return VaesenTags::Injury_Severity_Minor;
		case EVaesenInjurySeverity::Moderate: return VaesenTags::Injury_Severity_Moderate;
		case EVaesenInjurySeverity::Serious:  return VaesenTags::Injury_Severity_Serious;
		case EVaesenInjurySeverity::Critical: return VaesenTags::Injury_Severity_Critical;
		default:                              return VaesenTags::Injury_Severity_Permanent;
		}
	}

	/** "An arm" becomes the left or the right one; anything else stays. */
	static FGameplayTag ASide(const FGameplayTag& Location)
	{
		if (Location == VaesenTags::Injury_Location_Arm)
		{
			return FMath::RandBool() ? VaesenTags::Injury_Location_Arm_Left : VaesenTags::Injury_Location_Arm_Right;
		}
		if (Location == VaesenTags::Injury_Location_Leg)
		{
			return FMath::RandBool() ? VaesenTags::Injury_Location_Leg_Left : VaesenTags::Injury_Location_Leg_Right;
		}
		return Location;
	}
}

UVaesenInjuryComponent::UVaesenInjuryComponent()
{
	PrimaryComponentTick.bCanEverTick = true;
	PrimaryComponentTick.bStartWithTickEnabled = false;
	PrimaryComponentTick.TickInterval = 1.0f;
	SetIsReplicatedByDefault(true);
}

void UVaesenInjuryComponent::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(UVaesenInjuryComponent, Injuries);
}

void UVaesenInjuryComponent::BeginPlay()
{
	Super::BeginPlay();
	SetComponentTickEnabled(GetOwner() && GetOwner()->HasAuthority());
}

UAbilitySystemComponent* UVaesenInjuryComponent::GetAbilitySystem() const
{
	return UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(GetOwner());
}

FString UVaesenInjuryComponent::SeverityName(EVaesenInjurySeverity Severity)
{
	switch (Severity)
	{
	case EVaesenInjurySeverity::Minor:    return TEXT("Minor");
	case EVaesenInjurySeverity::Moderate: return TEXT("Moderate");
	case EVaesenInjurySeverity::Serious:  return TEXT("Serious");
	case EVaesenInjurySeverity::Critical: return TEXT("Critical");
	default:                              return TEXT("Permanent");
	}
}

const FVaesenActiveInjury* UVaesenInjuryComponent::FindInjury(int32 Key) const
{
	return Injuries.FindByPredicate([Key](const FVaesenActiveInjury& One) { return One.Key == Key; });
}

void UVaesenInjuryComponent::OnRep_Injuries()
{
	OnInjuriesChanged.Broadcast();
}

void UVaesenInjuryComponent::ApplyEffects(FVaesenActiveInjury& Injury)
{
	UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	const FVaesenInjuryDefinition* const Definition = UVaesenRulesSettings::Get()->FindInjury(Injury.InjuryId);
	if (!AbilitySystem || !Definition)
	{
		return;
	}
	RemoveEffects(Injury);

	TArray<FVaesenStatModifier> Modifiers = Definition->Modifiers;
	Modifiers.Emplace(VaesenTags::Stat_Pain, Definition->Pain);
	FGameplayTagContainer Tags = Definition->GrantedTags;
	Tags.AddTag(Definition->Type);
	Tags.AddTag(Injury.Location);
	Tags.AddTag(VaesenInjuries::SeverityTag(Injury.Severity));

	Injury.Effect = VaesenConditions::Apply(*AbilitySystem, Modifiers, Tags, 0.0f, Definition->EffectClass.LoadSynchronous());
	if (Injury.bBleeding)
	{
		Injury.Bleeding = VaesenConditions::ApplyBleeding(*AbilitySystem, Definition->BleedPerSecond);
	}
	for (const FGameplayTag& Cue : Definition->Cues)
	{
		AbilitySystem->AddGameplayCue(Cue);
	}
}

void UVaesenInjuryComponent::RemoveEffects(FVaesenActiveInjury& Injury)
{
	UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	if (!AbilitySystem)
	{
		return;
	}
	const bool bHadEffect = Injury.Effect.IsValid();
	VaesenConditions::Remove(*AbilitySystem, Injury.Effect);
	VaesenConditions::Remove(*AbilitySystem, Injury.Bleeding);
	if (const FVaesenInjuryDefinition* const Definition = bHadEffect ? UVaesenRulesSettings::Get()->FindInjury(Injury.InjuryId) : nullptr)
	{
		for (const FGameplayTag& Cue : Definition->Cues)
		{
			AbilitySystem->RemoveGameplayCue(Cue);
		}
	}
}

int32 UVaesenInjuryComponent::AddInjury(FName InjuryId, FGameplayTag Location)
{
	const FVaesenInjuryDefinition* const Definition = UVaesenRulesSettings::Get()->FindInjury(InjuryId);
	if (!Definition || !GetOwner() || !GetOwner()->HasAuthority())
	{
		return 0;
	}

	// Somewhere the injury can be: where it was asked for, else one of its own places.
	if (!Location.IsValid() || !Definition->AllowsLocation(Location))
	{
		TArray<FGameplayTag> Places;
		Definition->AllowedLocations.GetGameplayTagArray(Places);
		Location = Places.IsEmpty() ? VaesenTags::Injury_Location_Torso : Places[FMath::RandHelper(Places.Num())];
	}
	Location = VaesenInjuries::ASide(Location);

	FVaesenActiveInjury& Injury = Injuries.AddDefaulted_GetRef();
	Injury.Key = NextKey++;
	Injury.InjuryId = InjuryId;
	Injury.Location = Location;
	Injury.Severity = Definition->Severity;
	Injury.bPermanent = Definition->Severity == EVaesenInjurySeverity::Permanent || Definition->HealMinutes <= 0.0f;
	Injury.RemainingHealMinutes = Definition->HealMinutes;
	Injury.WorsensInMinutes = Definition->WorsensInto.IsNone() ? 0.0f : Definition->WorsensAfterMinutes;
	Injury.bBleeding = Definition->BleedPerSecond > 0.0f;
	Injury.AppliedAtMysteryId = GetWorld() ? GetWorld()->GetMapName() : FString();
	const int32 Key = Injury.Key;
	ApplyEffects(Injury);

	if (UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem())
	{
		AbilitySystem->ExecuteGameplayCue(VaesenTags::Cue_Injured);
	}
	UE_LOG(LogVaesenRules, Log, TEXT("Injury %s (%s) at %s on %s"), *InjuryId.ToString(), *SeverityName(Definition->Severity), *Location.ToString(), *GetOwner()->GetName());

	UVaesenRuleLogSubsystem::RecordInjury(GetOwner(), InjuryId, Location.ToString(), SeverityName(Definition->Severity));

	if (Definition->Severity == EVaesenInjurySeverity::Critical)
	{
		GoDown();
	}
	OnInjuriesChanged.Broadcast();
	return Key;
}

void UVaesenInjuryComponent::RemoveInjury(int32 Key)
{
	const int32 Index = Injuries.IndexOfByPredicate([Key](const FVaesenActiveInjury& One) { return One.Key == Key; });
	if (Index != INDEX_NONE)
	{
		RemoveEffects(Injuries[Index]);
		Injuries.RemoveAt(Index);
		OnInjuriesChanged.Broadcast();
	}
}

int32 UVaesenInjuryComponent::StopBleeding(int32 Key)
{
	UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	int32 Stopped = 0;
	for (FVaesenActiveInjury& Injury : Injuries)
	{
		if (Injury.bBleeding && (Key == 0 || Injury.Key == Key) && AbilitySystem)
		{
			VaesenConditions::Remove(*AbilitySystem, Injury.Bleeding);
			Injury.bBleeding = false;
			++Stopped;
		}
	}
	if (Stopped > 0)
	{
		OnInjuriesChanged.Broadcast();
	}
	return Stopped;
}

void UVaesenInjuryComponent::ChangeInto(FVaesenActiveInjury& Injury, FName NewId, bool bTreated)
{
	const FVaesenInjuryDefinition* const Definition = UVaesenRulesSettings::Get()->FindInjury(NewId);
	if (!Definition)
	{
		return;
	}
	RemoveEffects(Injury);
	Injury.InjuryId = NewId;
	Injury.Severity = Definition->Severity;
	Injury.bTreated = bTreated;
	Injury.bPermanent = Definition->Severity == EVaesenInjurySeverity::Permanent || Definition->HealMinutes <= 0.0f;
	Injury.RemainingHealMinutes = Definition->HealMinutes;
	Injury.WorsensInMinutes = bTreated || Definition->WorsensInto.IsNone() ? 0.0f : Definition->WorsensAfterMinutes;
	// A treated wound is closed; one that got worse bleeds if the worse kind does.
	Injury.bBleeding = !bTreated && Definition->BleedPerSecond > 0.0f;
	if (!Definition->AllowsLocation(Injury.Location))
	{
		TArray<FGameplayTag> Places;
		Definition->AllowedLocations.GetGameplayTagArray(Places);
		Injury.Location = VaesenInjuries::ASide(Places.IsEmpty() ? VaesenTags::Injury_Location_Torso : Places[0]);
	}
	ApplyEffects(Injury);
}

bool UVaesenInjuryComponent::TreatInjury(int32 Key, EVaesenTreatment Treatment)
{
	FVaesenActiveInjury* const Injury = Injuries.FindByPredicate([Key](const FVaesenActiveInjury& One) { return One.Key == Key; });
	const FVaesenInjuryDefinition* const Definition = Injury ? UVaesenRulesSettings::Get()->FindInjury(Injury->InjuryId) : nullptr;
	if (!Definition || Injury->bTreated || (uint8)Treatment < (uint8)Definition->RequiredTreatment)
	{
		return false;
	}
	if (!Definition->DowngradeOnTreatment.IsNone() && UVaesenRulesSettings::Get()->FindInjury(Definition->DowngradeOnTreatment))
	{
		ChangeInto(*Injury, Definition->DowngradeOnTreatment, true);
	}
	else
	{
		Injury->bTreated = true;
		Injury->WorsensInMinutes = 0.0f;
		if (UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem())
		{
			VaesenConditions::Remove(*AbilitySystem, Injury->Bleeding);
		}
		Injury->bBleeding = false;
	}
	OnInjuriesChanged.Broadcast();
	return true;
}

void UVaesenInjuryComponent::WorsenInjury(int32 Key)
{
	FVaesenActiveInjury* const Injury = Injuries.FindByPredicate([Key](const FVaesenActiveInjury& One) { return One.Key == Key; });
	const FVaesenInjuryDefinition* const Definition = Injury ? UVaesenRulesSettings::Get()->FindInjury(Injury->InjuryId) : nullptr;
	if (Definition && !Definition->WorsensInto.IsNone())
	{
		ChangeInto(*Injury, Definition->WorsensInto, false);
		OnInjuriesChanged.Broadcast();
	}
}

bool UVaesenInjuryComponent::IsDowned() const
{
	const UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	return AbilitySystem && AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Downed);
}

void UVaesenInjuryComponent::GoDown()
{
	UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	if (AbilitySystem && GetOwner()->HasAuthority() && !IsDowned())
	{
		Downed = VaesenConditions::Apply(*AbilitySystem, {}, FGameplayTagContainer(VaesenTags::State_Downed));
		DownedSince = GetWorld()->GetTimeSeconds();
		UE_LOG(LogVaesenRules, Log, TEXT("%s is down"), *GetOwner()->GetName());
	}
}

void UVaesenInjuryComponent::Stabilise()
{
	if (UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem())
	{
		VaesenConditions::Remove(*AbilitySystem, Downed);
	}
}

void UVaesenInjuryComponent::PassTime(float Minutes)
{
	if (Minutes <= 0.0f)
	{
		return;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	bool bChanged = false;
	for (int32 Index = Injuries.Num() - 1; Index >= 0; --Index)
	{
		FVaesenActiveInjury& Injury = Injuries[Index];
		if (!Injury.bTreated && Injury.WorsensInMinutes > 0.0f)
		{
			Injury.WorsensInMinutes -= Minutes;
			if (Injury.WorsensInMinutes <= 0.0f)
			{
				const FVaesenInjuryDefinition* const Definition = Rules->FindInjury(Injury.InjuryId);
				if (Definition && !Definition->WorsensInto.IsNone())
				{
					ChangeInto(Injury, Definition->WorsensInto, false);
					bChanged = true;
					continue;
				}
			}
		}
		if (!Injury.bPermanent)
		{
			Injury.RemainingHealMinutes -= Minutes * (Injury.bTreated ? Rules->TreatedHealRate : 1.0f);
			if (Injury.RemainingHealMinutes <= 0.0f)
			{
				RemoveEffects(Injury);
				Injuries.RemoveAt(Index);
				bChanged = true;
			}
		}
	}
	if (bChanged)
	{
		OnInjuriesChanged.Broadcast();
	}
}

void UVaesenInjuryComponent::TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction)
{
	Super::TickComponent(DeltaTime, TickType, ThisTickFunction);
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	UAbilitySystemComponent* const AbilitySystem = GetAbilitySystem();
	if (!AbilitySystem)
	{
		return;
	}

	if (!Injuries.IsEmpty())
	{
		// In-world time: the world's clock where there is one, and it runs.
		const AVaesenWorldTime* const Clock = AVaesenWorldTime::Get(GetWorld());
		float Rate = Rules->MinutesPerSecondWithoutClock;
		if (Clock)
		{
			Rate = Clock->IsRealTime() ? Rules->MinutesPerSecondInRealTime : (Clock->IsRunning() ? Clock->GetRate() : 0.0f);
		}
		PassTime(Rate * DeltaTime);
	}

	// Bled dry: down.
	if (!IsDowned() && AbilitySystem->HasMatchingGameplayTag(VaesenTags::State_Bleeding)
		&& AbilitySystem->GetNumericAttribute(UVaesenAttributeSet::GetStaminaAttribute()) <= 0.0f
		&& AbilitySystem->GetNumericAttribute(UVaesenAttributeSet::GetMaxStaminaAttribute()) > 0.0f)
	{
		GoDown();
	}

	if (IsDowned() && Downed.IsValid() && Rules->DownedSeconds > 0.0f && GetWorld()->GetTimeSeconds() - DownedSince >= Rules->DownedSeconds)
	{
		// Once: whoever is bound decides what becomes of the character.
		DownedSince = TNumericLimits<float>::Max();
		UE_LOG(LogVaesenRules, Log, TEXT("%s was not stabilised in time"), *GetOwner()->GetName());
		OnNotStabilised.Broadcast();
	}
}

TArray<TSharedPtr<FJsonValue>> UVaesenInjuryComponent::ToJson() const
{
	TArray<TSharedPtr<FJsonValue>> Saved;
	for (const FVaesenActiveInjury& Injury : Injuries)
	{
		const TSharedRef<FJsonObject> One = MakeShared<FJsonObject>();
		One->SetStringField(TEXT("injuryDefinitionId"), Injury.InjuryId.ToString());
		One->SetStringField(TEXT("location"), Injury.Location.ToString());
		One->SetStringField(TEXT("severity"), SeverityName(Injury.Severity));
		One->SetBoolField(TEXT("treated"), Injury.bTreated);
		One->SetBoolField(TEXT("bleeding"), Injury.bBleeding);
		One->SetNumberField(TEXT("remainingHealTime"), FMath::Max(0.0f, Injury.RemainingHealMinutes));
		One->SetNumberField(TEXT("worsensIn"), FMath::Max(0.0f, Injury.WorsensInMinutes));
		One->SetBoolField(TEXT("permanent"), Injury.bPermanent);
		One->SetStringField(TEXT("appliedAtMysteryId"), Injury.AppliedAtMysteryId);
		Saved.Add(MakeShared<FJsonValueObject>(One));
	}
	return Saved;
}

void UVaesenInjuryComponent::RestoreFromJson(const TArray<TSharedPtr<FJsonValue>>& Saved)
{
	if (!GetOwner() || !GetOwner()->HasAuthority())
	{
		return;
	}
	for (FVaesenActiveInjury& Injury : Injuries)
	{
		RemoveEffects(Injury);
	}
	Injuries.Reset();

	for (const TSharedPtr<FJsonValue>& Value : Saved)
	{
		const TSharedPtr<FJsonObject>* One = nullptr;
		FString Id;
		if (!Value.IsValid() || !Value->TryGetObject(One) || !(*One)->TryGetStringField(TEXT("injuryDefinitionId"), Id))
		{
			continue;
		}
		const FVaesenInjuryDefinition* const Definition = UVaesenRulesSettings::Get()->FindInjury(FName(*Id));
		if (!Definition)
		{
			UE_LOG(LogVaesenRules, Warning, TEXT("The record of %s has an injury this build does not know: %s"), *GetOwner()->GetName(), *Id);
			continue;
		}
		FVaesenActiveInjury& Injury = Injuries.AddDefaulted_GetRef();
		Injury.Key = NextKey++;
		Injury.InjuryId = Definition->Id;
		Injury.Severity = Definition->Severity;
		FString Where;
		(*One)->TryGetStringField(TEXT("location"), Where);
		Injury.Location = FGameplayTag::RequestGameplayTag(FName(*Where), false);
		if (!Injury.Location.IsValid())
		{
			Injury.Location = VaesenTags::Injury_Location_Torso;
		}
		(*One)->TryGetBoolField(TEXT("treated"), Injury.bTreated);
		(*One)->TryGetBoolField(TEXT("bleeding"), Injury.bBleeding);
		(*One)->TryGetBoolField(TEXT("permanent"), Injury.bPermanent);
		double Number = 0.0;
		Injury.RemainingHealMinutes = (*One)->TryGetNumberField(TEXT("remainingHealTime"), Number) ? (float)Number : Definition->HealMinutes;
		Injury.WorsensInMinutes = (*One)->TryGetNumberField(TEXT("worsensIn"), Number) ? (float)Number : 0.0f;
		(*One)->TryGetStringField(TEXT("appliedAtMysteryId"), Injury.AppliedAtMysteryId);
		ApplyEffects(Injury);
	}
	OnInjuriesChanged.Broadcast();
}
