#pragma once

#include "CoreMinimal.h"

class AVaesenPlayerCharacter;
class FJsonObject;

/**
 * A player character's belongings as the API keeps them between plays (the character record's "inventory"): the
 * stacks carried in order (a pouch with what's in it), what is worn or held by slot, and the kind of item on each
 * quick key. An item is named by its class path; the API doesn't know what the items are. Server only.
 */
namespace VaesenInventorySave
{
	/** What the character has now. */
	VAESENGAME_API FString ToJson(const AVaesenPlayerCharacter& Character);

	/**
	 * Replaces what the character has with what was saved. An item whose class no longer exists is left out and
	 * logged; gaps between stacks aren't kept.
	 */
	VAESENGAME_API void Restore(AVaesenPlayerCharacter& Character, const FJsonObject& Saved);
}
