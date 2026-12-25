#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenGreyboxLibrary.generated.h"

class UMaterial;
class UMaterialExpression;
class UMaterialInterface;
class UMaterialParameterCollection;
class UStaticMesh;
class UTexture2D;
class UWorld;
class AActor;

/**
 * Makes assets out of what a script worked out, for grey-box maps too big to be built from stretched cubes
 * (Scripts/Editor/CreateUppsalaGreybox.py): the editor's own scripting can place meshes and textures but not make them
 * from numbers.
 */
UCLASS()
class UVaesenGreyboxLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * Makes (or makes anew) a static mesh asset from a .vmsh file: "VMSH", the number of corners (int32), then for
	 * each corner its place in centimetres (3 floats), its normal (3 floats) and its colour (4 bytes, as on screen).
	 * Every three corners are a triangle, front face as Unreal has it. The colour ends up as the vertex colour.
	 *
	 * bCollide: the mesh stops players exactly as it looks (its triangles are its collision, from both sides), so a
	 * house with a doorway can be walked into. Returns null (and logs why) if the file doesn't fit.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static UStaticMesh* CreateStaticMeshFromFile(const FString& File, const FString& PackagePath, UMaterialInterface* Material, bool bCollide);

	/** Makes (or makes anew) a square texture asset from raw pixels: Size x Size, 4 bytes each (blue, green, red, alpha), row by row. */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static UTexture2D* CreateTextureFromFile(const FString& File, const FString& PackagePath, int32 Size, bool bTile = false);

	/**
	 * Makes (or finds) a material parameter collection with a scalar of each of these names, 0 to begin with: what a
	 * map's ambience tells its materials the hour and the weather through.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static UMaterialParameterCollection* CreateParameterCollection(const FString& PackagePath, const TArray<FName>& Scalars);

	/** Adds a node to Material that reads the scalar called Name from Collection. */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static UMaterialExpression* AddCollectionParameter(UMaterial* Material, UMaterialParameterCollection* Collection, FName Name, int32 X, int32 Y);

	/**
	 * Keeps every actor of the open level in a file of its own (__ExternalActors__), as a level must that is to be put
	 * inside a World Partition map. Safe to call again.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static bool KeepActorsInOwnFiles(UWorld* World);

	/**
	 * Deletes the files of actors that are no longer in the open level: a headless rebuild leaves them behind, and
	 * they would come back as copies. Only for a level that is loaded whole (not World Partition). Returns how many.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static int32 DeleteLeftoverActorFiles(UWorld* World);

	/** Puts a level into the open World Partition map, its actors streamed and cooked as that map's own. Null if it can't be. */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static AActor* PlaceLevel(UWorld* World, const FString& LevelPath, const FVector& Location);

	/**
	 * Puts one mesh in many places as a single actor that draws them together: a town's trees. They stop nobody. Beyond
	 * StillFrom centimetres their materials no longer move them, as nobody would see it, and beyond GoneFrom (unless 0) they
	 * are not drawn. Null if there is nothing to place.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static AActor* PlaceMany(UWorld* World, UStaticMesh* Mesh, const TArray<FTransform>& Places, int32 StillFrom, int32 GoneFrom = 0);

	/**
	 * Has a mesh never fall back on its last shape for far away when that is only a few crossed cards (no more triangles than
	 * said), as the plants out of packs do. Returns whether it changed anything: save the mesh then.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|Greybox")
	static bool DropLastCards(UStaticMesh* Mesh, int32 Triangles);
};
