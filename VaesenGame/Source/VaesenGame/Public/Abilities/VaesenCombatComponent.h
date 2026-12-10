#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "VaesenCombatComponent.generated.h"

class AVaesenBaseCharacter;
class UVaesenItem;
class UVaesenWeaponItem;

/**
 * Striking and shooting with what the character holds in its main hand; bare hands with nothing
 * (Docs/Stats-And-Injuries.md).
 *
 * The player decides whether a shot or a blow lands: the attack goes where the player's view points when the key is
 * pressed, and nothing is rolled for it. What the character's stats change is how hard that is and what it does:
 *
 *   Sway      while a firearm is held the aim wanders, on the player's own machine: more with low Precision and little skill
 *             with the weapon, and with everything that raises SwayMultiplier (pain, exhaustion, fear, a lost eye).
 *   Reload    takes longer the lower ReloadSpeedMultiplier is.
 *   Blows     cost Stamina and do less with a hurt arm (MeleeDamageMultiplier).
 *   Two hands a weapon that takes both cannot be used with an injury that has Injury.Block.TwoHanded.
 *
 * The server does the attack: it traces from where the player aimed, finds who and which bone was hit, and hands it
 * to UVaesenInjuryChecks. What the one who is hit suffers is that character's check, not the attacker's.
 */
UCLASS(ClassGroup = (Vaesen))
class VAESENGAME_API UVaesenCombatComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	UVaesenCombatComponent();

	virtual void TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** The player's own machine: attack where the view points. */
	void Attack();

	/** The player's own machine: reload the firearm held. */
	void Reload();

	/** Server: an attack from Origin along Direction with what is held. Also for characters no player controls. */
	void PerformAttack(const FVector& Origin, const FVector& Direction);

	/** Rounds in the firearm held. */
	int32 GetLoadedRounds() const { return LoadedRounds; }
	bool IsReloading() const { return bReloading; }

	/** How far the aim wanders now, in degrees to either side; 0 with no firearm in hand. */
	float GetSwayDegrees() const;

private:
	UFUNCTION(Server, Reliable)
	void ServerAttack(FVector_NetQuantize Origin, FVector_NetQuantizeNormal Direction);

	UFUNCTION(Server, Reliable)
	void ServerReload();

	void FinishReload();

	/** The weapon in the main hand, or null. */
	const UVaesenWeaponItem* GetWeapon() const;

	/** Server: the count for the weapon now held, kept per weapon. */
	void SyncLoadedRounds();

	void Strike(AVaesenBaseCharacter& Attacker, const UVaesenWeaponItem* Weapon, const FVector& Origin, const FVector& Direction);
	void Shoot(AVaesenBaseCharacter& Attacker, const UVaesenWeaponItem& Weapon, const FVector& Origin, const FVector& Direction);

	/** The bone of Target's body that the line from Start to End meets; none if the body has nothing to hit. */
	static FName BoneOnLine(const AVaesenBaseCharacter& Target, const FVector& Start, const FVector& End);

	UPROPERTY(Replicated)
	int32 LoadedRounds = 0;

	UPROPERTY(Replicated)
	bool bReloading = false;

	/** Server: what is in each firearm the character has loaded. */
	TMap<TWeakObjectPtr<const UVaesenItem>, int32> RoundsByWeapon;
	TWeakObjectPtr<const UVaesenItem> HeldWeapon;

	/** World time before which no attack is made. */
	float NextAttackAt = 0.0f;
	FTimerHandle ReloadTimer;

	/** The sway last added to the player's view, so only the change is added each frame. */
	FRotator AppliedSway = FRotator::ZeroRotator;
};
