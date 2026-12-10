#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "Kismet/BlueprintFunctionLibrary.h"
#include "VaesenSight.generated.h"

class AVaesenBaseCharacter;

/**
 * On a vaesen, or on anything only the Sight shows (a clue, a trace): how well it is hidden from those without it
 * (Docs/Stats-And-Injuries.md). A hook for the vaesen and the clues to come; nothing in the game hides anything by
 * it yet.
 */
UCLASS(ClassGroup = (Vaesen), meta = (BlueprintSpawnableComponent))
class VAESENGAME_API UVaesenGlamourComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	/** How strong the glamour is, on the scale of the Sight (1 to 10). A character whose Sight is at least this sees through it. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Sight", meta = (ClampMin = "0", ClampMax = "10"))
	float GlamourStrength = 3.0f;

	/** For a clue: the Sight it takes to notice it at all, whatever the glamour. 0: none. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Sight", meta = (ClampMin = "0", ClampMax = "10"))
	float RequiredSight = 0.0f;
};

UCLASS()
class VAESENGAME_API UVaesenSightLibrary : public UBlueprintFunctionLibrary
{
	GENERATED_BODY()

public:
	/**
	 * How far the observer's Sight falls short of the target's glamour: 0 or less, it is seen as it is; more, by so
	 * much it is hidden (for the vaesen's look, sound and what it can do unseen to scale by). A target with no glamour: 0.
	 */
	UFUNCTION(BlueprintPure, Category = "Vaesen|Sight")
	static float GetSightGap(const AVaesenBaseCharacter* Observer, const AActor* Target);

	/** Whether the observer's Sight is enough to notice the target (its RequiredSight). */
	UFUNCTION(BlueprintPure, Category = "Vaesen|Sight")
	static bool HasRequiredSight(const AVaesenBaseCharacter* Observer, const AActor* Target);

	/**
	 * Server: the observer looks at the target with the Sight, on purpose. It costs Composure, more the stronger the
	 * glamour is against the observer's Sight, and in pain it takes concentration. Returns whether the target is seen.
	 */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Sight")
	static bool UseSight(AVaesenBaseCharacter* Observer, const AActor* Target);
};
