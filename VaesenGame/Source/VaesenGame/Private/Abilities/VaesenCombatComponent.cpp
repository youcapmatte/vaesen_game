#include "Abilities/VaesenCombatComponent.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryChecks.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenSkillComponent.h"
#include "Abilities/VaesenVitalsComponent.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/SkeletalMeshComponent.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenAmmoItem.h"
#include "Items/VaesenItemTypes.h"
#include "Items/VaesenWeaponItem.h"
#include "Net/UnrealNetwork.h"
#include "TimerManager.h"

namespace VaesenCombat
{
	static bool CannotAct(const UAbilitySystemComponent& AbilitySystem)
	{
		static const FGameplayTagContainer Unable = FGameplayTagContainer::CreateFromArray(TArray<FGameplayTag>{
			VaesenTags::State_Unconscious, VaesenTags::State_Downed, VaesenTags::State_Collapsed, VaesenTags::State_Broken });
		return AbilitySystem.HasAnyMatchingGameplayTags(Unable);
	}
}

UVaesenCombatComponent::UVaesenCombatComponent()
{
	PrimaryComponentTick.bCanEverTick = true;
	SetIsReplicatedByDefault(true);
}

void UVaesenCombatComponent::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME_CONDITION(UVaesenCombatComponent, LoadedRounds, COND_OwnerOnly);
	DOREPLIFETIME_CONDITION(UVaesenCombatComponent, bReloading, COND_OwnerOnly);
}

const UVaesenWeaponItem* UVaesenCombatComponent::GetWeapon() const
{
	const AVaesenBaseCharacter* const Character = Cast<AVaesenBaseCharacter>(GetOwner());
	return Character && Character->GetEquipment() ? Cast<UVaesenWeaponItem>(Character->GetEquipment()->GetItemInSlot(EVaesenEquipmentSlot::MainHand)) : nullptr;
}

float UVaesenCombatComponent::GetSwayDegrees() const
{
	const AVaesenBaseCharacter* const Character = Cast<AVaesenBaseCharacter>(GetOwner());
	const UVaesenWeaponItem* const Weapon = GetWeapon();
	if (!Character || !Weapon || Weapon->WeaponType != EVaesenWeaponType::Firearm)
	{
		return 0.0f;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UAbilitySystemComponent* const AbilitySystem = Character->GetAbilitySystemComponent();
	const UVaesenSkillComponent* const Skills = Character->FindComponentByClass<UVaesenSkillComponent>();
	// A steady hand: Precision 10 and the weapon's skill at 100 leave SteadiestSwayShare of it.
	const float Precision = (AbilitySystem->GetNumericAttribute(UVaesenAttributeSet::GetPrecisionAttribute()) - UVaesenAttributeSet::MinAttribute)
		/ (UVaesenAttributeSet::MaxAttribute - UVaesenAttributeSet::MinAttribute);
	const FGameplayTag WeaponSkill = Weapon->Skill.IsValid() ? Weapon->Skill : Weapon->bTwoHanded ? VaesenTags::Skill_Rifle.GetTag() : VaesenTags::Skill_Pistol.GetTag();
	const float Skill = Skills ? Skills->GetSkill(WeaponSkill) / 100.0f : 0.0f;
	const float Steadiness = FMath::Clamp(0.5f * Precision + 0.5f * Skill, 0.0f, 1.0f);
	return Rules->SwayDegrees * FMath::Lerp(1.0f, Rules->SteadiestSwayShare, Steadiness)
		* AbilitySystem->GetNumericAttribute(UVaesenConditionSet::GetSwayMultiplierAttribute());
}

void UVaesenCombatComponent::TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* ThisTickFunction)
{
	Super::TickComponent(DeltaTime, TickType, ThisTickFunction);
	APawn* const Pawn = Cast<APawn>(GetOwner());
	if (!Pawn)
	{
		return;
	}
	if (Pawn->HasAuthority())
	{
		SyncLoadedRounds();
	}

	// The wandering aim, on the player's own view: two slow waves that never quite repeat. Only the change since the
	// last frame is added, so the player's own aiming is untouched and can work against it.
	APlayerController* const Player = Pawn->IsLocallyControlled() ? Cast<APlayerController>(Pawn->GetController()) : nullptr;
	if (Player)
	{
		const float Degrees = GetSwayDegrees();
		const float Time = GetWorld()->GetTimeSeconds();
		const FRotator Sway(Degrees * FMath::Sin(Time * 1.7f) * 0.7f, Degrees * FMath::Sin(Time * 1.1f + 1.3f), 0.0f);
		const FRotator Change = Sway - AppliedSway;
		AppliedSway = Sway;
		if (!Change.IsNearlyZero(0.0001f))
		{
			FRotator View = Player->GetControlRotation();
			View.Pitch += Change.Pitch;
			View.Yaw += Change.Yaw;
			Player->SetControlRotation(View);
		}
	}
}

void UVaesenCombatComponent::Attack()
{
	const APawn* const Pawn = Cast<APawn>(GetOwner());
	if (!Pawn || !Pawn->IsLocallyControlled() || !Pawn->GetController())
	{
		return;
	}
	FVector Origin;
	FRotator View;
	Pawn->GetController()->GetPlayerViewPoint(Origin, View);
	ServerAttack(Origin, View.Vector());
}

void UVaesenCombatComponent::Reload()
{
	ServerReload();
}

void UVaesenCombatComponent::ServerAttack_Implementation(FVector_NetQuantize Origin, FVector_NetQuantizeNormal Direction)
{
	// The player says where the view was; it has to be about where the character is.
	const AActor* const Owner = GetOwner();
	if (Owner && FVector::DistSquared(Origin, Owner->GetActorLocation()) <= FMath::Square(UVaesenRulesSettings::Get()->MaxAimOriginDistance))
	{
		PerformAttack(Origin, FVector(Direction).GetSafeNormal());
	}
}

void UVaesenCombatComponent::SyncLoadedRounds()
{
	const UVaesenWeaponItem* const Weapon = GetWeapon();
	if (HeldWeapon.Get() != Weapon)
	{
		// Another weapon in hand: a reload under way is given up.
		HeldWeapon = Weapon;
		bReloading = false;
		GetWorld()->GetTimerManager().ClearTimer(ReloadTimer);
		for (auto It = RoundsByWeapon.CreateIterator(); It; ++It)
		{
			if (!It.Key().IsValid())
			{
				It.RemoveCurrent();
			}
		}
	}
	const int32* const Rounds = Weapon ? RoundsByWeapon.Find(Weapon) : nullptr;
	LoadedRounds = Rounds ? *Rounds : 0;
}

void UVaesenCombatComponent::PerformAttack(const FVector& Origin, const FVector& Direction)
{
	AVaesenBaseCharacter* const Attacker = Cast<AVaesenBaseCharacter>(GetOwner());
	if (!Attacker || !Attacker->HasAuthority() || Direction.IsNearlyZero())
	{
		return;
	}
	const UAbilitySystemComponent* const AbilitySystem = Attacker->GetAbilitySystemComponent();
	const float Now = GetWorld()->GetTimeSeconds();
	if (Now < NextAttackAt || bReloading || VaesenCombat::CannotAct(*AbilitySystem))
	{
		return;
	}
	SyncLoadedRounds();
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const UVaesenWeaponItem* const Weapon = GetWeapon();
	if (Weapon && Weapon->bTwoHanded && AbilitySystem->HasMatchingGameplayTag(VaesenTags::Injury_Block_TwoHanded))
	{
		return;
	}

	if (Weapon && Weapon->WeaponType == EVaesenWeaponType::Firearm)
	{
		if (LoadedRounds <= 0)
		{
			return;
		}
		NextAttackAt = Now + Rules->FirearmCooldown;
		RoundsByWeapon.FindOrAdd(Weapon) = --LoadedRounds;
		Shoot(*Attacker, *Weapon, Origin, Direction);
	}
	else
	{
		NextAttackAt = Now + Rules->MeleeCooldown;
		Strike(*Attacker, Weapon, Origin, Direction);
	}
}

FName UVaesenCombatComponent::BoneOnLine(const AVaesenBaseCharacter& Target, const FVector& Start, const FVector& End)
{
	// The torso mesh has the body's physics asset: its bodies are the bones that can be hit.
	FHitResult Hit;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenBone), true);
	return Target.GetMesh() && Target.GetMesh()->LineTraceComponent(Hit, Start, End, Params) ? Hit.BoneName : NAME_None;
}

void UVaesenCombatComponent::Strike(AVaesenBaseCharacter& Attacker, const UVaesenWeaponItem* Weapon, const FVector& Origin, const FVector& Direction)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	if (UVaesenVitalsComponent* const Vitals = Attacker.GetVitals())
	{
		Vitals->SpendStamina(Rules->MeleeStaminaCost);
	}

	const float Reach = Weapon ? Weapon->Range : Rules->UnarmedRange;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenStrike), false, &Attacker);
	TArray<FHitResult> Hits;
	GetWorld()->SweepMultiByChannel(Hits, Origin, Origin + Direction * Reach, FQuat::Identity, ECC_Pawn, FCollisionShape::MakeSphere(Rules->MeleeRadius), Params);
	for (const FHitResult& Hit : Hits)
	{
		AVaesenBaseCharacter* const Target = Cast<AVaesenBaseCharacter>(Hit.GetActor());
		if (!Target)
		{
			continue;
		}
		// Which part: the line of the blow first, else toward where the sweep touched.
		FName Bone = BoneOnLine(*Target, Origin, Origin + Direction * (Reach + 100.0f));
		if (Bone.IsNone())
		{
			Bone = BoneOnLine(*Target, Origin, Origin + (Hit.ImpactPoint - Origin).GetSafeNormal() * (Reach + 100.0f));
		}
		const float Damage = (Weapon ? Weapon->Damage : Rules->UnarmedDamage)
			* Attacker.GetAbilitySystemComponent()->GetNumericAttribute(UVaesenConditionSet::GetMeleeDamageMultiplierAttribute());
		const bool bBlunt = !Weapon || Weapon->bBlunt;
		UVaesenInjuryChecks::ResolveHit(Target, bBlunt ? VaesenTags::Injury_Source_Blunt : VaesenTags::Injury_Source_Melee, Damage, Bone, &Attacker);
		// One blow, one body.
		break;
	}
}

void UVaesenCombatComponent::Shoot(AVaesenBaseCharacter& Attacker, const UVaesenWeaponItem& Weapon, const FVector& Origin, const FVector& Direction)
{
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	Attacker.MakeNoise(Rules->GunshotLoudness, &Attacker, Attacker.GetActorLocation());

	// Past its range a bullet still flies, but this is as far as it is followed.
	const FVector End = Origin + Direction * Weapon.Range;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenShot), false, &Attacker);
	FHitResult Hit;
	// The first thing in the way, a wall or a body's capsule.
	FCollisionObjectQueryParams Objects;
	Objects.AddObjectTypesToQuery(ECC_WorldStatic);
	Objects.AddObjectTypesToQuery(ECC_WorldDynamic);
	Objects.AddObjectTypesToQuery(ECC_Pawn);
	if (!GetWorld()->LineTraceSingleByObjectType(Hit, Origin, End, Objects, Params))
	{
		return;
	}
	AVaesenBaseCharacter* const Target = Cast<AVaesenBaseCharacter>(Hit.GetActor());
	if (!Target)
	{
		return;
	}
	const UVaesenAmmoItem* const Ammo = Weapon.AmmoType ? Weapon.AmmoType.GetDefaultObject() : nullptr;
	const float Damage = Weapon.Damage + (Ammo ? Ammo->DamageBonus : 0);
	UVaesenInjuryChecks::ResolveHit(Target, VaesenTags::Injury_Source_Bullet, Damage, BoneOnLine(*Target, Origin, End), &Attacker);
}

void UVaesenCombatComponent::ServerReload_Implementation()
{
	const AVaesenBaseCharacter* const Character = Cast<AVaesenBaseCharacter>(GetOwner());
	const UVaesenWeaponItem* const Weapon = GetWeapon();
	if (!Character || !Weapon || Weapon->WeaponType != EVaesenWeaponType::Firearm || bReloading)
	{
		return;
	}
	const UAbilitySystemComponent* const AbilitySystem = Character->GetAbilitySystemComponent();
	SyncLoadedRounds();
	if (LoadedRounds >= Weapon->MagazineSize || VaesenCombat::CannotAct(*AbilitySystem))
	{
		return;
	}
	// Slower with a hurt arm or in pain.
	const float Speed = FMath::Max(0.05f, AbilitySystem->GetNumericAttribute(UVaesenConditionSet::GetReloadSpeedMultiplierAttribute()));
	bReloading = true;
	GetWorld()->GetTimerManager().SetTimer(ReloadTimer, this, &UVaesenCombatComponent::FinishReload, UVaesenRulesSettings::Get()->ReloadSeconds / Speed, false);
}

void UVaesenCombatComponent::FinishReload()
{
	bReloading = false;
	const AVaesenPlayerCharacter* const Player = Cast<AVaesenPlayerCharacter>(GetOwner());
	const UVaesenWeaponItem* const Weapon = GetWeapon();
	if (!Weapon || Weapon != HeldWeapon.Get() || Weapon->WeaponType != EVaesenWeaponType::Firearm)
	{
		return;
	}
	int32& Rounds = RoundsByWeapon.FindOrAdd(Weapon);
	const int32 Wanted = Weapon->MagazineSize - Rounds;
	// A player's rounds come out of the inventory; a character without one (an NPC) has what it needs.
	Rounds += Player && Player->GetInventory() && Weapon->AmmoType
		? Player->GetInventory()->RemoveItemsOfClass(TSubclassOf<UVaesenItem>(Weapon->AmmoType), Wanted) : Wanted;
	LoadedRounds = Rounds;
}
