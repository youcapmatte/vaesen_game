#include "Characters/VaesenBaseCharacter.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenAbilities.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryChecks.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenVitalsComponent.h"
#include "Abilities/VaesenDerivedAttributes.h"
#include "Characters/VaesenCharacterMovementComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/SkeletalMeshComponent.h"
#include "Core/VaesenSettings.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Items/VaesenItemTypes.h"
#include "Net/UnrealNetwork.h"
#include "Npc/VaesenNpcAnimInstance.h"
#include "Npc/VaesenNpcMovementSet.h"
#include "Player/VaesenPlayerController.h"

void AVaesenBaseCharacter::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenBaseCharacter, NpcId);
	DOREPLIFETIME(AVaesenBaseCharacter, bBystander);
	DOREPLIFETIME(AVaesenBaseCharacter, LookTarget);
}

void AVaesenBaseCharacter::SetNpcId(const FString& InNpcId)
{
	NpcId = InNpcId;
	BecomeNpc();
}

void AVaesenBaseCharacter::BecomeNpc()
{
	UCharacterMovementComponent* const Movement = GetCharacterMovement();
	if (!IsNpc() || !Movement)
	{
		return;
	}

	if (bBystander)
	{
		GetCapsuleComponent()->SetCapsuleRadius(34.0f);
	}
	bUseControllerRotationYaw = false;
	Movement->bOrientRotationToMovement = true;
	Movement->RotationRate = FRotator(0.0f, 200.0f, 0.0f);
	Movement->MaxWalkSpeed = NpcWalkSpeed;
	// As the walking animations set off and stop: anything else has the feet slide.
	Movement->MaxAcceleration = 600.0f;
	Movement->BrakingDecelerationWalking = 600.0f;
	Movement->bUseSeparateBrakingFriction = true;
	Movement->BrakingFriction = 0.0f;

	const UClass* const AnimClass = GetMesh()->GetAnimClass();
	if (GetNetMode() != NM_DedicatedServer && !UVaesenSettings::Get()->NpcMovement.IsNull() && !(AnimClass && AnimClass->IsChildOf<UVaesenNpcAnimInstance>()))
	{
		GetMesh()->SetAnimInstanceClass(UVaesenNpcAnimInstance::StaticClass());
	}
}

void AVaesenBaseCharacter::MulticastSay_Implementation(const FString& Speaker, const FString& Text)
{
	// Each game client has one local player; the server has none to show anything to.
	const UWorld* const World = GetWorld();
	if (AVaesenPlayerController* const Player = World ? Cast<AVaesenPlayerController>(World->GetFirstPlayerController()) : nullptr)
	{
		Player->ShowSubtitle(this, Speaker, Text);
	}
}

AVaesenBaseCharacter::AVaesenBaseCharacter(const FObjectInitializer& ObjectInitializer)
	: Super(ObjectInitializer.SetDefaultSubobjectClass<UVaesenCharacterMovementComponent>(ACharacter::CharacterMovementComponentName))
{
	GetCapsuleComponent()->InitCapsuleSize(42.f, 96.f);

	// Characters turn toward their movement direction rather than following the controller's rotation.
	bUseControllerRotationPitch = false;
	bUseControllerRotationYaw = false;
	bUseControllerRotationRoll = false;
	GetCharacterMovement()->bOrientRotationToMovement = true;
	GetCharacterMovement()->RotationRate = FRotator(0.f, 500.f, 0.f);

	HeadMesh = CreateBodyPart(TEXT("HeadMesh"));
	HandsMesh = CreateBodyPart(TEXT("HandsMesh"));
	LegsMesh = CreateBodyPart(TEXT("LegsMesh"));
	FeetMesh = CreateBodyPart(TEXT("FeetMesh"));
	BackMesh = CreateBodyPart(TEXT("BackMesh"));
	HeadOverMesh = CreateBodyPart(TEXT("HeadOverMesh"));
	ChestOverMesh = CreateBodyPart(TEXT("ChestOverMesh"));
	HandsOverMesh = CreateBodyPart(TEXT("HandsOverMesh"));
	LegsOverMesh = CreateBodyPart(TEXT("LegsOverMesh"));
	FeetOverMesh = CreateBodyPart(TEXT("FeetOverMesh"));

	Equipment = CreateDefaultSubobject<UVaesenEquipmentComponent>(TEXT("Equipment"));
	// Item subobjects (equipped items, and inventories on subclasses) replicate through the registered list.
	bReplicateUsingRegisteredSubObjectList = true;

	AbilitySystem = CreateDefaultSubobject<UAbilitySystemComponent>(TEXT("AbilitySystem"));
	AbilitySystem->SetIsReplicated(true);
	// Right for NPCs; AVaesenPlayerCharacter asks for Mixed.
	AbilitySystem->SetReplicationMode(EGameplayEffectReplicationMode::Minimal);
	// A subobject of the component's owner: the component finds it by itself.
	Attributes = CreateDefaultSubobject<UVaesenAttributeSet>(TEXT("Attributes"));
	Conditions = CreateDefaultSubobject<UVaesenConditionSet>(TEXT("Conditions"));
	Vitals = CreateDefaultSubobject<UVaesenVitalsComponent>(TEXT("Vitals"));
	Injuries = CreateDefaultSubobject<UVaesenInjuryComponent>(TEXT("Injuries"));
}

void AVaesenBaseCharacter::Landed(const FHitResult& Hit)
{
	// The speed of the fall is still the character's here.
	const float FallSpeed = -GetVelocity().Z;
	Super::Landed(Hit);
	const UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	// In the saddle it is the horse that lands.
	if (HasAuthority() && FallSpeed > 0.0f && !(Movement && Movement->IsRiding()))
	{
		UVaesenInjuryChecks::ResolveLanding(this, FallSpeed, Hit.PhysMaterial.Get());
	}
}

bool AVaesenBaseCharacter::CanJumpInternal_Implementation() const
{
	const UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	if (AbilitySystem && !(Movement && Movement->IsRiding()))
	{
		static const FGameplayTagContainer Forbids = FGameplayTagContainer::CreateFromArray(TArray<FGameplayTag>{ VaesenTags::Injury_Block_Jump, VaesenTags::State_Downed, VaesenTags::State_Collapsed,
			VaesenTags::State_Unconscious, VaesenTags::State_Broken });
		if (AbilitySystem->HasAnyMatchingGameplayTags(Forbids))
		{
			return false;
		}
	}
	return Super::CanJumpInternal_Implementation();
}

void AVaesenBaseCharacter::BeginPlay()
{
	Super::BeginPlay();
	if (HasAuthority())
	{
		AbilitySystem->ApplyGameplayEffectToSelf(GetDefault<UVaesenDerivedAttributesEffect>(), 1.0f, AbilitySystem->MakeEffectContext());
		// What every character can do.
		AbilitySystem->GiveAbility(FGameplayAbilitySpec(UVaesenFirstAidAbility::StaticClass()));
		AbilitySystem->GiveAbility(FGameplayAbilitySpec(UVaesenSurgeryAbility::StaticClass()));
		AbilitySystem->GiveAbility(FGameplayAbilitySpec(UVaesenFocusAbility::StaticClass()));
		RefillPools();
	}
}

void AVaesenBaseCharacter::RefillPools()
{
	if (HasAuthority())
	{
		AbilitySystem->SetNumericAttributeBase(UVaesenAttributeSet::GetStaminaAttribute(), Attributes->GetMaxStamina());
		AbilitySystem->SetNumericAttributeBase(UVaesenAttributeSet::GetComposureAttribute(), Attributes->GetMaxComposure());
	}
}

void AVaesenBaseCharacter::PossessedBy(AController* NewController)
{
	Super::PossessedBy(NewController);
	// The character is owner and avatar from the start; what changes is who controls it.
	AbilitySystem->InitAbilityActorInfo(this, this);
}

void AVaesenBaseCharacter::OnRep_Controller()
{
	Super::OnRep_Controller();
	AbilitySystem->RefreshAbilityActorInfo();
}

USkeletalMeshComponent* AVaesenBaseCharacter::CreateBodyPart(FName Name)
{
	// Sits exactly on the torso (Mesh) and copies its pose; looks only, no collision of its own.
	USkeletalMeshComponent* Part = CreateDefaultSubobject<USkeletalMeshComponent>(Name);
	Part->SetupAttachment(GetMesh());
	Part->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Part->SetGenerateOverlapEvents(false);
	Part->SetCanEverAffectNavigation(false);
	Part->bReceivesDecals = GetMesh()->bReceivesDecals;
	return Part;
}

void AVaesenBaseCharacter::PostInitializeComponents()
{
	Super::PostInitializeComponents();

	AbilitySystem->InitAbilityActorInfo(this, this);

	for (USkeletalMeshComponent* Part : GetBodyParts())
	{
		if (Part && Part != GetMesh())
		{
			Part->SetLeaderPoseComponent(GetMesh());
		}
	}
}

TArray<USkeletalMeshComponent*> AVaesenBaseCharacter::GetBodyParts() const
{
	return { GetMesh(), HeadMesh.Get(), HandsMesh.Get(), LegsMesh.Get(), FeetMesh.Get(), BackMesh.Get(),
		HeadOverMesh.Get(), ChestOverMesh.Get(), HandsOverMesh.Get(), LegsOverMesh.Get(), FeetOverMesh.Get() };
}

USkeletalMeshComponent* AVaesenBaseCharacter::GetWornOverLayerFor(EVaesenEquipmentSlot Slot) const
{
	switch (Slot)
	{
	case EVaesenEquipmentSlot::Head:  return HeadOverMesh;
	case EVaesenEquipmentSlot::Chest: return ChestOverMesh;
	case EVaesenEquipmentSlot::Hands: return HandsOverMesh;
	case EVaesenEquipmentSlot::Legs:  return LegsOverMesh;
	case EVaesenEquipmentSlot::Feet:  return FeetOverMesh;
	default:                          return nullptr;
	}
}

USkeletalMeshComponent* AVaesenBaseCharacter::GetBodyPartFor(EVaesenEquipmentSlot Slot) const
{
	switch (Slot)
	{
	case EVaesenEquipmentSlot::Head:  return HeadMesh;
	case EVaesenEquipmentSlot::Chest: return GetMesh();
	case EVaesenEquipmentSlot::Hands: return HandsMesh;
	case EVaesenEquipmentSlot::Legs:  return LegsMesh;
	case EVaesenEquipmentSlot::Feet:  return FeetMesh;
	case EVaesenEquipmentSlot::Back:  return BackMesh;
	default:                          return nullptr;
	}
}
