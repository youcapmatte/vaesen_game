#include "UI/Menu/VaesenGameMenuWidget.h"

#include "Components/Button.h"
#include "Components/TextBlock.h"
#include "Components/WidgetSwitcher.h"
#include "Player/VaesenPlayerController.h"
#include "UI/Inventory/VaesenInventoryScreenWidget.h"
#include "UI/Nexus/NexusUITheme.h"
#include "UI/Nexus/NexusWidgets.h"

namespace VaesenGameMenu
{
	const EVaesenMenuPage Pages[] = {
		EVaesenMenuPage::Character, EVaesenMenuPage::Inventory, EVaesenMenuPage::Journal,
		EVaesenMenuPage::Map, EVaesenMenuPage::Company, EVaesenMenuPage::Settings
	};
}

void UVaesenGameMenuWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	SetIsFocusable(true);

	if (CharacterTab) { CharacterTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleCharacterTab); }
	if (InventoryTab) { InventoryTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleInventoryTab); }
	if (JournalTab)   { JournalTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleJournalTab); }
	if (MapTab)       { MapTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleMapTab); }
	if (CompanyTab)   { CompanyTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleCompanyTab); }
	if (SettingsTab)  { SettingsTab->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleSettingsTab); }
	if (CloseButton)  { CloseButton->OnClicked.AddDynamic(this, &UVaesenGameMenuWidget::HandleClose); }

	if (BrandText)
	{
		BrandText->SetText(UNexusUITheme::Get()->BrandName);
	}

	for (const EVaesenMenuPage Page : VaesenGameMenu::Pages)
	{
		if (UNexusButton* Tab = GetTab(Page))
		{
			// A page that isn't built yet can't be chosen.
			Tab->SetIsEnabled(HasPage(Page));
		}
	}
	ShowPage(EVaesenMenuPage::Inventory);
}

UWidget* UVaesenGameMenuWidget::GetPageWidget(EVaesenMenuPage Page) const
{
	switch (Page)
	{
	case EVaesenMenuPage::Character: return CharacterPage;
	case EVaesenMenuPage::Inventory: return InventoryPage;
	case EVaesenMenuPage::Journal:   return JournalPage;
	case EVaesenMenuPage::Map:       return MapPage;
	case EVaesenMenuPage::Company:   return CompanyPage;
	case EVaesenMenuPage::Settings:  return SettingsPage;
	default:                         return nullptr;
	}
}

UNexusButton* UVaesenGameMenuWidget::GetTab(EVaesenMenuPage Page) const
{
	switch (Page)
	{
	case EVaesenMenuPage::Character: return CharacterTab;
	case EVaesenMenuPage::Inventory: return InventoryTab;
	case EVaesenMenuPage::Journal:   return JournalTab;
	case EVaesenMenuPage::Map:       return MapTab;
	case EVaesenMenuPage::Company:   return CompanyTab;
	case EVaesenMenuPage::Settings:  return SettingsTab;
	default:                         return nullptr;
	}
}

void UVaesenGameMenuWidget::ShowPage(EVaesenMenuPage Page)
{
	UWidget* PageWidget = GetPageWidget(Page);
	if (!PageWidget)
	{
		return;
	}
	CurrentPage = Page;
	if (PageSwitcher)
	{
		PageSwitcher->SetActiveWidget(PageWidget);
	}
	for (const EVaesenMenuPage Other : VaesenGameMenu::Pages)
	{
		if (UNexusButton* Tab = GetTab(Other))
		{
			Tab->SetSelected(Other == Page);
		}
	}
	// The keys go to the page, not to the tab that was clicked.
	if (UUserWidget* PageUserWidget = Cast<UUserWidget>(PageWidget); PageUserWidget && PageUserWidget->IsFocusable() && IsInViewport())
	{
		PageUserWidget->SetFocus();
	}
}

FReply UVaesenGameMenuWidget::NativeOnKeyDown(const FGeometry& InGeometry, const FKeyEvent& InKeyEvent)
{
	// The page closes the menu itself while it has the keys; this is for when a control of the top bar has them.
	const FKey Key = InKeyEvent.GetKey();
	if (Key == EKeys::I || Key == EKeys::Escape)
	{
		HandleClose();
		return FReply::Handled();
	}
	return Super::NativeOnKeyDown(InGeometry, InKeyEvent);
}

void UVaesenGameMenuWidget::HandleCharacterTab() { ShowPage(EVaesenMenuPage::Character); }
void UVaesenGameMenuWidget::HandleInventoryTab() { ShowPage(EVaesenMenuPage::Inventory); }
void UVaesenGameMenuWidget::HandleJournalTab()   { ShowPage(EVaesenMenuPage::Journal); }
void UVaesenGameMenuWidget::HandleMapTab()       { ShowPage(EVaesenMenuPage::Map); }
void UVaesenGameMenuWidget::HandleCompanyTab()   { ShowPage(EVaesenMenuPage::Company); }
void UVaesenGameMenuWidget::HandleSettingsTab()  { ShowPage(EVaesenMenuPage::Settings); }

void UVaesenGameMenuWidget::HandleClose()
{
	if (AVaesenPlayerController* Controller = Cast<AVaesenPlayerController>(GetOwningPlayer()))
	{
		Controller->CloseInventory();
	}
}
