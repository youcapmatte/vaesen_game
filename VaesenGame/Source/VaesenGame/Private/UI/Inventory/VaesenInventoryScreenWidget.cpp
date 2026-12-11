#include "UI/Inventory/VaesenInventoryScreenWidget.h"

#include "Characters/VaesenPlayerCharacter.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Player/VaesenPlayerController.h"
#include "UI/Inventory/VaesenEquipmentPanelWidget.h"
#include "UI/Inventory/VaesenInventoryPanelWidget.h"
#include "UI/Inventory/VaesenItemDetailsWidget.h"
#include "UI/Inventory/VaesenItemDragDropOperation.h"

void UVaesenInventoryScreenWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	// Takes keyboard focus, for Tab / I / Escape.
	SetIsFocusable(true);

	if (PlayerPanel)
	{
		PlayerPanel->OnSelectionChanged.AddUObject(this, &UVaesenInventoryScreenWidget::HandleSelectionChanged);
	}
	if (ContainerPanel)
	{
		ContainerPanel->OnSelectionChanged.AddUObject(this, &UVaesenInventoryScreenWidget::HandleSelectionChanged);
	}
}

void UVaesenInventoryScreenWidget::NativeConstruct()
{
	Super::NativeConstruct();
	// Opens on everything, with nothing selected.
	if (PlayerPanel)
	{
		PlayerPanel->SetFilter(EVaesenItemFilter::All);
		PlayerPanel->SetSelectedIndex(INDEX_NONE);
	}
	if (ItemDetails)
	{
		ItemDetails->SetSlot(nullptr, INDEX_NONE);
	}
}

void UVaesenInventoryScreenWidget::HandleSelectionChanged(UVaesenInventoryPanelWidget* Panel)
{
	UVaesenInventoryPanelWidget* Other = Panel == PlayerPanel ? ContainerPanel : PlayerPanel;
	if (Panel->GetSelectedIndex() != INDEX_NONE)
	{
		// One selection on the screen.
		if (Other && Other->GetSelectedIndex() != INDEX_NONE)
		{
			Other->SetSelectedIndex(INDEX_NONE);
		}
		if (ItemDetails)
		{
			ItemDetails->SetSlot(Panel->GetInventory(), Panel->GetSelectedIndex());
		}
	}
	else if (ItemDetails && (!Other || Other->GetSelectedIndex() == INDEX_NONE))
	{
		ItemDetails->SetSlot(nullptr, INDEX_NONE);
	}
}

void UVaesenInventoryScreenWidget::SetInventories(UVaesenInventoryComponent* PlayerInventory, UVaesenInventoryComponent* Container)
{
	PlayerInventoryShown = PlayerInventory;
	ContainerShown = Container;

	if (EquipmentPanel)
	{
		const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
		EquipmentPanel->SetEquipment(Character ? Character->GetEquipment() : nullptr);
	}

	if (PlayerPanel)
	{
		PlayerPanel->SetInventory(PlayerInventory);
		PlayerPanel->SetQuickTransferTarget(Container);
	}
	if (ContainerPanel)
	{
		ContainerPanel->SetInventory(Container);
		ContainerPanel->SetQuickTransferTarget(PlayerInventory);
		ContainerPanel->SetVisibility(Container ? ESlateVisibility::SelfHitTestInvisible : ESlateVisibility::Collapsed);
	}
	if (ItemDetails && ContainerPanel)
	{
		// The container takes the details' place while it is open.
		ItemDetails->SetVisibility(Container ? ESlateVisibility::Collapsed : ESlateVisibility::SelfHitTestInvisible);
	}
}

void UVaesenInventoryScreenWidget::NativeTick(const FGeometry& MyGeometry, float InDeltaTime)
{
	Super::NativeTick(MyGeometry, InDeltaTime);

	// Walked away from the chest (or it's gone): just the player's side again.
	const bool bHadContainer = ContainerPanel && ContainerPanel->GetInventory() != nullptr;
	if (bHadContainer)
	{
		const UVaesenInventoryComponent* Container = ContainerShown.Get();
		const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
		if (!Container || !Container->CanBeAccessedBy(Character))
		{
			SetInventories(PlayerInventoryShown.Get(), nullptr);
		}
	}
}

FReply UVaesenInventoryScreenWidget::NativeOnKeyDown(const FGeometry& InGeometry, const FKeyEvent& InKeyEvent)
{
	const FKey Key = InKeyEvent.GetKey();
	if (Key == EKeys::I || Key == EKeys::Escape)
	{
		if (AVaesenPlayerController* Controller = Cast<AVaesenPlayerController>(GetOwningPlayer()))
		{
			Controller->CloseInventory();
		}
		return FReply::Handled();
	}
	if (ItemDetails && ItemDetails->GetItem() && (Key == EKeys::E || Key == EKeys::X))
	{
		if (Key == EKeys::E)
		{
			ItemDetails->UseItem();
		}
		else
		{
			ItemDetails->DropItem();
		}
		return FReply::Handled();
	}
	return Super::NativeOnKeyDown(InGeometry, InKeyEvent);
}

bool UVaesenInventoryScreenWidget::NativeOnDrop(const FGeometry& InGeometry, const FDragDropEvent& InDragDropEvent, UDragDropOperation* InOperation)
{
	// Outside the panels: on the ground.
	const UVaesenItemDragDropOperation* Operation = Cast<UVaesenItemDragDropOperation>(InOperation);
	UVaesenInventoryComponent* PlayerInventory = PlayerInventoryShown.Get();
	if (!Operation || !PlayerInventory)
	{
		return false;
	}
	// Worn things aren't thrown away straight off the body.
	if (Operation->bFromEquipment)
	{
		return true;
	}
	PlayerInventory->RequestDropItem(Operation->SourceInventory, Operation->SourceIndex, Operation->Amount);
	return true;
}
