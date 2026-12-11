#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "VaesenItemDetailsWidget.generated.h"

class UButton;
class UImage;
class UPanelWidget;
class UTextBlock;
class UVaesenInventoryComponent;
class UVaesenItem;

/**
 * The selected item, beside the inventory: its name and kind, its picture, what it does in figures, its description,
 * and the two things to do with it: use it (eat, equip, read... whatever the item's own use action is) and drop it.
 * Everything shown is the item's own data; a figure the item doesn't have isn't shown.
 *
 * Both buttons ask the server through the player's inventory, exactly as right-clicking a slot and dragging to the
 * Drop box do.
 *
 * Widget Blueprint (parent class VaesenItemDetailsWidget), controls by these exact names:
 *   ItemContent      (any)          - everything about the item; hidden while nothing is selected
 *   EmptyText        (Text)         - shown while nothing is selected
 *   NameText         (Text)
 *   TypeText         (Text)         - e.g. "Weapon", "Food", "Quest item"
 *   PreviewImage     (Image)        - the item's thumbnail; hidden when it has none
 *   StatsBox         (any panel, e.g. Vertical Box) - filled with a Nexus Stat Row per figure
 *   DescriptionText  (Text)         - hidden when empty
 *   UseButton        (Button)       - disabled when the item can't be used now
 *   UseButtonText    (Text)         - the item's own word for it: "Equip", "Eat", "Read"...
 *   DropButton       (Button)       - disabled for what can't be dropped
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built. Make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenItemDetailsWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/** Shows the item in this slot (nothing there, or null: shows nothing). */
	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void SetSlot(UVaesenInventoryComponent* InInventory, int32 InSlotIndex);

	UFUNCTION(BlueprintPure, Category = "Inventory")
	UVaesenItem* GetItem() const;

	/** Uses the shown item, if it can be used now. */
	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void UseItem();

	/** Drops the whole stack, if it can be dropped. */
	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void DropItem();

	/** The item's figures as label and value, in the order they are listed. Only what the item has. */
	static TArray<TPair<FText, FText>> GetStats(const UVaesenItem* Item);

protected:
	virtual void NativeOnInitialized() override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> ItemContent;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> EmptyText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> NameText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> TypeText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UImage> PreviewImage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UPanelWidget> StatsBox;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> DescriptionText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> UseButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> UseButtonText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> DropButton;

private:
	void Refresh();

	UFUNCTION()
	void HandleUseClicked();

	UFUNCTION()
	void HandleDropClicked();

	/** The local player's inventory, through which every change is requested. */
	UVaesenInventoryComponent* GetPlayerInventory() const;

	TWeakObjectPtr<UVaesenInventoryComponent> Inventory;
	int32 SlotIndex = INDEX_NONE;
};
