#include "UI/Inventory/VaesenItemDetailsWidget.h"

#include "Blueprint/WidgetTree.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/Button.h"
#include "Components/Image.h"
#include "Components/PanelWidget.h"
#include "Components/TextBlock.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenAmmoItem.h"
#include "Items/VaesenArmorItem.h"
#include "Items/VaesenItem.h"
#include "Items/VaesenPouchItem.h"
#include "Items/VaesenReadableItem.h"
#include "Items/VaesenWeaponItem.h"
#include "UI/Inventory/VaesenItemTooltipWidget.h"
#include "UI/Nexus/NexusWidgets.h"

#define LOCTEXT_NAMESPACE "VaesenItemDetails"

void UVaesenItemDetailsWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	if (UseButton)
	{
		UseButton->OnClicked.AddDynamic(this, &UVaesenItemDetailsWidget::HandleUseClicked);
	}
	if (DropButton)
	{
		DropButton->OnClicked.AddDynamic(this, &UVaesenItemDetailsWidget::HandleDropClicked);
	}
	Refresh();
}

void UVaesenItemDetailsWidget::SetSlot(UVaesenInventoryComponent* InInventory, int32 InSlotIndex)
{
	Inventory = InInventory;
	SlotIndex = InSlotIndex;
	Refresh();
}

UVaesenItem* UVaesenItemDetailsWidget::GetItem() const
{
	return Inventory.IsValid() ? Inventory->GetItemAt(SlotIndex) : nullptr;
}

UVaesenInventoryComponent* UVaesenItemDetailsWidget::GetPlayerInventory() const
{
	const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
	return Character ? Character->GetInventory() : nullptr;
}

TArray<TPair<FText, FText>> UVaesenItemDetailsWidget::GetStats(const UVaesenItem* Item)
{
	TArray<TPair<FText, FText>> Stats;
	if (!Item)
	{
		return Stats;
	}

	FNumberFormattingOptions OneDecimal;
	OneDecimal.MinimumFractionalDigits = 0;
	OneDecimal.MaximumFractionalDigits = 1;

	if (const UVaesenWeaponItem* Weapon = Cast<UVaesenWeaponItem>(Item))
	{
		Stats.Emplace(LOCTEXT("Damage", "Damage"), FText::AsNumber(Weapon->Damage));
		Stats.Emplace(Weapon->WeaponType == EVaesenWeaponType::Melee ? LOCTEXT("Reach", "Reach") : LOCTEXT("Range", "Range"),
			FText::Format(LOCTEXT("Metres", "{0} m"), FText::AsNumber(Weapon->Range / 100.0f, &OneDecimal)));
		if (Weapon->WeaponType == EVaesenWeaponType::Firearm)
		{
			Stats.Emplace(LOCTEXT("Magazine", "Shots"), FText::AsNumber(Weapon->MagazineSize));
		}
		if (Weapon->bTwoHanded)
		{
			Stats.Emplace(LOCTEXT("Hands", "Hands"), LOCTEXT("TwoHands", "Both"));
		}
	}
	if (const UVaesenArmorItem* Armor = Cast<UVaesenArmorItem>(Item); Armor && Armor->Protection > 0)
	{
		Stats.Emplace(LOCTEXT("Protection", "Protection"), FText::AsNumber(Armor->Protection));
	}
	if (const UVaesenAmmoItem* Ammo = Cast<UVaesenAmmoItem>(Item); Ammo && Ammo->DamageBonus != 0)
	{
		Stats.Emplace(LOCTEXT("DamageBonus", "Damage bonus"), FText::AsNumber(Ammo->DamageBonus));
	}
	if (const UVaesenReadableItem* Readable = Cast<UVaesenReadableItem>(Item); Readable && Readable->Pages.Num() > 1)
	{
		Stats.Emplace(LOCTEXT("Pages", "Pages"), FText::AsNumber(Readable->Pages.Num()));
	}
	if (const UVaesenPouchItem* Pouch = Cast<UVaesenPouchItem>(Item))
	{
		Stats.Emplace(LOCTEXT("Holds", "Holds"), FText::Format(LOCTEXT("OutOf", "{0} / {1}"), FText::AsNumber(Pouch->GetUsedPouchSlots()), FText::AsNumber(Pouch->PouchSlots)));
	}

	if (Item->GetMaxStack() > 1)
	{
		Stats.Emplace(LOCTEXT("Stack", "Stack"), FText::Format(LOCTEXT("OutOf", "{0} / {1}"), FText::AsNumber(Item->GetQuantity()), FText::AsNumber(Item->GetMaxStack())));
	}
	if (const float Weight = Item->GetStackWeight(); Weight > 0.0f)
	{
		Stats.Emplace(LOCTEXT("Weight", "Weight"), FText::Format(LOCTEXT("Kilos", "{0} kg"), FText::AsNumber(Weight, &OneDecimal)));
	}
	if (Item->SlotSize != 1)
	{
		Stats.Emplace(LOCTEXT("Slots", "Slots"), FText::AsNumber(Item->SlotSize));
	}
	if (Item->Value > 0)
	{
		Stats.Emplace(LOCTEXT("Value", "Value"), FText::AsNumber(Item->Value));
	}
	return Stats;
}

void UVaesenItemDetailsWidget::Refresh()
{
	const UVaesenItem* Item = GetItem();

	if (ItemContent)
	{
		ItemContent->SetVisibility(Item ? ESlateVisibility::SelfHitTestInvisible : ESlateVisibility::Collapsed);
	}
	if (EmptyText)
	{
		EmptyText->SetVisibility(Item ? ESlateVisibility::Collapsed : ESlateVisibility::HitTestInvisible);
	}
	if (!Item)
	{
		return;
	}

	const auto SetLine = [](UTextBlock* Line, const FText& Text)
	{
		if (Line)
		{
			Line->SetText(Text);
			Line->SetVisibility(Text.IsEmpty() ? ESlateVisibility::Collapsed : ESlateVisibility::HitTestInvisible);
		}
	};
	SetLine(NameText, Item->ItemName);
	SetLine(TypeText, UVaesenItemTooltipWidget::GetCategoryText(Item));
	SetLine(DescriptionText, Item->Description);

	if (PreviewImage)
	{
		if (Item->Thumbnail)
		{
			PreviewImage->SetBrushFromTexture(Item->Thumbnail);
		}
		PreviewImage->SetVisibility(Item->Thumbnail ? ESlateVisibility::HitTestInvisible : ESlateVisibility::Collapsed);
	}

	if (StatsBox)
	{
		StatsBox->ClearChildren();
		for (const TPair<FText, FText>& Stat : GetStats(Item))
		{
			UNexusStatRow* Row = WidgetTree->ConstructWidget<UNexusStatRow>();
			Row->SetStat(Stat.Key, Stat.Value);
			StatsBox->AddChild(Row);
		}
	}

	const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
	const bool bHasUse = !Item->UseActionText.IsEmpty();
	if (UseButton)
	{
		UseButton->SetVisibility(bHasUse ? ESlateVisibility::Visible : ESlateVisibility::Collapsed);
		UseButton->SetIsEnabled(bHasUse && Character && Item->CanUse(Character));
	}
	if (UseButtonText)
	{
		UseButtonText->SetText(Item->UseActionText);
	}
	if (DropButton)
	{
		DropButton->SetIsEnabled(Item->bCanBeDropped);
	}
}

void UVaesenItemDetailsWidget::UseItem()
{
	const UVaesenItem* Item = GetItem();
	const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
	UVaesenInventoryComponent* PlayerInventory = GetPlayerInventory();
	if (Item && Character && PlayerInventory && Item->CanUse(Character))
	{
		PlayerInventory->RequestUseItem(Inventory.Get(), SlotIndex);
	}
}

void UVaesenItemDetailsWidget::DropItem()
{
	const UVaesenItem* Item = GetItem();
	UVaesenInventoryComponent* PlayerInventory = GetPlayerInventory();
	if (Item && PlayerInventory && Item->bCanBeDropped)
	{
		PlayerInventory->RequestDropItem(Inventory.Get(), SlotIndex);
	}
}

void UVaesenItemDetailsWidget::HandleUseClicked()
{
	UseItem();
}

void UVaesenItemDetailsWidget::HandleDropClicked()
{
	DropItem();
}

#undef LOCTEXT_NAMESPACE
