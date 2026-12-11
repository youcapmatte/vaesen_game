#pragma once

#include "CoreMinimal.h"
#include "Engine/DataAsset.h"
#include "VaesenNpcMovementSet.generated.h"

class UAnimSequence;
class UPoseSearchDatabase;

/** One animation that turns the body on the spot. */
USTRUCT(BlueprintType)
struct FVaesenNpcTurn
{
	GENERATED_BODY()

	/** Turns the root bone as it plays. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Turn")
	TObjectPtr<UAnimSequence> Animation;

	/** How far it turns: degrees, right is positive. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Turn")
	float Angle = 90.0f;
};

/**
 * The animations an NPC stands, turns and walks with (Docs/NPC-Movement.md), made by Scripts/Editor/SetupNpcMovement.py
 * from Epic's Game Animation Sample. Which one the game uses: UVaesenSettings::NpcMovement.
 */
UCLASS(BlueprintType)
class VAESENGAME_API UVaesenNpcMovementSet : public UDataAsset
{
	GENERATED_BODY()

public:
	/** Standing, looping. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Standing")
	TObjectPtr<UAnimSequence> Idle;

	/** Played now and then while standing with nobody to attend to: shifting weight, looking about. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Standing")
	TArray<TObjectPtr<UAnimSequence>> IdleBreaks;

	/** Turning on the spot, both ways. The one nearest to the turn wanted is played, and scaled to fit it. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Standing")
	TArray<FVaesenNpcTurn> Turns;

	/** Walking: setting off, walking on, curving and stopping, searched every frame for the pose that fits best. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Walking")
	TObjectPtr<UPoseSearchDatabase> Walk;

	/** Those in Walk that end standing: once the body has stopped, such a one is played to its end. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Walking")
	TArray<TObjectPtr<UAnimSequence>> Stops;
};
