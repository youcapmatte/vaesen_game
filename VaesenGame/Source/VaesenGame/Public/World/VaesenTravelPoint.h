#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "VaesenTravelPoint.generated.h"

/**
 * A place in a map that takes a player to another world: the carriage at the castle gate that goes to Gruvbo.
 *
 * Standing within Radius of it for BoardSeconds boards it. The player's own client then asks the API to join the
 * world (POST /api/sessions/worlds/{WorldId}/travel) and travels there with the loading screen, exactly as Play does
 * from character select. Nothing happens on a server, and nothing for a player without a character.
 *
 * There is no prompt yet: a sign in the map says where to stand, and a line on screen counts down.
 *
 * With LeaveBox set it is the other way round: the point is the middle of a place, and being outside the box round it
 * boards. That is the castle's grounds, where whoever goes out through the gate or over the fence is on their way to
 * town. EnterBox is that turned round: being inside the box boards (the castle as it stands in the town).
 *
 * bQuick is for two places that are the same ground in two maps: no line on screen and no loading screen, only a dip
 * to black (UVaesenLoadingScreenSubsystem::TravelToServerQuick). PreloadMap is then loaded in the background as the
 * player comes near, and with bKeepPlace they arrive where they were (this place plus PlaceOffset, in the other map).
 */
UCLASS()
class VAESENGAME_API AVaesenTravelPoint : public AActor
{
	GENERATED_BODY()

public:
	AVaesenTravelPoint();

	virtual void Tick(float DeltaSeconds) override;

	/** The world to travel to, as the API names it ("gruvbo"). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	FString WorldId;

	/** What the place is called on screen ("Gruvbo"). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	FString DisplayName;

	/** How near a player must stand (cm). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	float Radius = 250.0f;

	/** How long they must stand there before it leaves (seconds). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	float BoardSeconds = 4.0f;

	/**
	 * Half the size (cm, along X and Y) of the place round this point that a player stays in. When set, Radius is not
	 * used: a player outside the box travels. Zero for a point to stand at.
	 */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	FVector2D LeaveBox = FVector2D::ZeroVector;

	/** As LeaveBox, but a player inside the box travels. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel")
	FVector2D EnterBox = FVector2D::ZeroVector;

	/** Nothing on screen but a dip to black, for as long as the travel is quick. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel|Quick")
	bool bQuick = false;

	/** The map of the world travelled to, loaded in the background when the player is near (with bQuick). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel|Quick", meta = (AllowedClasses = "/Script/Engine.World"))
	FSoftObjectPath PreloadMap;

	/**
	 * How near (cm, to the box's edge or to the point) the player must be for PreloadMap to be loaded. With LeaveBox
	 * it is not used: there the map is loaded when the player is under the open sky.
	 */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel|Quick")
	float PreloadWithin = 15000.0f;

	/** The player arrives where they were, facing as they did: asked of the other world's server. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel|Quick")
	bool bKeepPlace = false;

	/** What is added to a place in this map to get the same place in the other (cm). */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Travel|Quick")
	FVector PlaceOffset = FVector::ZeroVector;

private:
	void Leave();

	/** Loads PreloadMap when the player is near enough (looked at now and then, not every frame). */
	void PreloadWhenNear(const APawn& Pawn, float DeltaSeconds);
	void Say(const FString& Text, float Seconds) const;

	/** The line last shown, so the same one is not shown again every frame. */
	mutable FString Said;

	float Stood = 0.0f;
	bool bLeaving = false;
	float RetryIn = 0.0f;
	int32 Attempts = 0;
	float PreloadCheckIn = 0.0f;
	bool bPreloadAsked = false;
};
