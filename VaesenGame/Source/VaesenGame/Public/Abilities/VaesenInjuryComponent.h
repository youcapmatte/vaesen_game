#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "Dom/JsonObject.h"
#include "Abilities/VaesenInjuryTypes.h"
#include "VaesenInjuryComponent.generated.h"

class UAbilitySystemComponent;

DECLARE_MULTICAST_DELEGATE(FVaesenInjuriesChanged);

/**
 * The injuries a character has (Docs/Stats-And-Injuries.md). Each is one condition effect on the character (its
 * modifiers, its pain, its type, location, severity and block tags) and, while it bleeds, a bleeding effect beside it.
 * The server keeps them; the list replicates to everyone so it can be shown (a limp, the debug overlay).
 *
 *   Healing    counts down in in-world time (the world's clock), twice as fast once treated. A permanent one never does.
 *   Worsening  an untreated one that can worsen becomes the worse injury when its time is up.
 *   Treatment  stops the bleeding, marks it treated, and turns it into its milder form where it has one.
 *   Downed     a critical injury, or Stamina at 0 while bleeding, puts the character down (State.Downed): crawling,
 *              nothing else. Another's first aid stabilises. Nobody in time: OnNotStabilised, which by default takes
 *              the character out of the mystery; it does not die.
 *
 * Its record form (ToJson) is what the API keeps on the investigator between mysteries.
 */
UCLASS(ClassGroup = (Vaesen))
class VAESENGAME_API UVaesenInjuryComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	UVaesenInjuryComponent();

	virtual void BeginPlay() override;
	virtual void TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	const TArray<FVaesenActiveInjury>& GetInjuries() const { return Injuries; }

	const FVaesenActiveInjury* FindInjury(int32 Key) const;

	/**
	 * Server: gives the character the injury at Location (one of its allowed places; a side is picked for "an arm").
	 * Returns its key, or 0 if there is no such injury. A critical one puts the character down.
	 */
	int32 AddInjury(FName InjuryId, FGameplayTag Location);

	/** Server: the injury is gone. */
	void RemoveInjury(int32 Key);

	/** Server: no wound bleeds any more (or only the one). Returns how many were stopped. */
	int32 StopBleeding(int32 Key = 0);

	/**
	 * Server: the injury has been treated with at least the treatment it needs: it stops bleeding, is marked treated
	 * and becomes its milder form if it has one. False if Treatment is not enough for it or it was treated already.
	 */
	bool TreatInjury(int32 Key, EVaesenTreatment Treatment);

	/** Server: a treatment that went wrong: the injury becomes what it worsens into, if anything. */
	void WorsenInjury(int32 Key);

	/** Server: down, crawling, until stabilised or out of time. */
	void GoDown();

	/** Server: no longer down; the injuries stay. */
	void Stabilise();

	bool IsDowned() const;

	/** Server: in-world minutes pass (also between mysteries, when the record is loaded). */
	void PassTime(float Minutes);

	/** The injuries as the record keeps them: an array of { injuryDefinitionId, location, severity, treated, bleeding, remainingHealTime, worsensIn, permanent, appliedAtMysteryId }. */
	TArray<TSharedPtr<FJsonValue>> ToJson() const;

	/** Server: the record's injuries, in place of any the character has. Unknown ones (another build's) are left out. */
	void RestoreFromJson(const TArray<TSharedPtr<FJsonValue>>& Saved);

	/** Server: the list changed (added, removed, treated, healed). Not for the slow count of minutes. */
	FVaesenInjuriesChanged OnInjuriesChanged;

	/** Server: nobody stabilised the character in time. Bound by the game mode; unbound, nothing more happens. */
	FVaesenInjuriesChanged OnNotStabilised;

	static FString SeverityName(EVaesenInjurySeverity Severity);

private:
	UFUNCTION()
	void OnRep_Injuries();

	/** Puts the injury's effects on the character (again). */
	void ApplyEffects(FVaesenActiveInjury& Injury);
	void RemoveEffects(FVaesenActiveInjury& Injury);

	/** The injury becomes another kind in the same place. */
	void ChangeInto(FVaesenActiveInjury& Injury, FName NewId, bool bTreated);

	UAbilitySystemComponent* GetAbilitySystem() const;

	UPROPERTY(ReplicatedUsing = OnRep_Injuries)
	TArray<FVaesenActiveInjury> Injuries;

	int32 NextKey = 1;
	FActiveGameplayEffectHandle Downed;
	float DownedSince = 0.0f;
};
