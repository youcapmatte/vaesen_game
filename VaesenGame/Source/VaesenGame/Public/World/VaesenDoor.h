#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "VaesenDoor.generated.h"

class AVaesenPlayerCharacter;
class UStaticMeshComponent;
class UVaesenInteractionComponent;

/**
 * A door a player opens and shuts by interacting with it, unless it is locked.
 *
 * The actor stands at the hinge, on the floor, with its X along the shut door; the mesh (its own corner at the hinge)
 * turns OpenAngle about the hinge when the door opens. Whether it is open or locked is the server's to say and is
 * the same for everyone. The card says "Open", "Close" or "Locked".
 *
 * A door that nobody has touched costs the server nothing: it sleeps (net dormancy) until someone uses it.
 */
UCLASS()
class VAESENGAME_API AVaesenDoor : public AActor
{
	GENERATED_BODY()

public:
	AVaesenDoor();

	virtual void Tick(float DeltaSeconds) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** Server: opens or shuts it. A locked door stays shut. */
	UFUNCTION(BlueprintCallable, Category = "Door")
	void SetOpen(bool bNewOpen);

	/** Server: locks or unlocks it. Locking an open door shuts it. */
	UFUNCTION(BlueprintCallable, Category = "Door")
	void SetLocked(bool bNewLocked);

	UFUNCTION(BlueprintPure, Category = "Door")
	bool IsOpen() const { return bOpen; }

	UFUNCTION(BlueprintPure, Category = "Door")
	bool IsLocked() const { return bLocked; }

	UFUNCTION(BlueprintPure, Category = "Door")
	UStaticMeshComponent* GetDoorMesh() const { return DoorMesh; }

	/** What the card calls it, e.g. "Apoteket Kronan". Empty: "Door". */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Door")
	FText DoorName;

	/** How far it turns when it opens; the sign is the way it swings. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Door", meta = (Units = "Degrees"))
	float OpenAngle = 100.0f;

	/** How long it takes to swing. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Door", meta = (ClampMin = "0", Units = "s"))
	float SwingSeconds = 0.45f;

protected:
	virtual void BeginPlay() override;

	/** Server: a player used the door. */
	UFUNCTION()
	void OnUsed(AVaesenPlayerCharacter* Character);

	UFUNCTION()
	void OnRep_State();

	/** The card's text for how the door is now, and the swing started towards where it should be. */
	void ShowState();

	UPROPERTY(EditAnywhere, ReplicatedUsing = OnRep_State, Category = "Door")
	bool bOpen = false;

	UPROPERTY(EditAnywhere, ReplicatedUsing = OnRep_State, Category = "Door")
	bool bLocked = false;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Door")
	TObjectPtr<UStaticMeshComponent> DoorMesh;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Door")
	TObjectPtr<UVaesenInteractionComponent> InteractionComponent;

private:
	/** 0 shut .. 1 open, as it is drawn now. */
	float Swing = 0.0f;
};
