#pragma once

#include "CoreMinimal.h"
#include "AbilitySystemInterface.h"
#include "GameFramework/Character.h"
#include "VaesenBaseCharacter.generated.h"

class UAbilitySystemComponent;
class UVaesenAttributeSet;
class UVaesenConditionSet;
class UVaesenInjuryComponent;
class UVaesenVitalsComponent;
class USkeletalMeshComponent;
class UVaesenEquipmentComponent;
enum class EVaesenEquipmentSlot : uint8;

/**
 * Shared base for every character in the world, player-controlled or AI.
 * Holds what all characters have in common (capsule, movement, body); no camera or input.
 *
 * Modular body, like clothing/armor systems: the character's Mesh is the Torso (with the arms) and drives the
 * animation (it has the animation Blueprint); Head, Hands, Legs and Feet are separate skeletal meshes on the same
 * skeleton that copy its pose (leader pose), so each part can be swapped (armor) or hidden on its own. Each part also
 * has an empty "worn over" layer on top, for armor that doesn't replace the part (a hat over the head); Back is such
 * a layer for cloaks. Assign the parts' meshes in the Blueprint (the SKM_Manny_* parts). What's worn is the Equipment
 * component's business.
 *
 * Gameplay Ability System: every character has an ability system component, and is both its owner and its avatar.
 * It sits on the character and not on the player state because the character is the investigator: it belongs to the
 * guild, any member may play it, and it keeps its effects while its player drives a carriage (and so possesses the
 * carriage). Players' characters replicate in Mixed mode (their own player gets the effects in full, everyone else
 * tags and cues), NPCs in Minimal. Every character has the attributes and pools of UVaesenAttributeSet
 * (Docs/Stats-And-Injuries.md); the three that follow from others are kept right by UVaesenDerivedAttributesEffect.
 */
UCLASS(Abstract)
class VAESENGAME_API AVaesenBaseCharacter : public ACharacter, public IAbilitySystemInterface
{
	GENERATED_BODY()

public:
	/** Its movement component is a UVaesenCharacterMovementComponent (riding, Docs/Horse-Riding.md). */
	AVaesenBaseCharacter(const FObjectInitializer& ObjectInitializer = FObjectInitializer::Get());

	virtual void PostInitializeComponents() override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;
	virtual void PossessedBy(AController* NewController) override;
	virtual void OnRep_Controller() override;

	virtual UAbilitySystemComponent* GetAbilitySystemComponent() const override { return AbilitySystem; }

	const UVaesenAttributeSet* GetAttributes() const { return Attributes; }
	const UVaesenConditionSet* GetConditions() const { return Conditions; }
	UVaesenVitalsComponent* GetVitals() const { return Vitals; }
	UVaesenInjuryComponent* GetInjuries() const { return Injuries; }

	/** A fall is checked for injury where it ends (server). */
	virtual void Landed(const FHitResult& Hit) override;

	/** Not with an injury that forbids it, nor down, collapsed, unconscious or broken. */
	virtual bool CanJumpInternal_Implementation() const override;

	/** Server: Stamina and Composure to their most, as at the start of a mystery. */
	void RefillPools();

	/**
	 * Which NPC this is: the name of its file in NpcDirector/npcs (e.g. "caretaker"); empty for players' characters.
	 * An NPC hears and answers the players near it (UVaesenNpcSubsystem, Docs/NPC-Dialogue.md). Replicated, so each
	 * client can play the NPC's voice from it.
	 */
	const FString& GetNpcId() const { return NpcId; }
	bool IsNpc() const { return !NpcId.IsEmpty(); }
	void SetNpcId(const FString& InNpcId);

	/**
	 * An NPC that does not talk: one of the town's people going about their day (UVaesenResidentSubsystem). The NPC
	 * director is not told of it. Set before the NPC's id. It takes up a little less room, to get through any door.
	 */
	bool IsBystander() const { return bBystander; }
	void SetBystander(bool bInBystander) { bBystander = bInBystander; }

	/**
	 * Whoever this NPC attends to: it looks at them (UVaesenNpcAnimInstance, Docs/NPC-Movement.md). Set by the server
	 * from what the director says, replicated; null for nobody.
	 */
	AActor* GetLookTarget() const { return LookTarget; }
	void SetLookTarget(AActor* InTarget) { LookTarget = InTarget; }

	/** NPCs' is replicated: clients tell from it at once that one is stopping, and play that. */
	virtual bool ShouldReplicateAcceleration() const override { return IsNpc() || Super::ShouldReplicateAcceleration(); }

	/** How fast NPCs walk (cm/s): as fast as their walking animations do. */
	static constexpr float NpcWalkSpeed = 206.0f;

	/**
	 * Server: this NPC, called Speaker, now says Text (a sentence), which every client near enough to hear it shows
	 * as a subtitle. An empty Text means it was cut off. Called by UVaesenNpcSubsystem as the director reports it.
	 */
	UFUNCTION(NetMulticast, Reliable)
	void MulticastSay(const FString& Speaker, const FString& Text);

	/** How far away an NPC hears what players say (cm). */
	float GetHearingRadius() const { return HearingRadius; }

	USkeletalMeshComponent* GetTorsoMesh() const { return GetMesh(); }
	USkeletalMeshComponent* GetHeadMesh() const { return HeadMesh; }
	USkeletalMeshComponent* GetHandsMesh() const { return HandsMesh; }
	USkeletalMeshComponent* GetLegsMesh() const { return LegsMesh; }
	USkeletalMeshComponent* GetFeetMesh() const { return FeetMesh; }
	USkeletalMeshComponent* GetBackMesh() const { return BackMesh; }

	/** The mesh component an armor slot dresses: Chest is the torso, Back the cloak layer; FullBody and non-armor slots have none. */
	USkeletalMeshComponent* GetBodyPartFor(EVaesenEquipmentSlot Slot) const;

	/** The worn-over layer on top of a body part (Head, Chest, Hands, Legs, Feet), or null. */
	USkeletalMeshComponent* GetWornOverLayerFor(EVaesenEquipmentSlot Slot) const;

	/** Every body part, the torso (Mesh) first, then the back, then the worn-over layers. */
	TArray<USkeletalMeshComponent*> GetBodyParts() const;

	UFUNCTION(BlueprintPure, Category = "Equipment")
	UVaesenEquipmentComponent* GetEquipment() const { return Equipment; }

protected:
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body")
	TObjectPtr<USkeletalMeshComponent> HeadMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body")
	TObjectPtr<USkeletalMeshComponent> HandsMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body")
	TObjectPtr<USkeletalMeshComponent> LegsMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body")
	TObjectPtr<USkeletalMeshComponent> FeetMesh;

	/** Empty unless a cloak is worn. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body")
	TObjectPtr<USkeletalMeshComponent> BackMesh;

	// Worn-over layers: empty unless armor worn over that part (a hat, a scarf...).

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body|Worn Over")
	TObjectPtr<USkeletalMeshComponent> HeadOverMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body|Worn Over")
	TObjectPtr<USkeletalMeshComponent> ChestOverMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body|Worn Over")
	TObjectPtr<USkeletalMeshComponent> HandsOverMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body|Worn Over")
	TObjectPtr<USkeletalMeshComponent> LegsOverMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Body|Worn Over")
	TObjectPtr<USkeletalMeshComponent> FeetOverMesh;

	/** What the character wears and holds. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Equipment")
	TObjectPtr<UVaesenEquipmentComponent> Equipment;

	virtual void BeginPlay() override;

	/** The character's attributes and pools. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenAttributeSet> Attributes;

	/** What the character's condition (injuries, pain, exhaustion) makes of what it does: multipliers, 1 when well. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenConditionSet> Conditions;

	/** Keeps the pools and their states. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenVitalsComponent> Vitals;

	/** The injuries the character has. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenInjuryComponent> Injuries;

	/** The character's abilities, effects and gameplay tags. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UAbilitySystemComponent> AbilitySystem;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, ReplicatedUsing = OnRep_NpcId, Category = "NPC")
	FString NpcId;

	UPROPERTY(Replicated)
	bool bBystander = false;

	UFUNCTION()
	void OnRep_NpcId() { BecomeNpc(); }

	/**
	 * Makes this character walk as NPCs do: at their speed, setting off, turning and stopping no faster than the
	 * animations do, and animated by UVaesenNpcAnimInstance where anyone sees it. Server and clients alike.
	 */
	void BecomeNpc();

	UPROPERTY(Transient, Replicated)
	TObjectPtr<AActor> LookTarget;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "NPC", meta = (ClampMin = "0", Units = "cm"))
	float HearingRadius = 800.0f;

private:
	USkeletalMeshComponent* CreateBodyPart(FName Name);
};
