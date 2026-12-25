#pragma once

#include "CoreMinimal.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Riding/VaesenRidingTypes.h"
#include "VaesenPlayerCharacter.generated.h"

class AVaesenHorse;
class UAnimInstance;
class USkeletalMeshComponent;
class UVaesenRidingAnimInstance;
class AVaesenCarriage;
class UCameraComponent;
class UInputAction;
class UMaterialInterface;
class USpringArmComponent;
class UVaesenInteractorComponent;
class UVaesenInventoryComponent;
class UVaesenQuickSlotComponent;
class UVaesenSkillComponent;
class UVaesenCombatComponent;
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
 * Riding (Docs/Horse-Riding.md): interacting with a horse (AVaesenHorse) mounts it. The character stays the player's
 * pawn; the horse is carried under it and the character's own movement moves like a horse. The horse trots; holding
 * Left Shift gallops, Left Ctrl switches between walking and trotting; the interact key, with nothing to interact
 * with, gets off. Getting on and off are animated, from whichever side of the horse the character is on.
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

	/**
	 * Server: makes the character the investigator of its record (once its player state has it from the API): the
	 * six attributes, the skills, and full pools. Without a record it stays the ordinary person every character starts as.
	 */
	void ApplyCharacterStats();

	UFUNCTION(BlueprintPure, Category = "Abilities")
	UVaesenSkillComponent* GetSkills() const { return Skills; }
	UVaesenCombatComponent* GetCombat() const { return Combat; }

	/** The player's own machine: asks the server for a rules debug command ("injure SprainLeg", see VaesenRulesDebug). */
	UFUNCTION(Server, Reliable)
	void ServerRulesDebug(const FString& Command);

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

	/**
	 * Server: the character gets on Horse, from the side it stands on, if it stands on the ground, rides nothing and
	 * nobody rides Horse. The character goes to where the horse stands. Returns whether it mounted.
	 */
	UFUNCTION(BlueprintCallable, Category = "Riding")
	bool MountHorse(AVaesenHorse* Horse);

	/**
	 * Server: the character climbs down, on the horse's left if there is room, else its right, and leaves it standing.
	 * With bAtOnce, or with no room on either side, it is simply off, where it is.
	 */
	UFUNCTION(BlueprintCallable, Category = "Riding")
	void Dismount(bool bAtOnce = false);

	/** The horse the character rides (or is getting on or off), if any. Replicated. */
	UFUNCTION(BlueprintPure, Category = "Riding")
	AVaesenHorse* GetMount() const { return MountState.Horse; }

	UFUNCTION(BlueprintPure, Category = "Riding")
	bool IsMounted() const { return MountState.Horse != nullptr; }

	/** The animation of the character's body while mounted; null on foot. */
	UVaesenRidingAnimInstance* GetRidingAnimInstance() const;

	/** The body that is seen: the MetaHuman's when the character has one, else the mannequin. */
	USkeletalMeshComponent* GetVisibleBody() const;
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
	virtual bool CanJumpInternal_Implementation() const override;

	void Move(const FInputActionValue& Value);
	void JumpPressed();
	void Look(const FInputActionValue& Value);
	void Zoom(const FInputActionValue& Value);
	void BeginInteract();
	void EndInteract();
	void ToggleInventory();
	void UseQuickSlot(int32 Index);
	void BeginGallop();
	void EndGallop();
	void ToggleWalk();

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

	/** The investigator's skills, 0 to 100 each. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenSkillComponent> Skills;

	/** Striking and shooting with what is held. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Abilities")
	TObjectPtr<UVaesenCombatComponent> Combat;

	/** Attack and reload: the left mouse button and R until actions are assigned. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> AttackAction;

	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> ReloadAction;

	void AttackPressed();
	void ReloadPressed();

	/** Treat (T): the one looked at and within reach, else oneself; the injury that most needs it. Focus (V): while held. */
	void TreatPressed();
	void FocusPressed();
	void FocusReleased();

	UFUNCTION(Server, Reliable)
	void ServerTreat(AVaesenBaseCharacter* Patient, int32 InjuryKey, bool bSurgery);

	UFUNCTION(Server, Reliable)
	void ServerSetFocus(bool bFocus);

	/** Server: the record's injuries, once, less what healed since they were saved; from then on they are saved as they change. */
	void ApplySavedInjuries();
	void MarkInjuriesChanged();
	void SaveInjuriesNow();

	/** Server: went down and nobody came. Out of the mystery: unconscious until it ends. It does not die. */
	void TakenOutOfMystery();

	bool bInjuriesRestored = false;
	bool bInjuriesChanged = false;
	FTimerHandle SaveInjuriesTimer;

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

	/** Riding: held to gallop. Optional: without it, Left Shift. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> GallopAction;

	/** Riding: between walking and trotting. Optional: without it, Left Ctrl. */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputAction> WalkAction;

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

	/**
	 * Where it is drawn: has one of the town's people cost no more than it must (Docs/Character-Creator.md, 6.2). The
	 * face rig only close by, coarser meshes, and fewer steps to its animation far off or out of sight.
	 */
	void TendBystander();
	float TendBystanderAt = 0.0f;
	/** Closer than this to the camera it has its face rig (cm). */
	static constexpr float BystanderNear = 600.0f;
	/** Closer than this it is animated every frame (cm). */
	static constexpr float BystanderSmooth = 1500.0f;
	/** First person: the owner's camera doesn't draw the MetaHuman's head and its grooms (they keep their shadow). */
	void ApplyMetaHumanHeadView();

private:
	/** Server: something the character has changed; it is saved shortly. */
	UFUNCTION()
	void MarkInventoryChanged();

	void SaveInventoryNow();

	// --- Riding ---

	UPROPERTY(ReplicatedUsing = OnRep_MountState)
	FVaesenMountState MountState;

	UFUNCTION()
	void OnRep_MountState();

	/** The player asked to get off. */
	UFUNCTION(Server, Reliable)
	void ServerDismount();

	/** Server to the player's machine, on getting on and off: face this way, exactly, so both steer from the same heading. */
	UFUNCTION(Client, Reliable)
	void ClientFace(float Yaw);

	/**
	 * Makes this machine's character and horse match MountState: seats the character (eyes, capsule, animation,
	 * movement) and puts the horse under it, plays the climb on or off, or undoes all that. Every machine, whenever
	 * MountState changes.
	 */
	void ApplyMount();

	/** Server: the climb down is over (or skipped): the character stands beside the horse, which is its own again. */
	void FinishDismount();

	/** Where the character's feet land getting off Horse on that side, and how they face (as the root bone: the mesh's facing). */
	FTransform GetDismountLanding(const AVaesenHorse* Horse, bool bRightSide) const;
	bool HasRoomToLand(const AVaesenHorse* Horse, const FTransform& Landing) const;

	float GetServerTime() const;

	/** What ApplyMount last seated the character on, and whether it is seated (the horse itself may be gone). */
	TWeakObjectPtr<AVaesenHorse> AppliedMount;
	bool bMountApplied = false;
	EVaesenRidePhase AppliedPhase = EVaesenRidePhase::OnFoot;
	float AppliedPhaseStart = -1.0f;

	/** The horse stands until the climb on is done. */
	FTimerHandle RideLockTimer;
	FTimerHandle DismountTimer;

	/** The horse just got off: character and horse pass through each other until they have stepped apart. */
	TWeakObjectPtr<AVaesenHorse> PartingHorse;

	// What the character had on foot, put back on getting off.
	float OnFootEyeHeight = 0.0f;
	float OnFootCapsuleRadius = 0.0f;
	UPROPERTY(Transient)
	TSubclassOf<UAnimInstance> OnFootAnimClass;

	/** How high the saddle lifts the camera now (glides to the mount's Rider Raise). Local player only. */
	float CameraRaise = 0.0f;
	float CameraBoomHeight = 0.0f;

	TWeakObjectPtr<USkeletalMeshComponent> MetaHumanBody;

	/** Whose inventory this is to the API. Kept here: by the time the character is destroyed its player state is gone. */
	FString SavedInventoryCharacterId;
	bool bInventoryChanged = false;
	FTimerHandle SaveInventoryTimer;
};
