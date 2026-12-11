#pragma once

#include "CoreMinimal.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenNpcMovementEditorLibrary.generated.h"

class UAnimSequence;
class UPoseSearchDatabase;
class UPoseSearchSchema;
class USkeletalMesh;

/** What Scripts/Editor/SetupNpcMovement.py needs that the editor's own scripting can't do. */
UCLASS()
class UVaesenNpcMovementEditorLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * Takes out of an animation what came with it from the sample project and means nothing here (notifies, sync
	 * markers, curves) and has its root bone move the character as it plays there.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|NPC Movement")
	static void CleanAnimation(UAnimSequence* Animation);

	/** How far Animation's root bone goes (X forward, Y right, in cm, as the mannequin faces) and turns (Z, degrees). */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|NPC Movement")
	static FVector MeasureRootMotion(const UAnimSequence* Animation);

	/**
	 * Makes (or remakes) the motion matching schema SchemaPath and the database DatabasePath of Animations for Mesh's
	 * skeleton.
	 */
	UFUNCTION(BlueprintCallable, Category = "Vaesen|NPC Movement")
	static UPoseSearchDatabase* CreateWalkDatabase(const FString& SchemaPath, const FString& DatabasePath, USkeletalMesh* Mesh, const TArray<UAnimSequence*>& Animations);
};
