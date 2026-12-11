#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "VaesenGameMenuWidget.generated.h"

class UButton;
class UNexusButton;
class UTextBlock;
class UVaesenInventoryScreenWidget;
class UWidgetSwitcher;

/** The pages of the in-game menu, in the order of the top bar. */
UENUM(BlueprintType)
enum class EVaesenMenuPage : uint8
{
	Character,
	Inventory,
	Journal,
	Map,
	Company,
	Settings
};

/**
 * The in-game menu: a top bar with the game's pages (Character, Inventory, Journal, Map, Company, Settings) and the
 * chosen page under it. AVaesenPlayerController shows it where it used to show the inventory screen alone (Project
 * Settings > Vaesen > Game Menu Widget); it opens on the inventory, which is the same inventory screen as before,
 * now a page of the menu.
 *
 * A page that has no widget yet keeps its place in the top bar but can't be chosen.
 *
 * Widget Blueprint (parent class VaesenGameMenuWidget), controls by these exact names:
 *   PageSwitcher   (Widget Switcher)  - holds the pages
 *   InventoryPage  (a VaesenInventoryScreenWidget, inside PageSwitcher)
 *   CharacterPage, JournalPage, MapPage, CompanyPage, SettingsPage  (any widget, inside PageSwitcher) - optional
 *   CharacterTab, InventoryTab, JournalTab, MapTab, CompanyTab, SettingsTab  (Nexus Button, Variant = Nav)
 *   CloseButton    (Button)
 *   BrandText      (Text)             - optional; shows the theme's brand name
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built. Make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenGameMenuWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	UFUNCTION(BlueprintCallable, Category = "Menu")
	void ShowPage(EVaesenMenuPage Page);

	UFUNCTION(BlueprintPure, Category = "Menu")
	EVaesenMenuPage GetCurrentPage() const { return CurrentPage; }

	/** Whether the page has a widget, so it can be chosen. */
	UFUNCTION(BlueprintPure, Category = "Menu")
	bool HasPage(EVaesenMenuPage Page) const { return GetPageWidget(Page) != nullptr; }

	UVaesenInventoryScreenWidget* GetInventoryScreen() const { return InventoryPage; }

protected:
	virtual void NativeOnInitialized() override;
	virtual FReply NativeOnKeyDown(const FGeometry& InGeometry, const FKeyEvent& InKeyEvent) override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidgetSwitcher> PageSwitcher;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UVaesenInventoryScreenWidget> InventoryPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> CharacterPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> JournalPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> MapPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> CompanyPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UWidget> SettingsPage;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> CharacterTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> InventoryTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> JournalTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> MapTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> CompanyTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UNexusButton> SettingsTab;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> CloseButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> BrandText;

private:
	UWidget* GetPageWidget(EVaesenMenuPage Page) const;
	UNexusButton* GetTab(EVaesenMenuPage Page) const;

	UFUNCTION() void HandleCharacterTab();
	UFUNCTION() void HandleInventoryTab();
	UFUNCTION() void HandleJournalTab();
	UFUNCTION() void HandleMapTab();
	UFUNCTION() void HandleCompanyTab();
	UFUNCTION() void HandleSettingsTab();
	UFUNCTION() void HandleClose();

	EVaesenMenuPage CurrentPage = EVaesenMenuPage::Inventory;
};
