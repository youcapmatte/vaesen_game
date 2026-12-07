#include "Inventory/VaesenInventorySave.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Dom/JsonObject.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Inventory/VaesenQuickSlotComponent.h"
#include "Items/VaesenEquippableItem.h"
#include "Items/VaesenItem.h"
#include "Items/VaesenPouchItem.h"
#include "Serialization/JsonSerializer.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenInventorySave, Log, All);

namespace
{
	TSharedRef<FJsonObject> StackToJson(const UVaesenItem& Item)
	{
		const TSharedRef<FJsonObject> Stack = MakeShared<FJsonObject>();
		Stack->SetStringField(TEXT("item"), Item.GetClass()->GetPathName());
		Stack->SetNumberField(TEXT("quantity"), Item.GetQuantity());
		if (const UVaesenPouchItem* const Pouch = Cast<UVaesenPouchItem>(&Item))
		{
			TArray<TSharedPtr<FJsonValue>> Contents;
			for (const UVaesenItem* Inner : Pouch->GetContents())
			{
				if (Inner)
				{
					Contents.Add(MakeShared<FJsonValueObject>(StackToJson(*Inner)));
				}
			}
			Stack->SetArrayField(TEXT("contents"), Contents);
		}
		return Stack;
	}

	/** The item class a saved path names, or null (logged) if there is no such item any more. */
	TSubclassOf<UVaesenItem> SavedItemClass(const FString& Path)
	{
		UClass* const Class = Path.IsEmpty() ? nullptr : LoadClass<UVaesenItem>(nullptr, *Path, nullptr, LOAD_NoWarn | LOAD_Quiet);
		if (!Class && !Path.IsEmpty())
		{
			UE_LOG(LogVaesenInventorySave, Warning, TEXT("A saved item is of a kind that no longer exists and is left out: %s"), *Path);
		}
		return Class;
	}

	void RestoreStacks(UVaesenInventoryComponent& Inventory, const TArray<TSharedPtr<FJsonValue>>& Stacks, UVaesenPouchItem* Pouch)
	{
		for (const TSharedPtr<FJsonValue>& Value : Stacks)
		{
			const TSharedPtr<FJsonObject>* Stack = nullptr;
			if (!Value.IsValid() || !Value->TryGetObject(Stack))
			{
				continue;
			}
			const TSubclassOf<UVaesenItem> ItemClass = SavedItemClass((*Stack)->GetStringField(TEXT("item")));
			int32 Quantity = 1;
			(*Stack)->TryGetNumberField(TEXT("quantity"), Quantity);
			UVaesenItem* const Item = Inventory.RestoreStack(ItemClass, Quantity, Pouch);

			// A pouch inside a pouch isn't a thing: only a stack in the slots can hold more.
			const TArray<TSharedPtr<FJsonValue>>* Contents = nullptr;
			if (UVaesenPouchItem* const Restored = Pouch ? nullptr : Cast<UVaesenPouchItem>(Item); Restored && (*Stack)->TryGetArrayField(TEXT("contents"), Contents))
			{
				RestoreStacks(Inventory, *Contents, Restored);
			}
		}
	}
}

FString VaesenInventorySave::ToJson(const AVaesenPlayerCharacter& Character)
{
	const TSharedRef<FJsonObject> Root = MakeShared<FJsonObject>();

	TArray<TSharedPtr<FJsonValue>> Carried;
	if (const UVaesenInventoryComponent* const Inventory = Character.GetInventory())
	{
		for (const UVaesenItem* Item : Inventory->GetSlots())
		{
			if (Item)
			{
				Carried.Add(MakeShared<FJsonValueObject>(StackToJson(*Item)));
			}
		}
	}
	Root->SetArrayField(TEXT("carried"), Carried);

	TArray<TSharedPtr<FJsonValue>> Equipped;
	if (const UVaesenEquipmentComponent* const Equipment = Character.GetEquipment())
	{
		for (const FVaesenEquippedItem& Each : Equipment->GetEquippedItems())
		{
			if (Each.Item)
			{
				const TSharedRef<FJsonObject> Entry = MakeShared<FJsonObject>();
				Entry->SetStringField(TEXT("slot"), StaticEnum<EVaesenEquipmentSlot>()->GetNameStringByValue(static_cast<int64>(Each.Slot)));
				Entry->SetStringField(TEXT("item"), Each.Item->GetClass()->GetPathName());
				Equipped.Add(MakeShared<FJsonValueObject>(Entry));
			}
		}
	}
	Root->SetArrayField(TEXT("equipped"), Equipped);

	TArray<TSharedPtr<FJsonValue>> Keys;
	if (const UVaesenQuickSlotComponent* const QuickSlots = Character.GetQuickSlots())
	{
		for (const TSubclassOf<UVaesenItem>& ItemClass : QuickSlots->GetSlots())
		{
			Keys.Add(ItemClass ? TSharedPtr<FJsonValue>(MakeShared<FJsonValueString>(ItemClass->GetPathName())) : TSharedPtr<FJsonValue>(MakeShared<FJsonValueNull>()));
		}
	}
	Root->SetArrayField(TEXT("quickSlots"), Keys);

	FString Json;
	FJsonSerializer::Serialize(Root, TJsonWriterFactory<>::Create(&Json));
	return Json;
}

void VaesenInventorySave::Restore(AVaesenPlayerCharacter& Character, const FJsonObject& Saved)
{
	UVaesenInventoryComponent* const Inventory = Character.GetInventory();
	UVaesenEquipmentComponent* const Equipment = Character.GetEquipment();
	UVaesenQuickSlotComponent* const QuickSlots = Character.GetQuickSlots();
	if (!Character.HasAuthority() || !Inventory || !Equipment || !QuickSlots)
	{
		return;
	}

	// What a new character is given goes: the saved belongings are all it has.
	Inventory->ClearAll();
	Equipment->ClearAll();

	// Worn first: a worn bag decides how many quick keys there are.
	const TArray<TSharedPtr<FJsonValue>>* Equipped = nullptr;
	if (Saved.TryGetArrayField(TEXT("equipped"), Equipped))
	{
		for (const TSharedPtr<FJsonValue>& Value : *Equipped)
		{
			const TSharedPtr<FJsonObject>* Entry = nullptr;
			if (Value.IsValid() && Value->TryGetObject(Entry))
			{
				const TSubclassOf<UVaesenItem> ItemClass = SavedItemClass((*Entry)->GetStringField(TEXT("item")));
				if (ItemClass && ItemClass->IsChildOf(UVaesenEquippableItem::StaticClass()))
				{
					Equipment->EquipNew(TSubclassOf<UVaesenEquippableItem>(ItemClass.Get()));
				}
			}
		}
	}

	const TArray<TSharedPtr<FJsonValue>>* Carried = nullptr;
	if (Saved.TryGetArrayField(TEXT("carried"), Carried))
	{
		RestoreStacks(*Inventory, *Carried, nullptr);
	}

	TArray<TSubclassOf<UVaesenItem>> Keys;
	const TArray<TSharedPtr<FJsonValue>>* SavedKeys = nullptr;
	if (Saved.TryGetArrayField(TEXT("quickSlots"), SavedKeys))
	{
		for (const TSharedPtr<FJsonValue>& Value : *SavedKeys)
		{
			FString Path;
			Keys.Add(Value.IsValid() && Value->TryGetString(Path) ? SavedItemClass(Path) : nullptr);
		}
	}
	QuickSlots->RestoreSlots(Keys);
}
