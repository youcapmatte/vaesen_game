#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "VaesenAnimal.generated.h"

class APawn;
class APlayerState;
class UMaterialInterface;
class USceneComponent;
class UStaticMeshComponent;

UENUM(BlueprintType)
enum class EVaesenAnimalKind : uint8
{
	Cat,
	Dog,
	Hen,
	/** On the squares; flutters off a little way when walked into. */
	Pigeon,
	/** Along the quays; shy and quick. */
	Rat,
	/** Grazing, or (bTethered) tied up outside an inn. */
	Horse,
	Cow,
	Sheep,
};

/** What an animal is doing; the same on every machine. */
UENUM(BlueprintType)
enum class EVaesenAnimalMood : uint8
{
	Resting,
	Wandering,
	/** Stopped, looking at someone. */
	Watching,
	/** Coming over to someone it likes. */
	Approaching,
	/** With someone it likes: a cat winds round their legs, a dog sits by them. */
	Greeting,
	Fleeing,
	GoingHome,
};

/**
 * One stretch of an animal's way: from a place to a place at a pace, begun at a time on the server's clock. Where the
 * animal is at any moment follows from it alone, so every machine has the animal in exactly the same place without
 * the server sending where it is.
 */
USTRUCT()
struct FVaesenAnimalMove
{
	GENERATED_BODY()

	UPROPERTY()
	FVector From = FVector::ZeroVector;

	UPROPERTY()
	FVector Goal = FVector::ZeroVector;

	/** cm/s. */
	UPROPERTY()
	float Pace = 0.0f;

	/** Server world seconds; 0 before the first one. */
	UPROPERTY()
	double StartedAt = 0.0;

	/** The way it faces once it is there. */
	UPROPERTY()
	float RestYaw = 0.0f;
};

/**
 * A cat, a dog, a hen, a pigeon, a rat or a beast at pasture: there to be seen, not to be used. Nobody can touch, harm
 * or own one. (Cats and dogs have the most to them; hens, pigeons and rats only keep out of the way, and horses,
 * cattle and sheep graze and move off from what comes too fast.)
 *
 * Each has a temperament of its own, worked out from Seed and the same every time: how bold it is (a shy one runs
 * from further off), how friendly (a friendly one comes over to someone walking calmly), how curious (how far off it
 * stops to look) and how lively (how much it wanders). And it remembers people: standing or walking quietly near it
 * wins its trust, running at it loses it. A trusted player can come nearer before it runs, and a cat or dog that
 * would not come to a stranger comes to them. A carriage at speed sends them all off.
 *
 * It keeps to a range round where it was put (Home), and goes back when it has strayed.
 *
 * The server decides (a few times a second, and only with a player within sight); it sends the stretch the animal is
 * on and its mood, and every machine places the animal from that. It walks straight lines over open ground: a wall
 * in the way shortens the stretch, and a drop or a climb too steep is not taken.
 *
 * Grey-box blocks for now: Mood, IsMoving and Kind are there for a real model's animation.
 */
UCLASS()
class VAESENGAME_API AVaesenAnimal : public AActor
{
	GENERATED_BODY()

public:
	AVaesenAnimal();

	virtual void Tick(float DeltaSeconds) override;
	virtual void OnConstruction(const FTransform& Transform) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Animal")
	EVaesenAnimalKind Kind = EVaesenAnimalKind::Cat;

	/** Tied up: it shifts about on the spot and goes nowhere. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Animal")
	bool bTethered = false;

	/** Its temperament and colour: the same animal every time for the same number. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Animal")
	int32 Seed = 1;

	UFUNCTION(BlueprintPure, Category = "Animal")
	EVaesenAnimalMood GetMood() const { return Mood; }

	UFUNCTION(BlueprintPure, Category = "Animal")
	bool IsMoving() const { return bMoving; }

	// Temperament, 0..1 each (from Seed).
	UFUNCTION(BlueprintPure, Category = "Animal")
	float GetBoldness() const { return Bold; }

	UFUNCTION(BlueprintPure, Category = "Animal")
	float GetFriendliness() const { return Friendly; }

protected:
	virtual void BeginPlay() override;

private:
	/** Sizes and places the blocks for Kind, and colours them by Seed. */
	void Shape();

	/** Works the temperament out from Seed. */
	void Temper();

	/** Where the animal is at this time on the server's clock. */
	FVector PlaceAt(double Now, bool& bOutMoving) const;

	double ServerNow() const;

	// --- Server ---

	void Think(double Now, float Elapsed);

	/** Sets out for Goal (shortened by what is in the way). False if there is no going that way. */
	bool SetOut(const FVector& Here, FVector Goal, float Pace, EVaesenAnimalMood NewMood, double Now);

	/** Stays where it is, facing Yaw. */
	void Stay(const FVector& Here, float Yaw, EVaesenAnimalMood NewMood, double Now);

	/** The ground under this point, if there is any. */
	bool GroundAt(FVector& Point) const;

	float& TrustIn(const APawn* Pawn);

	UPROPERTY(Replicated)
	FVaesenAnimalMove Move;

	UPROPERTY(Replicated)
	EVaesenAnimalMood Mood = EVaesenAnimalMood::Resting;

	UPROPERTY(VisibleAnywhere, Category = "Animal")
	TObjectPtr<USceneComponent> Visual;

	UPROPERTY(VisibleAnywhere, Category = "Animal")
	TObjectPtr<UStaticMeshComponent> Body;

	UPROPERTY(VisibleAnywhere, Category = "Animal")
	TObjectPtr<UStaticMeshComponent> Head;

	UPROPERTY(VisibleAnywhere, Category = "Animal")
	TObjectPtr<UStaticMeshComponent> Tail;

	UPROPERTY(VisibleAnywhere, Category = "Animal")
	TArray<TObjectPtr<UStaticMeshComponent>> Legs;

	UPROPERTY()
	TArray<TObjectPtr<UMaterialInterface>> Coats;

	// Temperament.
	float Bold = 0.5f;
	float Friendly = 0.5f;
	float Curious = 0.5f;
	float Lively = 0.5f;

	// What the kind is like.
	float WalkPace = 90.0f;
	float RunPace = 600.0f;
	float Range = 1500.0f;
	float Leash = 2500.0f;

	bool bMoving = false;

	// Server only.
	FVector Home = FVector::ZeroVector;
	FRandomStream Dice;
	double ArriveAt = 0.0;
	double NextIdleAt = 0.0;
	double ScaredAt = -100.0;
	double ThoughtAt = 0.0;
	TMap<TWeakObjectPtr<const APlayerState>, float> Trust;
};
