#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenLandscapeLibrary.generated.h"

class ALandscape;
class ALandscapeProxy;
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

	/**
	 * Has a landscape take over from its material which grass grows on it. The game only grows what was saved with the
	 * landscape, so do this, and save it, when its material's grass has changed. Returns how many of its pieces grow any.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Landscape")
	static int32 LearnGrass(ALandscapeProxy* Landscape);

	/** Has grass grow and textures sharpen as if somebody looked from there for some seconds, though no window shows it. */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Landscape")
	static void LookFrom(FVector Location, float Seconds);
};
