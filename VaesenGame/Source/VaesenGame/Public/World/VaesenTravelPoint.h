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
 * town.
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

private:
	void Leave();
	void Say(const FString& Text, float Seconds) const;

	/** The line last shown, so the same one is not shown again every frame. */
	mutable FString Said;

	float Stood = 0.0f;
	bool bLeaving = false;
	float RetryIn = 0.0f;
	int32 Attempts = 0;
};
