#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Character.h"
#include "VaesenBaseCharacter.generated.h"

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
 */
UCLASS(Abstract)
class VAESENGAME_API AVaesenBaseCharacter : public ACharacter
{
	GENERATED_BODY()

public:
	/** Its movement component is a UVaesenCharacterMovementComponent (riding, Docs/Horse-Riding.md). */
	AVaesenBaseCharacter(const FObjectInitializer& ObjectInitializer = FObjectInitializer::Get());

	virtual void PostInitializeComponents() override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/**
	 * Which NPC this is: the name of its file in NpcDirector/npcs (e.g. "caretaker"); empty for players' characters.
	 * An NPC hears and answers the players near it (UVaesenNpcSubsystem, Docs/NPC-Dialogue.md). Replicated, so each
	 * client can play the NPC's voice from it.
	 */
	const FString& GetNpcId() const { return NpcId; }
	bool IsNpc() const { return !NpcId.IsEmpty(); }
	void SetNpcId(const FString& InNpcId) { NpcId = InNpcId; }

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

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Replicated, Category = "NPC")
	FString NpcId;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "NPC", meta = (ClampMin = "0", Units = "cm"))
	float HearingRadius = 800.0f;

private:
	USkeletalMeshComponent* CreateBodyPart(FName Name);
};
