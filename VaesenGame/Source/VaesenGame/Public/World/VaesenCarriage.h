#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Character.h"
#include "VaesenCarriage.generated.h"

class APlayerState;
class UCameraComponent;
class USpringArmComponent;
struct FInputActionValue;
class AVaesenPlayerCharacter;
class UMaterialInterface;
class USceneComponent;
class UStaticMesh;
class UStaticMeshComponent;
class UVaesenInteractionComponent;

/**
 * What a carriage looks like, as grey-box blocks: a hollow cab with a doorway on each side and two benches facing each
 * other, the driver's box in front of it, four wheels and a horse between the shafts. Shared by the carriage that is
 * driven (AVaesenCarriage) and the one that stands at a stand (AVaesenCarriageStand).
 *
 * The carriage's middle is at the origin, on the ground, and it faces along X. Nothing of it stops anyone: the blocks
 * only take the interaction trace (and the carriage's capsule is what is in the way).
 */
struct FVaesenCarriageLook
{
	/** How many can sit: the driver (seat 0) and four in the cab. */
	static constexpr int32 SeatCount = 5;

	/** Finds the shapes and colours. Call in a constructor. */
	FVaesenCarriageLook();

	/** Builds the blocks under Parent. Call in the constructor of Owner. */
	void Build(AActor* Owner, USceneComponent* Parent);

	/** Where a character's middle is in each seat, facing the way it sits (relative to the carriage). */
	static FTransform SeatPlace(int32 Seat);

	TArray<TObjectPtr<UStaticMeshComponent>> Wheels;

private:
	UStaticMeshComponent* Block(AActor* Owner, USceneComponent* Parent, const TCHAR* Name, UStaticMesh* Shape, UMaterialInterface* Look,
		const FVector& Middle, const FVector& Size, const FRotator& Turned = FRotator::ZeroRotator);

	UStaticMesh* Cube = nullptr;
	UStaticMesh* Cylinder = nullptr;
	UMaterialInterface* Wood = nullptr;
	UMaterialInterface* Roof = nullptr;
	UMaterialInterface* Dark = nullptr;
	UMaterialInterface* Iron = nullptr;
};

/**
 * A carriage a player drives through the town, and others ride in.
 *
 * Interacting with the driver's box takes the reins (seat 0): the player then possesses the carriage, and their
 * character sits fastened on the box (AVaesenPlayerCharacter::SetSeat) until they step down with jump, when they
 * possess it again. Interacting with the cab takes a seat inside (1-4): passengers keep their own character, camera
 * and inventory, and step down with jump too.
 *
 * Driving: forward goes the way the carriage faces (back: slowly backwards), and the carriage turns towards where
 * the camera looks, while it rolls; left and right turn the camera. It is a character, so it walks the ground, takes
 * slopes and kerbs, answers the driver's keys at once and is smooth on every other machine. The input actions are
 * the player character's own (its Blueprint has them).
 *
 * A carriage nobody has sat in for EmptyLifetime goes away. They come from AVaesenCarriageStand.
 *
 * Sitting has no animation yet: riders stand at their seats. AVaesenPlayerCharacter::IsSeated is there for the
 * animation Blueprint.
 */
UCLASS()
class VAESENGAME_API AVaesenCarriage : public ACharacter
{
	GENERATED_BODY()

public:
	AVaesenCarriage();

	virtual void Tick(float DeltaSeconds) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** Where the character in this seat is fastened. */
	USceneComponent* GetSeat(int32 Seat) const;

	/** Server: Character steps down, to beside the carriage. */
	void Leave(AVaesenPlayerCharacter* Character);

	/** Whether anyone sits in it. */
	bool HasRiders() const;

	/** Server: who took it from a stand; taking another sends this one away. */
	TWeakObjectPtr<APlayerState> Hirer;

	/** Fastest: a horse at a gallop (about 47 km/h). A trot is 400, a canter 700. */
	UPROPERTY(EditDefaultsOnly, Category = "Carriage", meta = (Units = "cm/s"))
	float TopSpeed = 1300.0f;

	/** How fast it turns at speed. */
	UPROPERTY(EditDefaultsOnly, Category = "Carriage", meta = (Units = "deg/s"))
	float TurnRate = 50.0f;

	/** How long an empty carriage stays where it was left. */
	UPROPERTY(EditDefaultsOnly, Category = "Carriage", meta = (Units = "s"))
	float EmptyLifetime = 600.0f;

protected:
	virtual void BeginPlay() override;
	virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;
	virtual void SetupPlayerInputComponent(UInputComponent* PlayerInputComponent) override;

	void Move(const FInputActionValue& Value);
	void Look(const FInputActionValue& Value);
	void Zoom(const FInputActionValue& Value);
	void StepDown();

	/** The driver steps down. */
	UFUNCTION(Server, Reliable)
	void ServerStepDown();

	UPROPERTY(VisibleAnywhere, Category = "Camera")
	TObjectPtr<USpringArmComponent> CameraBoom;

	UPROPERTY(VisibleAnywhere, Category = "Camera")
	TObjectPtr<UCameraComponent> FollowCamera;

	UFUNCTION()
	void OnDriveUsed(AVaesenPlayerCharacter* Character);

	UFUNCTION()
	void OnRideUsed(AVaesenPlayerCharacter* Character);

	/** Server: seats Character in the first free of these seats. */
	void Take(AVaesenPlayerCharacter* Character, int32 FirstSeat, int32 LastSeat);

	/** The driver's box: "Drive". */
	UPROPERTY(VisibleAnywhere, Category = "Carriage")
	TObjectPtr<UVaesenInteractionComponent> DriveInteraction;

	/** The cab: "Ride". */
	UPROPERTY(VisibleAnywhere, Category = "Carriage")
	TObjectPtr<UVaesenInteractionComponent> RideInteraction;

	UPROPERTY(VisibleAnywhere, Category = "Carriage")
	TArray<TObjectPtr<USceneComponent>> Seats;

	UPROPERTY()
	TArray<TObjectPtr<UStaticMeshComponent>> Wheels;

	/** Who sits where (seat 0 drives); null for a free seat. */
	UPROPERTY(Replicated)
	TArray<TObjectPtr<AVaesenPlayerCharacter>> Riders;

private:
	double EmptySince = 0.0;
};

/**
 * Where carriages are had: one stands here, and interacting with it brings a carriage of the player's own onto the
 * row of places ahead of it (along the stand's X). A player has one carriage at a time: taking a new one sends the
 * old one away, unless someone sits in it.
 */
UCLASS()
class VAESENGAME_API AVaesenCarriageStand : public AActor
{
	GENERATED_BODY()

public:
	AVaesenCarriageStand();

	/** How many places there are ahead of the stand for new carriages. */
	UPROPERTY(EditAnywhere, Category = "Carriage")
	int32 Places = 6;

	/** From one place to the next. */
	UPROPERTY(EditAnywhere, Category = "Carriage", meta = (Units = "cm"))
	float PlaceSpacing = 750.0f;

	/** The most carriages in the world at once; past it the one longest empty goes. */
	UPROPERTY(EditAnywhere, Category = "Carriage")
	int32 MostCarriages = 60;

protected:
	virtual void BeginPlay() override;

	UFUNCTION()
	void OnUsed(AVaesenPlayerCharacter* Character);

	UPROPERTY(VisibleAnywhere, Category = "Carriage")
	TObjectPtr<UVaesenInteractionComponent> InteractionComponent;
};
