#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "VaesenCharacterSummaryWidget.generated.h"

class UAbilitySystemComponent;
class UNexusStatRow;
class UPanelWidget;
class UTextBlock;
struct FOnAttributeChangeData;

/**
 * Who the player is, beside the inventory: the character's name and the six attributes (Physique, Precision, Logic,
 * Empathy, Resolve, Sight) as they stand now. The figures follow the character's ability system, so a change shows
 * as it happens; nothing is polled. Stamina, Composure and Pain are not shown: the game never shows them as figures.
 *
 * Widget Blueprint (parent class VaesenCharacterSummaryWidget), controls by these exact names:
 *   NameText       (Text)
 *   AttributesBox  (any panel, e.g. Vertical Box) - filled with a Nexus Stat Row per attribute
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built. Make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenCharacterSummaryWidget : public UUserWidget
{
	GENERATED_BODY()

protected:
	virtual void NativeConstruct() override;
	virtual void NativeDestruct() override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> NameText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UPanelWidget> AttributesBox;

private:
	void HandleAttributeChanged(const FOnAttributeChangeData& Change);
	void Unbind();

	TWeakObjectPtr<UAbilitySystemComponent> BoundAbilitySystem;

	/** One row per attribute, in the order of UVaesenAttributeSet::CoreAttributes(). */
	UPROPERTY(Transient)
	TArray<TObjectPtr<UNexusStatRow>> Rows;
};
