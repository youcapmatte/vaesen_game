#pragma once

#include "CoreMinimal.h"
#include "Engine/StaticMeshActor.h"
#include "GameFramework/Actor.h"
#include "VaesenTownLife.generated.h"

class AExponentialHeightFog;
class UAudioComponent;
class UMaterialInstanceDynamic;
class UMaterialParameterCollection;
class UPointLightComponent;
class URotatingMovementComponent;
class USceneComponent;
class USoundBase;
class UStaticMesh;
class UStaticMeshComponent;
class UTexture2D;

/**
 * The hour and the weather as the town shows them, each 0..1 unless said. The same on every machine: worked out from
 * the world's clock (AVaesenWorldTime) and the weather's time (AVaesenGameState), with nothing else sent for it.
 */
struct FVaesenTownState
{
	/** 0..24. */
	float Hour = 12.0f;
	/** Dark: 1 from dusk to dawn. Street lamps and windows are lit by it. */
	float Night = 0.0f;
	/** How far the night has gone, for the windows that go dark one by one: 0 at dusk, 1 in the small hours. */
	float Late = 0.0f;
	/** How much the chimneys smoke: most at breakfast and at supper. */
	float Smoke = 0.7f;
	/** Mist on the river: at dawn, and in fog. */
	float Mist = 0.0f;
	/** Some nights, in the small hours: lights over the meadows and a fiddle by the weir. */
	float Uncanny = 0.0f;
	float Rain = 0.0f;
	float Snow = 0.0f;
	float Fog = 0.0f;
	float Wind = 0.5f;
};

/**
 * One in a map: tells the map's materials the hour and the weather (through Collection, a material parameter
 * collection with a scalar for each of FVaesenTownState's names, and Roost), and does what a material cannot:
 *
 *   - lights the street lamps nearest the camera (LampPlaces: a real light at each would be hundreds),
 *   - keeps the rain and the snow (sheets of mesh) round the camera, and thickens the map's fog,
 *   - finds what is overhead round the camera, so that neither falls indoors (Roofs, read by their materials),
 *   - plays the rain and the wind,
 *   - on the server, starts the world's clock if nobody else has: a day every DayLengthMinutes. Maps everyone shares
 *     have the time of the server's region from the start (AVaesenGameState), and a mystery's comes from its engine,
 *     so this is only for a mystery whose engine does not answer.
 *
 * Everything but the last is on the players' machines only.
 */
UCLASS()
class VAESENGAME_API AVaesenTownAmbience : public AActor
{
	GENERATED_BODY()

public:
	AVaesenTownAmbience();

	virtual void Tick(float DeltaSeconds) override;

	/** The map's ambience, or null. Keep what it returns: it looks through the map's actors. */
	static AVaesenTownAmbience* Get(const UWorld* World);

	/** The hour and the weather now, in this world. */
	static FVaesenTownState Compute(const UWorld* World, bool bWinter);

	const FVaesenTownState& GetState() const { return State; }

	UPROPERTY(EditAnywhere, Category = "Ambience")
	TObjectPtr<UMaterialParameterCollection> Collection;

	/** Where the street lamps' lanterns are. */
	UPROPERTY(EditAnywhere, Category = "Ambience")
	TArray<FVector> LampPlaces;

	UPROPERTY(EditAnywhere, Category = "Ambience")
	TObjectPtr<UStaticMesh> RainMesh;

	UPROPERTY(EditAnywhere, Category = "Ambience")
	TObjectPtr<UStaticMesh> SnowMesh;

	UPROPERTY(EditAnywhere, Category = "Ambience")
	TObjectPtr<USoundBase> RainSound;

	UPROPERTY(EditAnywhere, Category = "Ambience")
	TObjectPtr<USoundBase> WindSound;

	/** What falls is snow, not rain. */
	UPROPERTY(EditAnywhere, Category = "Ambience")
	bool bWinter = false;

	/** Real minutes to an in-world day, for the clock this starts when the map has no other. */
	UPROPERTY(EditAnywhere, Category = "Ambience", meta = (ClampMin = "1"))
	float DayLengthMinutes = 120.0f;

	/** The hour that clock starts at. */
	UPROPERTY(EditAnywhere, Category = "Ambience")
	float StartHour = 8.0f;

protected:
	virtual void BeginPlay() override;

private:
	void StartClock();
	void PlaceLampLights(const FVector& Eye);
	void FindRoofs(const FVector& Eye);
	void FindRoof(const FIntPoint& Cell, const FVector& Eye);

	UPROPERTY(VisibleAnywhere, Category = "Ambience")
	TObjectPtr<UStaticMeshComponent> Rain;

	UPROPERTY(VisibleAnywhere, Category = "Ambience")
	TObjectPtr<UStaticMeshComponent> Snow;

	UPROPERTY(VisibleAnywhere, Category = "Ambience")
	TObjectPtr<UAudioComponent> RainAudio;

	UPROPERTY(VisibleAnywhere, Category = "Ambience")
	TObjectPtr<UAudioComponent> WindAudio;

	UPROPERTY(VisibleAnywhere, Category = "Ambience")
	TArray<TObjectPtr<UPointLightComponent>> LampLights;

	/**
	 * How high the topmost thing is (metres) over each square of the ground round the camera. A square's place in it is
	 * its place in the world, wrapped round, so nothing moves in it when the camera does.
	 */
	UPROPERTY(Transient)
	TObjectPtr<UTexture2D> Roofs;

	TArray<FFloat16> RoofHeights;
	/** Which square of the world each of RoofHeights is for. */
	TArray<FIntPoint> RoofCells;
	FIntPoint RoofsMiddle = FIntPoint(MAX_int32, MAX_int32);
	bool bRoofsMissing = true;
	int32 NextRoof = 0;

	FVaesenTownState State;
	TWeakObjectPtr<AExponentialHeightFog> Fog;
	float FogDensity = -1.0f;
	bool bLookedForFog = false;
	double LampsPlacedAt = -10.0;
	FTimerHandle ClockTimer;
};

UENUM(BlueprintType)
enum class EVaesenSoundMode : uint8
{
	/** Goes on for as long as its hours last. */
	Loop,
	/** A clock's bell: strikes the hour, as many strokes as it is. */
	Strike,
	/** A bell rung at the hours in Hours. */
	Ring,
	/** A few at a time, every so often: a smith at the anvil. */
	NowAndThen,
};

/**
 * A place a sound comes from: a bell in its tower, a smithy, an inn. Heard within Radius, between FromHour and ToHour
 * of the world's clock. On the players' machines only, and the same on each (bells strike the world's hours).
 *
 * Without a Sound it is silent: the map's script gives it the sound of its name when there is one.
 */
UCLASS()
class VAESENGAME_API AVaesenSoundSpot : public AActor
{
	GENERATED_BODY()

public:
	AVaesenSoundSpot();

	virtual void Tick(float DeltaSeconds) override;

	UPROPERTY(EditAnywhere, Category = "Sound")
	TObjectPtr<USoundBase> Sound;

	UPROPERTY(EditAnywhere, Category = "Sound")
	EVaesenSoundMode Mode = EVaesenSoundMode::Loop;

	/** For Ring: the hours it is rung at. */
	UPROPERTY(EditAnywhere, Category = "Sound")
	TArray<int32> Hours;

	UPROPERTY(EditAnywhere, Category = "Sound")
	float FromHour = 0.0f;

	UPROPERTY(EditAnywhere, Category = "Sound")
	float ToHour = 24.0f;

	/** How far it is heard. */
	UPROPERTY(EditAnywhere, Category = "Sound", meta = (Units = "cm"))
	float Radius = 3000.0f;

	UPROPERTY(EditAnywhere, Category = "Sound")
	float Volume = 1.0f;

	/** Only on the nights that are not as they should be (FVaesenTownState::Uncanny). */
	UPROPERTY(EditAnywhere, Category = "Sound")
	bool bUncannyOnly = false;

protected:
	virtual void BeginPlay() override;

private:
	void Stroke();

	/** Several, so that one stroke of a bell rings on under the next. */
	UPROPERTY(VisibleAnywhere, Category = "Sound")
	TArray<TObjectPtr<UAudioComponent>> Voices;

	TWeakObjectPtr<AVaesenTownAmbience> Ambience;
	int32 LastHour = -1;
	int32 Pending = 0;
	int32 NextVoice = 0;
	double NextAt = 0.0;
};

UENUM(BlueprintType)
enum class EVaesenMoverKind : uint8
{
	Train,
	Steamboat,
};

/**
 * Something that runs to a timetable along a line: the train through the station, the steamboat up to the harbour.
 * Every Period seconds (of the server's time, so every player sees it in the same place) it comes in along Path,
 * slows to a stop StopAt along it, waits, and goes on to the end, or with bReturns back the way it came. It whistles
 * coming in and setting off.
 *
 * To look at and to hear: it is on the players' machines only, and nothing can be run over by it or ride on it.
 */
UCLASS()
class VAESENGAME_API AVaesenPathMover : public AActor
{
	GENERATED_BODY()

public:
	AVaesenPathMover();

	virtual void Tick(float DeltaSeconds) override;

	UPROPERTY(EditAnywhere, Category = "Mover")
	EVaesenMoverKind Kind = EVaesenMoverKind::Train;

	UPROPERTY(EditAnywhere, Category = "Mover")
	TArray<FVector> Path;

	/** How far along the path it stops. */
	UPROPERTY(EditAnywhere, Category = "Mover", meta = (Units = "cm"))
	float StopAt = 0.0f;

	UPROPERTY(EditAnywhere, Category = "Mover", meta = (Units = "cm/s"))
	float Speed = 1500.0f;

	UPROPERTY(EditAnywhere, Category = "Mover", meta = (Units = "s"))
	float StopSeconds = 60.0f;

	/** From one coming to the next. */
	UPROPERTY(EditAnywhere, Category = "Mover", meta = (Units = "s"))
	float Period = 600.0f;

	UPROPERTY(EditAnywhere, Category = "Mover")
	bool bReturns = false;

	/** The whistle. */
	UPROPERTY(EditAnywhere, Category = "Mover")
	TObjectPtr<USoundBase> Sound;

protected:
	virtual void BeginPlay() override;

private:
	/** A part that follows the path by itself (the engine, each carriage), and how far behind the front it is. */
	USceneComponent* AddCar(float Behind);
	void AddBlock(USceneComponent* Car, UStaticMesh* Shape, const TCHAR* Look, const FVector& Middle, const FVector& Size, const FRotator& Turned = FRotator::ZeroRotator);
	bool PlaceOn(double Distance, FVector& OutPlace, FRotator& OutFacing) const;

	UPROPERTY(VisibleAnywhere, Category = "Mover")
	TObjectPtr<UAudioComponent> Whistle;

	UPROPERTY()
	TArray<TObjectPtr<USceneComponent>> Cars;

	TArray<float> Behinds;
	TArray<double> Lengths;
	double LastTime = -1.0;
};

/** A mesh that turns and turns: the mill's wheel. */
UCLASS()
class VAESENGAME_API AVaesenSpinner : public AStaticMeshActor
{
	GENERATED_BODY()

public:
	AVaesenSpinner();

	/** Degrees a second, about its own Y. */
	UPROPERTY(EditAnywhere, Category = "Spinner")
	float Rate = 15.0f;

protected:
	virtual void BeginPlay() override;

	UPROPERTY(VisibleAnywhere, Category = "Spinner")
	TObjectPtr<URotatingMovementComponent> Turning;
};

/**
 * A light with a flame in it: a lamp indoors, a lantern over an inn's door, a smith's forge. It flickers, and is
 * brighter by night than by day. No shadows, but for one that lights a house (bIndoors).
 */
UCLASS()
class VAESENGAME_API AVaesenFlameLight : public AActor
{
	GENERATED_BODY()

public:
	AVaesenFlameLight();

	virtual void Tick(float DeltaSeconds) override;
	virtual void OnConstruction(const FTransform& Transform) override;

	/** Without a unit: 625 to a candela. */
	UPROPERTY(EditAnywhere, Category = "Flame")
	float Intensity = 250.0f;

	UPROPERTY(EditAnywhere, Category = "Flame", meta = (Units = "cm"))
	float Radius = 600.0f;

	/** A forge: redder, and it leaps more. */
	UPROPERTY(EditAnywhere, Category = "Flame")
	bool bForge = false;

	/** Lights a house: by day it is the daylight that the painted windows do not let in. Its light stops at the walls, and
	 *  it is out when seen from afar. */
	UPROPERTY(EditAnywhere, Category = "Flame")
	bool bIndoors = false;

protected:
	virtual void BeginPlay() override;

	UPROPERTY(VisibleAnywhere, Category = "Flame")
	TObjectPtr<UPointLightComponent> Light;

private:
	/** Makes the light as the properties say; in the editor too, so that a map looks as it is played. */
	void Kindle();

	TWeakObjectPtr<AVaesenTownAmbience> Ambience;
	float Own = 0.0f;
};
