#pragma once

#include "CoreMinimal.h"
#include "Items/VaesenItem.h"
#include "VaesenLibraryBook.generated.h"

/** A book of the castle's library, for shelving. A plain one: nothing to read in it (UVaesenReadableItem is for that). */
UCLASS()
class VAESENGAME_API UVaesenLibraryBook : public UVaesenItem
{
	GENERATED_BODY()

public:
	UVaesenLibraryBook();
};
