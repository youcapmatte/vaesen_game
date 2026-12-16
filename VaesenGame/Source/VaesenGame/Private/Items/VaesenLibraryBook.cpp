#include "Items/VaesenLibraryBook.h"

#include "Engine/StaticMesh.h"
#include "UObject/ConstructorHelpers.h"

#define LOCTEXT_NAMESPACE "VaesenLibraryBook"

UVaesenLibraryBook::UVaesenLibraryBook()
{
	// Grey-box: a book-sized block until there is a model.
	static ConstructorHelpers::FObjectFinder<UStaticMesh> Cube(TEXT("/Engine/BasicShapes/Cube.Cube"));
	PickupMesh = Cube.Object;
	PickupScale = FVector(0.17, 0.24, 0.04);
	ItemName = LOCTEXT("Name", "Library book");
	Description = LOCTEXT("Description", "It belongs on a shelf in the library of Castle Gyllencreutz.");
	Weight = 0.8f;
}

#undef LOCTEXT_NAMESPACE
