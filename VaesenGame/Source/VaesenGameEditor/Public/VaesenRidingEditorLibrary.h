#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenRidingEditorLibrary.generated.h"

class UAnimSequence;
class UBlendSpace;
class USkeleton;

/**
 * Makes the riding blend spaces for Scripts/Editor/SetupHorseRiding.py: the editor's own scripting can make a blend
 * space but not put samples in one. What comes out is an ordinary blend space, to open and adjust by hand.
 */
UCLASS()
class UVaesenRidingEditorLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * Makes (or remakes) the blend space AssetPath (e.g. /Game/Vaesen/Animations/Riding/BS_HorseRide) on Skeleton:
	 * ground speed across from MinSpeed to MaxSpeed, turning up from -1 (left) to 1 (right), with Animations[i] at
	 * Positions[i] (X speed, Y turning). Returns null (and logs why) if a sample doesn't fit.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Riding")
	static UBlendSpace* CreateRidingBlendSpace(const FString& AssetPath, USkeleton* Skeleton, const TArray<UAnimSequence*>& Animations, const TArray<FVector2D>& Positions, float MinSpeed, float MaxSpeed);
};
