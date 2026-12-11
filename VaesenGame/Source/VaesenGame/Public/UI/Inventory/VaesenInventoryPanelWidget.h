#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "VaesenInventoryPanelWidget.generated.h"

class UNexusButton;
class UTextBlock;
class UUniformGridPanel;
class UWrapBox;
class UVaesenInventoryComponent;
class UVaesenInventorySlotWidget;
class UVaesenItem;

/** Which items a panel shows. Anything but All shows only the stacks that match, without the empty slots. */
UENUM(BlueprintType)
enum class EVaesenItemFilter : uint8
{
	All,
	/** What can be worn or held: weapons, clothes, tools, talismans, bags. */
	Equipment,
	/** Food, drink, medicine, ammunition. */
	Consumables,
	/** Ingredients. */
	Materials,
	/** Quest items. */
	Quest
};

/**
 * One inventory as a grid: a cell per stack, then as many empty cells as there are free slots (one spare row when
 * the inventory is unlimited). Shows its name, how full it is and its total weight. Dropping an item on the panel
 * (not on a cell) puts it wherever it fits.
 *
 * Widget Blueprint (e.g. WBP_InventoryPanel, parent class VaesenInventoryPanelWidget), controls by these exact names:
 *   TitleText     (Text)               - the inventory's name
 *   CapacityText  (Text)               - used / total slots ("used / unlimited" when unlimited)
 *   WeightText    (Text)               - total weight, for information; hidden when nothing weighs anything
 *   SlotGrid      (Uniform Grid Panel) - filled with SlotWidgetClass, Columns wide
 *   SlotWrap      (Wrap Box)           - instead of SlotGrid: as many slots per row as fit, so it follows the width
 *   EmptyText     (Text)               - optional; shown when a filter leaves nothing to show
 *   FilterAllButton, FilterEquipmentButton, FilterConsumablesButton, FilterMaterialsButton, FilterQuestButton
 *                 (Nexus Button, Variant = Tab) - optional; which items are shown
 *
 * A slot is selected by clicking it (OnSelectionChanged); the screen shows the selected item's details.
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built. Make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenInventoryPanelWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/** Shows this inventory (null: shows nothing). */
	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void SetInventory(UVaesenInventoryComponent* InInventory);

	UFUNCTION(BlueprintPure, Category = "Inventory")
	UVaesenInventoryComponent* GetInventory() const { return Inventory; }

	/** Where Shift-click on a slot sends items (the other open inventory), or null. */
	void SetQuickTransferTarget(UVaesenInventoryComponent* Target);

	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void SetFilter(EVaesenItemFilter InFilter);

	UFUNCTION(BlueprintPure, Category = "Inventory")
	EVaesenItemFilter GetFilter() const { return Filter; }

	static bool MatchesFilter(const UVaesenItem* Item, EVaesenItemFilter InFilter);

	/** The selected slot, or INDEX_NONE. A slot whose item goes away is no longer selected. */
	UFUNCTION(BlueprintPure, Category = "Inventory")
	int32 GetSelectedIndex() const { return SelectedIndex; }

	UFUNCTION(BlueprintPure, Category = "Inventory")
	UVaesenItem* GetSelectedItem() const;

	/** Selects a slot (INDEX_NONE: none). Does not announce it. */
	void SetSelectedIndex(int32 InSlotIndex);

	/** The selection changed, or the selected item did (its count, say). */
	DECLARE_MULTICAST_DELEGATE_OneParam(FVaesenPanelSelectionChanged, UVaesenInventoryPanelWidget*);
	FVaesenPanelSelectionChanged OnSelectionChanged;

protected:
	virtual void NativeOnInitialized() override;
	virtual void NativeDestruct() override;
	virtual bool NativeOnDrop(const FGeometry& InGeometry, const FDragDropEvent& InDragDropEvent, UDragDropOperation* InOperation) override;

	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "Inventory")
	TSubclassOf<UVaesenInventorySlotWidget> SlotWidgetClass;

	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "Inventory", meta = (ClampMin = "1"))
	int32 Columns = 6;

	UPROPERTY(BlueprintReadOnly, Category = "Inventory")
	TObjectPtr<UVaesenInventoryComponent> Inventory;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> TitleText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> CapacityText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> WeightText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UUniformGridPanel> SlotGrid;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWrapBox> SlotWrap;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> EmptyText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> FilterAllButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> FilterEquipmentButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> FilterConsumablesButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> FilterMaterialsButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> FilterQuestButton;

private:
	/** Slots, header and weight; rebuilds the grid if the number of slots changed. */
	UFUNCTION()
	void Refresh();

	void RebuildSlots();

	/** How many cells to show: every position, plus empty ones for the free slots (a spare row when unlimited). */
	int32 GetCellCount() const;

	/** The slots to show, in order: every cell, or with a filter only the stacks that match. */
	TArray<int32> GetShownIndices() const;

	void HandleSlotPressed(UVaesenInventorySlotWidget* SlotWidget);
	void ApplySelection();
	void ApplyFilterButtons();

	UFUNCTION() void HandleFilterAll();
	UFUNCTION() void HandleFilterEquipment();
	UFUNCTION() void HandleFilterConsumables();
	UFUNCTION() void HandleFilterMaterials();
	UFUNCTION() void HandleFilterQuest();

	UPROPERTY(Transient)
	TArray<TObjectPtr<UVaesenInventorySlotWidget>> SlotWidgets;

	TWeakObjectPtr<UVaesenInventoryComponent> QuickTransferTarget;

	EVaesenItemFilter Filter = EVaesenItemFilter::All;
	TArray<int32> ShownIndices;
	int32 SelectedIndex = INDEX_NONE;
};
