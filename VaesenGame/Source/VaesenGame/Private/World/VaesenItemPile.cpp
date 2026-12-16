#include "World/VaesenItemPile.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Components/BoxComponent.h"
#include "Components/InstancedStaticMeshComponent.h"
#include "Engine/StaticMesh.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenItem.h"
#include "Net/UnrealNetwork.h"
#include "Npc/VaesenAffordanceComponent.h"

#define LOCTEXT_NAMESPACE "VaesenItemPile"

namespace VaesenItemPile
{
	/** How far in front of it an NPC stands (cm). */
	constexpr double StandOff = 90.0;

	UVaesenInventoryComponent* InventoryOf(const AVaesenBaseCharacter& Character)
	{
		// NPCs have the players' body, and with it an inventory, until they have one of their own.
		const AVaesenPlayerCharacter* const Body = Cast<AVaesenPlayerCharacter>(&Character);
		return Body ? Body->GetInventory() : nullptr;
	}
}

AVaesenItemPile::AVaesenItemPile()
{
	bReplicates = true;

	Space = CreateDefaultSubobject<UBoxComponent>(TEXT("Space"));
	RootComponent = Space;
	Space->SetCollisionEnabled(ECollisionEnabled::QueryOnly);
	Space->SetCollisionResponseToAllChannels(ECR_Ignore);
	Space->SetCollisionResponseToChannel(ECC_Visibility, ECR_Block);

	Items = CreateDefaultSubobject<UInstancedStaticMeshComponent>(TEXT("Items"));
	Items->SetupAttachment(RootComponent);
	Items->SetCollisionEnabled(ECollisionEnabled::NoCollision);

	InteractionComponent = CreateDefaultSubobject<UVaesenInteractionComponent>(TEXT("InteractionComponent"));
	InteractionComponent->SetupAttachment(RootComponent);
	InteractionComponent->bPlaceCardAboveOwner = true;

	// Facing the stack, from in front of it.
	for (TObjectPtr<UVaesenAffordanceComponent>* const Affordance : { &TakeAffordance, &PutAffordance })
	{
		*Affordance = CreateDefaultSubobject<UVaesenAffordanceComponent>(Affordance == &TakeAffordance ? TEXT("Take") : TEXT("Put"));
		(*Affordance)->SetupAttachment(RootComponent);
		(*Affordance)->SetRelativeLocationAndRotation(FVector(VaesenItemPile::StandOff, 0.0, 0.0), FRotator(0.0, 180.0, 0.0));
	}
}

void AVaesenItemPile::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenItemPile, Setup);
	DOREPLIFETIME(AVaesenItemPile, Count);
}

void AVaesenItemPile::SetUp(const FVaesenItemPileSetup& NewSetup)
{
	Setup = NewSetup;
}

void AVaesenItemPile::BeginPlay()
{
	Super::BeginPlay();

	InteractionComponent->OnInteract.AddDynamic(this, &AVaesenItemPile::OnUsed);
	InteractionComponent->OnBeginFocus.AddDynamic(this, &AVaesenItemPile::OnLookedAt);
	InteractionComponent->OnEndFocus.AddDynamic(this, &AVaesenItemPile::OnLookedAway);

	if (HasAuthority())
	{
		Setup.Capacity = FMath::Max(Setup.Capacity, 1);
		Count = FMath::Clamp(Setup.Count, 0, Setup.Capacity);

		TakeAffordance->Kind = Setup.TakeKind;
		TakeAffordance->Doing = Setup.TakeDoing;
		TakeAffordance->Done = Setup.TakeDone;
		TakeAffordance->Seconds = Setup.Seconds;
		TakeAffordance->CheckObject.BindWeakLambda(this, [this](const AVaesenBaseCharacter& Npc)
		{
			// One at a time: whoever carries one puts that away first.
			const UVaesenInventoryComponent* const Inventory = VaesenItemPile::InventoryOf(Npc);
			return Inventory && !Inventory->HasItem(Setup.Item.Get()) && CanTakeOne(*Inventory);
		});
		TakeAffordance->ActOnObject.BindWeakLambda(this, [this](AVaesenBaseCharacter& Npc)
		{
			return TakeOne(*VaesenItemPile::InventoryOf(Npc));
		});

		PutAffordance->Kind = Setup.PutKind;
		PutAffordance->Doing = Setup.PutDoing;
		PutAffordance->Done = Setup.PutDone;
		PutAffordance->Seconds = Setup.Seconds;
		PutAffordance->CheckObject.BindWeakLambda(this, [this](const AVaesenBaseCharacter& Npc)
		{
			const UVaesenInventoryComponent* const Inventory = VaesenItemPile::InventoryOf(Npc);
			return Inventory && CanPutOne(*Inventory);
		});
		PutAffordance->ActOnObject.BindWeakLambda(this, [this](AVaesenBaseCharacter& Npc)
		{
			return PutOne(*VaesenItemPile::InventoryOf(Npc));
		});
	}

	Show();
}

bool AVaesenItemPile::CanTakeOne(const UVaesenInventoryComponent& Inventory) const
{
	const UClass* const ItemClass = Setup.Item.Get();
	return ItemClass && Count > 0 && Inventory.HasRoomFor(GetDefault<UVaesenItem>(ItemClass));
}

bool AVaesenItemPile::CanPutOne(const UVaesenInventoryComponent& Inventory) const
{
	return Setup.Item.Get() && Count < Setup.Capacity && Inventory.HasItem(Setup.Item.Get());
}

bool AVaesenItemPile::TakeOne(UVaesenInventoryComponent& Inventory)
{
	if (!HasAuthority() || !CanTakeOne(Inventory) || Inventory.TryAddItemOfClass(Setup.Item.Get(), 1).AmountGiven < 1)
	{
		return false;
	}
	SetCount(Count - 1);
	return true;
}

bool AVaesenItemPile::PutOne(UVaesenInventoryComponent& Inventory)
{
	if (!HasAuthority() || !CanPutOne(Inventory) || Inventory.RemoveItemsOfClass(Setup.Item.Get(), 1) < 1)
	{
		return false;
	}
	SetCount(Count + 1);
	return true;
}

void AVaesenItemPile::OnUsed(AVaesenPlayerCharacter* Character)
{
	UVaesenInventoryComponent* const Inventory = Character ? Character->GetInventory() : nullptr;
	if (Inventory && !PutOne(*Inventory))
	{
		TakeOne(*Inventory);
	}
}

void AVaesenItemPile::OnLookedAt(AVaesenPlayerCharacter* Character)
{
	LookedAtBy = Character;
	if (UVaesenInventoryComponent* const Inventory = Character ? Character->GetInventory() : nullptr)
	{
		Inventory->OnInventoryUpdated.AddUniqueDynamic(this, &AVaesenItemPile::ShowAction);
	}
	ShowAction();
}

void AVaesenItemPile::OnLookedAway(AVaesenPlayerCharacter* Character)
{
	if (UVaesenInventoryComponent* const Inventory = Character ? Character->GetInventory() : nullptr)
	{
		Inventory->OnInventoryUpdated.RemoveDynamic(this, &AVaesenItemPile::ShowAction);
	}
	LookedAtBy.Reset();
}

void AVaesenItemPile::SetCount(int32 NewCount)
{
	Count = NewCount;
	Show();
}

void AVaesenItemPile::OnRep_Setup()
{
	Show();
}

void AVaesenItemPile::OnRep_Count()
{
	Show();
}

FTransform AVaesenItemPile::PlaceOf(int32 Index, const FVector& Size) const
{
	if (Setup.bInRow)
	{
		// On its edge, its spine to whoever looks: what was its thickness is now along the shelf.
		const double Along = (Index - (Setup.Capacity - 1) * 0.5) * (Size.Z + 0.6);
		return FTransform(FRotator(0.0, 0.0, 90.0), FVector(0.0, Along, Size.Y * 0.5));
	}
	// A pile no one squared up, the same for everyone.
	const double Turned = FMath::Fmod(Index * 37.0, 30.0) - 15.0;
	return FTransform(FRotator(0.0, Turned, 0.0), FVector(0.0, 0.0, (Index + 0.5) * Size.Z));
}

void AVaesenItemPile::Show()
{
	// Not in until the game is: the class may still have to be loaded, on a client too.
	const UClass* const ItemClass = Setup.Item.LoadSynchronous();
	const UVaesenItem* const Item = ItemClass ? GetDefault<UVaesenItem>(ItemClass) : nullptr;
	if (!Item || !Item->PickupMesh)
	{
		return;
	}

	const FVector Scale = Item->PickupScale;
	const FVector Size = Item->PickupMesh->GetBoundingBox().GetSize() * Scale;
	if (Items->GetStaticMesh() != Item->PickupMesh)
	{
		Items->SetStaticMesh(Item->PickupMesh);
	}
	Items->ClearInstances();
	FBox Room(ForceInit);
	for (int32 Index = 0; Index < FMath::Max(Setup.Capacity, 1); ++Index)
	{
		FTransform Place = PlaceOf(Index, Size);
		Room += FBox::BuildAABB(FVector::ZeroVector, Size * 0.5).TransformBy(Place);
		if (Index < Count)
		{
			Place.SetScale3D(Scale);
			Items->AddInstance(Place);
		}
	}

	// The actor stands at the foot of the items, and the box about its own middle: it is made to reach as far down.
	Space->SetBoxExtent(FVector(FMath::Max(Room.Max.X, -Room.Min.X), FMath::Max(Room.Max.Y, -Room.Min.Y), Room.Max.Z));

	InteractionComponent->SetInteractableName(FText::FromString(Setup.Name));
	InteractionComponent->SetQuantity(Count);
	ShowAction();
}

void AVaesenItemPile::ShowAction()
{
	const AVaesenPlayerCharacter* const Character = LookedAtBy.Get();
	const UVaesenInventoryComponent* const Inventory = Character ? Character->GetInventory() : nullptr;
	if (!Inventory)
	{
		return;
	}
	InteractionComponent->SetActionText(CanPutOne(*Inventory) ? LOCTEXT("Put", "Put back") : CanTakeOne(*Inventory) ? LOCTEXT("Take", "Take")
		: Count > 0 ? LOCTEXT("NoRoom", "No room to carry it") : LOCTEXT("Empty", "Empty"));
}

#undef LOCTEXT_NAMESPACE
