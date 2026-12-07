#pragma once

#include "CoreMinimal.h"
#include "Characters/VaesenBaseCharacter.h"
#include "VaesenPlayerCharacter.generated.h"

class AVaesenCarriage;
class UCameraComponent;
class UInputAction;
class UMaterialInterface;
class USpringArmComponent;
class UVaesenInteractorComponent;
class UVaesenInventoryComponent;
class UVaesenQuickSlotComponent;
class UVaesenAppearanceComponent;
struct FVaesenAppearance;
struct FInputActionValue;

/**
 * Third-person character controlled by a player. Input actions are assigned in the Blueprint subclass (e.g. BP_VaesenPlayerCharacter).
 *
 * The mouse wheel (ZoomAction) moves the camera in and out smoothly between MinThirdPersonDistance and
 * MaxCameraDistance. Zooming in past the closest distance glides the camera into the head and switches to first
 * person: the body turns with the view, and the Head part is not drawn for this player's camera (the torso's neck is
 * closed) but still casts its shadow. Everyone else sees the whole character. One step out returns to third
 * person. The view mode replicates, so the server and other players see the character turn the right way.
 *
 * First-person camera motion: the eyes sit at a steady point in the body (not on the animated head, which jitters)
 * with gentle procedural motion on top: a step bob and sway that grow with speed, slow breathing when standing still
 * and a short dip on landing. The view never rotates by itself. Players scale it all with the camera motion setting
 * (0 = completely still), see SetCameraMotionScale.
 *
 * Interaction: the Interactor component finds what the player looks at and handles the interact key (InteractAction);
 * InteractionOutlineMaterial (a post-process material on the camera) outlines the focused interactable.
 *
 * Carriages (AVaesenCarriage): a seated character is fastened to its seat and does not move by itself. A passenger
 * keeps the character (camera, inventory and the rest go on as always) and steps down with the jump key. The driver's
 * player possesses the carriage instead, until they step down from it.
 */
UCLASS()
class VAESENGAME_API AVaesenPlayerCharacter : public AVaesenBaseCharacter
{
	GENERATED_BODY()

public:
	AVaesenPlayerCharacter();

	virtual void Tick(float DeltaSeconds) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	UFUNCTION(BlueprintPure, Category = "Camera")
	bool IsFirstPerson() const { return bFirstPerson; }

	/**
	 * Server: gives the character its player's character look (the player state's, loaded from the API on join). It
	 * replicates; every client shows it as a MetaHuman driven by the character's own (hidden) mannequin.
	 */
	void ApplyCharacterAppearance();

	/**
	 * Server: puts back what the character carried, wore and had on its quick keys when it last played (once its player
	 * state has it from the API), and from then on saves it to the API a few seconds after it changes and when the
	 * character leaves. A character that has never been saved keeps what a new one is given.
	 */
	void ApplySavedInventory();

	/** Server: gives the character a made-up look, the same one every time for the same seed. For NPCs. */
	void ApplyGeneratedAppearance(uint32 Seed);

	/** A generated look for a character that has none (made before the creator, or editor play): same seed, same look. */
	static FVaesenAppearance MakeFallbackAppearance(uint32 Seed);

	/** Player setting: how much the first-person camera moves (bob, sway, breathing, landing), 0..1. Saved per user. */
	UFUNCTION(BlueprintCallable, Category = "Camera")
	static void SetCameraMotionScale(float Scale);

	UFUNCTION(BlueprintPure, Category = "Camera")
	static float GetCameraMotionScale();

	UFUNCTION(BlueprintPure, Category = "Interaction")
	UVaesenInteractorComponent* GetInteractor() const { return Interactor; }

	/** Whether the character sits in a carriage. For the animation Blueprint, too: sitting has no animation yet. */
	UFUNCTION(BlueprintPure, Category = "Carriage")
	bool IsSeated() const { return Carriage != nullptr; }

	/** Whether the character sits in a carriage's driver's seat. */
	UFUNCTION(BlueprintPure, Category = "Carriage")
	bool IsDriving() const { return Carriage != nullptr && CarriageSeat == 0; }

	// The input actions, for what else the player may possess (a carriage).
	const UInputAction* GetMoveAction() const { return MoveAction; }
	const UInputAction* GetLookAction() const { return LookAction; }
	const UInputAction* GetJumpAction() const { return JumpAction; }
	const UInputAction* GetZoomAction() const { return ZoomAction; }

	/** Server: fastens the character to this seat of a carriage, or (null) lets it go where it is. Called by the carriage. */
	void SetSeat(AVaesenCarriage* InCarriage, int32 Seat);

	UFUNCTION(BlueprintPure, Category = "Inventory")
	UVaesenInventoryComponent* GetInventory() const { return Inventory; }

	UFUNCTION(BlueprintPure, Category = "Inventory")
	UVaesenQuickSlotComponent* GetQuickSlots() const { return QuickSlots; }

protected:
	virtual void BeginPlay() override;
	virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;
	virtual void PossessedBy(AController* NewController) override;
	virtual void SetupPlayerInputComponent(UInputComponent* PlayerInputComponent) override;
	virtual void Landed(const FHitResult& Hit) override;

	void Move(const FInputActionValue& Value);
	void JumpPressed();
	void Look(const FInputActionValue& Value);
	void Zoom(const FInputActionValue& Value);
	void BeginInteract();
	void EndInteract();
	void ToggleInventory();
	void UseQuickSlot(int32 Index);

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Camera")
	TObjectPtr<USpringArmComponent> CameraBoom;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Camera")
	TObjectPtr<UCameraComponent> FollowCamera;

	/** The character's look (its MetaHuman). */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Appearance")
	TObjectPtr<UVaesenAppearanceComponent> Appearance;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Interaction")
	TObjectPtr<UVaesenInteractorComponent> Interactor;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Inventory")
	TObjectPtr<UVaesenInventoryComponent> Inventory;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Inventory")
	TObjectPtr<UVaesenQuickSlotComponent> QuickSlots;

	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> MoveAction;

	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> LookAction;

	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> JumpAction;

	/** Mouse wheel (Axis1D): positive zooms in. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> ZoomAction;

	/** Interact key (held for interactions that take time). */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> InteractAction;

	/** Opens and closes the inventory screen. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> InventoryAction;

	/** Use quick slot 1, 2, 3... (keys 1-8): entry N uses slot N + 1. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TArray<TObjectPtr<UInputAction>> QuickSlotActions;

	/** Farthest the camera can be pulled back. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|Zoom", meta = (ClampMin = "0", Units = "cm"))
	float MaxCameraDistance = 800.0f;

	/** Closest third-person distance; zooming in further switches to first person. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|Zoom", meta = (ClampMin = "0", Units = "cm"))
	float MinThirdPersonDistance = 150.0f;

	/** How far one wheel step moves the camera. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|Zoom", meta = (ClampMin = "1", Units = "cm"))
	float ZoomStep = 60.0f;

	/** How quickly the camera glides to the wanted distance (higher = snappier). */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|Zoom", meta = (ClampMin = "0.1"))
	float ZoomInterpSpeed = 8.0f;

	/** While gliding into first person, switch once the camera is this close. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person", meta = (ClampMin = "0", Units = "cm"))
	float FirstPersonSwitchDistance = 30.0f;

	/** How far down you can look in first person, so you can't look straight down into the neck. Third person keeps the full range. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person", meta = (ClampMin = "-89.9", ClampMax = "0", Units = "Degrees"))
	float FirstPersonMinPitch = -65.0f;

	/** Eye height above the capsule's centre (the capsule is 192 cm tall, so 68 puts the eyes at about 164 cm). */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person", meta = (Units = "cm"))
	float FirstPersonEyeHeight = 68.0f;

	/** Eyes this far in front of the body's centre, so the view doesn't start inside the head. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person", meta = (Units = "cm"))
	float FirstPersonForwardOffset = 10.0f;

	/** Up-and-down per step at walking speed. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0", Units = "cm"))
	float BobHeight = 1.2f;

	/** Side-to-side per stride at walking speed. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0", Units = "cm"))
	float BobSway = 0.8f;

	/** Distance covered by one full stride (two steps); sets the bob's rhythm. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "10", Units = "cm"))
	float StrideLength = 150.0f;

	/** Breathing when standing still. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0", Units = "cm"))
	float BreathingHeight = 0.4f;

	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0", Units = "Hz"))
	float BreathingRate = 0.25f;

	/** Deepest dip on landing from a big fall. */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0", Units = "cm"))
	float LandingDip = 6.0f;

	/** How quickly the camera eases toward its motion (higher = tighter, lower = floatier). */
	UPROPERTY(EditDefaultsOnly, Category = "Camera|First Person|Motion", meta = (ClampMin = "0.1"))
	float MotionSmoothing = 10.0f;

	/** Post-process material that outlines the focused interactable (PP_InteractionOutline). */
	UPROPERTY(EditDefaultsOnly, Category = "Interaction")
	TObjectPtr<UMaterialInterface> InteractionOutlineMaterial;

private:
	void SetFirstPerson(bool bInFirstPerson);
	void ApplyViewMode();

	UFUNCTION(Server, Reliable)
	void ServerSetFirstPerson(bool bInFirstPerson);

	UFUNCTION()
	void OnRep_FirstPerson();

	UPROPERTY(ReplicatedUsing = OnRep_FirstPerson)
	bool bFirstPerson = false;

	// --- Carriages ---

	/** Fastens the character to its seat, or frees it, on this machine. */
	void ApplySeat();

	UFUNCTION()
	void OnRep_Seat();

	UFUNCTION(Server, Reliable)
	void ServerLeaveSeat();

	/** The carriage the character sits in, if any. */
	UPROPERTY(ReplicatedUsing = OnRep_Seat)
	TObjectPtr<AVaesenCarriage> Carriage;

	UPROPERTY(ReplicatedUsing = OnRep_Seat)
	uint8 CarriageSeat = 0;

	/** The carriage this machine has fastened the character to. */
	TWeakObjectPtr<AVaesenCarriage> SeatedIn;

	/** Where the camera is gliding to; 0 = into the head (first person). Local player only. */
	float DesiredCameraDistance = 400.0f;

	/** First-person eye position plus motion for this frame. */
	FVector GetFirstPersonEyeLocation(float DeltaSeconds);

	// First-person motion state (local player only).
	float BobPhase = 0.0f;
	float BobWeight = 0.0f;
	float LandingOffset = 0.0f;
	float LastFallSpeed = 0.0f;
	FVector MotionOffset = FVector::ZeroVector;

private:
	/** The MetaHuman showing this character; the mannequin parts stay, hidden, and drive it. */
	TWeakObjectPtr<AActor> MetaHuman;

	void HandleMetaHumanReady(AActor* InMetaHuman);
	/** First person: the owner's camera doesn't draw the MetaHuman's head and its grooms (they keep their shadow). */
	void ApplyMetaHumanHeadView();

private:
	/** Server: something the character has changed; it is saved shortly. */
	UFUNCTION()
	void MarkInventoryChanged();

	void SaveInventoryNow();

	/** Whose inventory this is to the API. Kept here: by the time the character is destroyed its player state is gone. */
	FString SavedInventoryCharacterId;
	bool bInventoryChanged = false;
	FTimerHandle SaveInventoryTimer;
};
