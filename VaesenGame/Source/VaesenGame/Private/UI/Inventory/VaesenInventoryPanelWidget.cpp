#include "UI/Inventory/VaesenInventoryPanelWidget.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Components/TextBlock.h"
#include "Components/UniformGridPanel.h"
#include "Components/UniformGridSlot.h"
#include "Components/WrapBox.h"
#include "Items/VaesenAmmoItem.h"
#include "Items/VaesenConsumableItem.h"
#include "Items/VaesenEquippableItem.h"
#include "Items/VaesenIngredientItem.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenItem.h"
#include "UI/Inventory/VaesenInventorySlotWidget.h"
#include "UI/Inventory/VaesenItemDragDropOperation.h"
#include "UI/Nexus/NexusWidgets.h"

#define LOCTEXT_NAMESPACE "VaesenInventoryPanel"

void UVaesenInventoryPanelWidget::SetInventory(UVaesenInventoryComponent* InInventory)
{
	if (Inventory == InInventory)
	{
		Refresh();
		return;
	}

	if (Inventory)
	{
		Inventory->OnInventoryUpdated.RemoveDynamic(this, &UVaesenInventoryPanelWidget::Refresh);
	}
	Inventory = InInventory;
	SelectedIndex = INDEX_NONE;
	if (Inventory)
	{
		Inventory->OnInventoryUpdated.AddUniqueDynamic(this, &UVaesenInventoryPanelWidget::Refresh);
	}
	RebuildSlots();
	Refresh();
}

void UVaesenInventoryPanelWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	if (FilterAllButton)         { FilterAllButton->OnClicked.AddDynamic(this, &UVaesenInventoryPanelWidget::HandleFilterAll); }
	if (FilterEquipmentButton)   { FilterEquipmentButton->OnClicked.AddDynamic(this, &UVaesenInventoryPanelWidget::HandleFilterEquipment); }
	if (FilterConsumablesButton) { FilterConsumablesButton->OnClicked.AddDynamic(this, &UVaesenInventoryPanelWidget::HandleFilterConsumables); }
	if (FilterMaterialsButton)   { FilterMaterialsButton->OnClicked.AddDynamic(this, &UVaesenInventoryPanelWidget::HandleFilterMaterials); }
	if (FilterQuestButton)       { FilterQuestButton->OnClicked.AddDynamic(this, &UVaesenInventoryPanelWidget::HandleFilterQuest); }
	ApplyFilterButtons();
}

void UVaesenInventoryPanelWidget::SetFilter(EVaesenItemFilter InFilter)
{
	if (Filter != InFilter)
	{
		Filter = InFilter;
		ApplyFilterButtons();
		Refresh();
	}
}

void UVaesenInventoryPanelWidget::ApplyFilterButtons()
{
	const TPair<UNexusButton*, EVaesenItemFilter> Buttons[] = {
		{ FilterAllButton, EVaesenItemFilter::All }, { FilterEquipmentButton, EVaesenItemFilter::Equipment },
		{ FilterConsumablesButton, EVaesenItemFilter::Consumables }, { FilterMaterialsButton, EVaesenItemFilter::Materials },
		{ FilterQuestButton, EVaesenItemFilter::Quest }
	};
	for (const TPair<UNexusButton*, EVaesenItemFilter>& Button : Buttons)
	{
		if (Button.Key)
		{
			Button.Key->SetSelected(Button.Value == Filter);
		}
	}
}

void UVaesenInventoryPanelWidget::HandleFilterAll()         { SetFilter(EVaesenItemFilter::All); }
void UVaesenInventoryPanelWidget::HandleFilterEquipment()   { SetFilter(EVaesenItemFilter::Equipment); }
void UVaesenInventoryPanelWidget::HandleFilterConsumables() { SetFilter(EVaesenItemFilter::Consumables); }
void UVaesenInventoryPanelWidget::HandleFilterMaterials()   { SetFilter(EVaesenItemFilter::Materials); }
void UVaesenInventoryPanelWidget::HandleFilterQuest()       { SetFilter(EVaesenItemFilter::Quest); }

bool UVaesenInventoryPanelWidget::MatchesFilter(const UVaesenItem* Item, EVaesenItemFilter InFilter)
{
	if (!Item)
	{
		return InFilter == EVaesenItemFilter::All;
	}
	switch (InFilter)
	{
	case EVaesenItemFilter::Equipment:   return Item->IsA<UVaesenEquippableItem>();
	case EVaesenItemFilter::Consumables: return Item->IsA<UVaesenConsumableItem>() || Item->IsA<UVaesenAmmoItem>();
	case EVaesenItemFilter::Materials:   return Item->IsA<UVaesenIngredientItem>();
	case EVaesenItemFilter::Quest:       return Item->bQuestItem;
	default:                             return true;
	}
}

UVaesenItem* UVaesenInventoryPanelWidget::GetSelectedItem() const
{
	return Inventory ? Inventory->GetItemAt(SelectedIndex) : nullptr;
}

void UVaesenInventoryPanelWidget::SetSelectedIndex(int32 InSlotIndex)
{
	SelectedIndex = Inventory && Inventory->GetItemAt(InSlotIndex) ? InSlotIndex : INDEX_NONE;
	ApplySelection();
}

void UVaesenInventoryPanelWidget::ApplySelection()
{
	for (UVaesenInventorySlotWidget* SlotWidget : SlotWidgets)
	{
		SlotWidget->SetSelected(SelectedIndex != INDEX_NONE && SlotWidget->GetSlotIndex() == SelectedIndex);
	}
}

void UVaesenInventoryPanelWidget::HandleSlotPressed(UVaesenInventorySlotWidget* SlotWidget)
{
	// An empty slot: nothing is selected any more.
	SetSelectedIndex(SlotWidget->GetSlotIndex());
	OnSelectionChanged.Broadcast(this);
}

TArray<int32> UVaesenInventoryPanelWidget::GetShownIndices() const
{
	TArray<int32> Indices;
	if (!Inventory)
	{
		return Indices;
	}
	if (Filter == EVaesenItemFilter::All)
	{
		const int32 CellCount = GetCellCount();
		Indices.Reserve(CellCount);
		for (int32 SlotIndex = 0; SlotIndex < CellCount; ++SlotIndex)
		{
			Indices.Add(SlotIndex);
		}
		return Indices;
	}
	const TArray<UVaesenItem*>& Positions = Inventory->GetSlots();
	for (int32 SlotIndex = 0; SlotIndex < Positions.Num(); ++SlotIndex)
	{
		if (Positions[SlotIndex] && MatchesFilter(Positions[SlotIndex], Filter))
		{
			Indices.Add(SlotIndex);
		}
	}
	return Indices;
}

void UVaesenInventoryPanelWidget::SetQuickTransferTarget(UVaesenInventoryComponent* Target)
{
	QuickTransferTarget = Target;
	for (UVaesenInventorySlotWidget* SlotWidget : SlotWidgets)
	{
		SlotWidget->SetQuickTransferTarget(Target);
	}
}

void UVaesenInventoryPanelWidget::NativeDestruct()
{
	if (Inventory)
	{
		Inventory->OnInventoryUpdated.RemoveDynamic(this, &UVaesenInventoryPanelWidget::Refresh);
	}
	Super::NativeDestruct();
}

void UVaesenInventoryPanelWidget::RebuildSlots()
{
	SlotWidgets.Reset();
	ShownIndices.Reset();
	if (!SlotGrid && !SlotWrap)
	{
		return;
	}
	if (SlotGrid)
	{
		SlotGrid->ClearChildren();
	}
	if (SlotWrap)
	{
		SlotWrap->ClearChildren();
	}
	if (!Inventory || !SlotWidgetClass)
	{
		return;
	}

	ShownIndices = GetShownIndices();
	for (int32 Cell = 0; Cell < ShownIndices.Num(); ++Cell)
	{
		UVaesenInventorySlotWidget* SlotWidget = CreateWidget<UVaesenInventorySlotWidget>(GetOwningPlayer(), SlotWidgetClass);
		SlotWidget->SetSlot(Inventory, ShownIndices[Cell]);
		SlotWidget->SetQuickTransferTarget(QuickTransferTarget.Get());
		SlotWidget->OnPressed.BindUObject(this, &UVaesenInventoryPanelWidget::HandleSlotPressed);
		if (SlotWrap)
		{
			SlotWrap->AddChildToWrapBox(SlotWidget);
		}
		else
		{
			SlotGrid->AddChildToUniformGrid(SlotWidget, Cell / Columns, Cell % Columns);
		}
		SlotWidgets.Add(SlotWidget);
	}
	ApplySelection();
}

int32 UVaesenInventoryPanelWidget::GetCellCount() const
{
	if (!Inventory)
	{
		return 0;
	}

	const TArray<UVaesenItem*>& Positions = Inventory->GetSlots();
	int32 Gaps = 0;
	for (const UVaesenItem* Item : Positions)
	{
		Gaps += Item ? 0 : 1;
	}

	int32 Cells;
	if (Inventory->HasUnlimitedCapacity())
	{
		// Always a free row to drop into.
		Cells = Positions.Num() + Columns;
		Cells = FMath::DivideAndRoundUp(Cells, Columns) * Columns;
	}
	else
	{
		// Gaps already count as empty cells.
		Cells = Positions.Num() + FMath::Max(0, Inventory->GetFreeSlotCount() - Gaps);
	}
	return FMath::Max(Cells, 1);
}

void UVaesenInventoryPanelWidget::Refresh()
{
	if (!Inventory)
	{
		return;
	}

	// Stacks come and go (and arrive from the server after the panel may already be up).
	if (ShownIndices != GetShownIndices())
	{
		RebuildSlots();
	}
	for (UVaesenInventorySlotWidget* SlotWidget : SlotWidgets)
	{
		SlotWidget->Refresh();
	}
	if (EmptyText)
	{
		EmptyText->SetVisibility(ShownIndices.IsEmpty() ? ESlateVisibility::HitTestInvisible : ESlateVisibility::Collapsed);
	}

	// The selected stack may be gone (used up, moved, dropped), or have changed.
	if (SelectedIndex != INDEX_NONE && !Inventory->GetItemAt(SelectedIndex))
	{
		SelectedIndex = INDEX_NONE;
		ApplySelection();
	}
	OnSelectionChanged.Broadcast(this);

	if (TitleText)
	{
		TitleText->SetText(Inventory->GetDisplayName());
	}
	if (CapacityText)
	{
		CapacityText->SetText(Inventory->HasUnlimitedCapacity()
			? FText::Format(LOCTEXT("CapacityUnlimited", "{0} / unlimited"), FText::AsNumber(Inventory->GetUsedSlotCount()))
			: FText::Format(LOCTEXT("Capacity", "{0} / {1}"), FText::AsNumber(Inventory->GetUsedSlotCount()), FText::AsNumber(Inventory->Capacity)));
	}

	const float Weight = Inventory->GetCurrentWeight();
	if (WeightText)
	{
		FNumberFormattingOptions OneDecimal;
		OneDecimal.MinimumFractionalDigits = 0;
		OneDecimal.MaximumFractionalDigits = 1;
		WeightText->SetText(FText::Format(LOCTEXT("Weight", "{0} kg"), FText::AsNumber(Weight, &OneDecimal)));
		WeightText->SetVisibility(Weight > 0.0f ? ESlateVisibility::HitTestInvisible : ESlateVisibility::Collapsed);
	}
}

bool UVaesenInventoryPanelWidget::NativeOnDrop(const FGeometry& InGeometry, const FDragDropEvent& InDragDropEvent, UDragDropOperation* InOperation)
{
	// Onto the panel from another inventory: wherever it fits here.
	const UVaesenItemDragDropOperation* Operation = Cast<UVaesenItemDragDropOperation>(InOperation);
	const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
	UVaesenInventoryComponent* PlayerInventory = Character ? Character->GetInventory() : nullptr;
	if (!Operation || !PlayerInventory || !Inventory)
	{
		return false;
	}
	if (Operation->bFromEquipment)
	{
		if (UVaesenEquipmentComponent* Equipment = Character->GetEquipment())
		{
			Equipment->RequestUnequip(Operation->EquipmentSlot, Inventory);
		}
		return true;
	}
	if (Operation->SourceInventory != Inventory)
	{
		PlayerInventory->RequestMoveItem(Operation->SourceInventory, Operation->SourceIndex, Inventory, INDEX_NONE, Operation->Amount);
	}
	// Handled either way, so dropping on your own panel doesn't throw the item on the ground.
	return true;
}

#undef LOCTEXT_NAMESPACE
