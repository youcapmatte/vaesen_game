#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenLandscapeLibrary.generated.h"

class ALandscape;
class UMaterialInterface;

/**
 * Makes a real landscape from heights a script worked out, for the grey-box maps (Scripts/Editor): the editor's own
 * scripting can change a landscape but not make one. What comes out is an ordinary landscape, so it can be sculpted
 * and painted by hand afterwards.
 */
UCLASS()
class UVaesenLandscapeLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * Makes a square landscape in the level open in the editor.
	 *
	 * HeightFile is raw 16-bit heights (little endian, row by row from the corner at Location, x first), one for
	 * each corner point: Components * 63 + 1 points along each side. A height is (value - 32768) * Scale.Z / 128
	 * centimetres above Location. Scale.X and Scale.Y are the centimetres between points.
	 *
	 * Returns null (and logs why) if the file doesn't fit.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Landscape")
	static ALandscape* CreateLandscapeFromHeights(const FString& HeightFile, int32 Components, FVector Location, FVector Scale, UMaterialInterface* Material);
};
