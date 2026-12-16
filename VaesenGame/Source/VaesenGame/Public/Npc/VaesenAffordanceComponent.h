#pragma once

#include "Components/SceneComponent.h"
#include "CoreMinimal.h"
#include "VaesenAffordanceComponent.generated.h"

class AVaesenBaseCharacter;

/**
 * Something an object offers an NPC to do: a book pile offers "take-book", a shelf "shelve-book"
 * (Docs/NPC-Affordances.md). Not the mystery engine's affordanceId, which is a spot at a place.
 *
 * Where the component is, is where the NPC stands, facing the way it faces. The object decides what doing it means: it
 * binds CanPerform and Perform. Server only; nothing of this replicates. Players use the same object through its
 * UVaesenInteractionComponent, and both end in the same functions of the object.
 */
UCLASS(ClassGroup = (Vaesen), meta = (BlueprintSpawnableComponent))
class VAESENGAME_API UVaesenAffordanceComponent : public USceneComponent
{
	GENERATED_BODY()

public:
	DECLARE_DELEGATE_RetVal_OneParam(bool, FCheck, const AVaesenBaseCharacter& /*Npc*/);
	DECLARE_DELEGATE_RetVal_OneParam(bool, FAct, AVaesenBaseCharacter& /*Npc*/);

	/** What it offers, as routines ask for it, e.g. "take-book". Many objects can offer the same. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Affordance")
	FName Kind;

	/** What someone doing it is doing, for the AI and the log: "taking a book from the pile". Nothing secret. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Affordance")
	FString Doing;

	/** The same once done, for what the NPC remembers having done: "took a book from the pile". Empty: not kept. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Affordance")
	FString Done;

	/** How long it takes (seconds). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Affordance", meta = (ClampMin = "0", Units = "s"))
	float Seconds = 3.0f;

	/** Whether the object allows it now. Unbound: always. */
	FCheck CheckObject;

	/** Does it to the object; false when it could not be done after all. Unbound: nothing happens, and that's fine. */
	FAct ActOnObject;

	/** Whether this NPC could do it now: the object allows it, and nobody else is at it. */
	bool CanPerform(const AVaesenBaseCharacter& Npc) const;

	/** Keeps it for this NPC until Release. False when it can't be done now. */
	bool Reserve(AVaesenBaseCharacter& Npc);

	/** Lets go of it, if it was this NPC's. */
	void Release(const AVaesenBaseCharacter& Npc);

	/** Does it. False when it couldn't be, e.g. because a player took the last one meanwhile. */
	bool Perform(AVaesenBaseCharacter& Npc);

private:
	/** Whoever it is kept for. Someone who is gone keeps nothing. */
	TWeakObjectPtr<const AVaesenBaseCharacter> User;
};
