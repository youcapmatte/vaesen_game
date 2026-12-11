#pragma once

#include "CoreMinimal.h"
#include "Components/Border.h"
#include "Components/Button.h"
#include "Components/ContentWidget.h"
#include "Components/EditableTextBox.h"
#include "Components/Image.h"
#include "Components/ProgressBar.h"
#include "Components/TextBlock.h"
#include "UI/Nexus/NexusUITheme.h"
#include "NexusWidgets.generated.h"

class SBorder;
class STextBlock;

/**
 * The Nexus controls: what every screen is built from. Each takes its whole look from the Nexus UI theme (Project
 * Settings > Game > Nexus UI) and says only what it is (a role, a variant, a kind), so no screen carries styling of
 * its own. They are ordinary UMG controls underneath and can stand in for them anywhere, including C++ bindings.
 */

/** Text; Role picks the font, size and palette colour. */
UCLASS(meta = (DisplayName = "Nexus Text Block"))
class VAESENGAME_API UNexusTextBlock : public UTextBlock
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	ENexusTextRole Role = ENexusTextRole::Body;

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetRole(ENexusTextRole InRole);

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;

private:
	void ApplyTheme();
};

/**
 * A button, a tab or a page in the top bar (Variant). Put a Nexus Text Block with Role = Button (or Nav) inside for
 * the label: it follows the button's state. A tab or a page is lit while Selected.
 */
UCLASS(meta = (DisplayName = "Nexus Button"))
class VAESENGAME_API UNexusButton : public UButton
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	ENexusButtonVariant Variant = ENexusButtonVariant::Secondary;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	bool bSelected = false;

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetSelected(bool bInSelected);

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetVariant(ENexusButtonVariant InVariant);

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;

private:
	void ApplyTheme();
};

/** A box to type in, in the theme's look. */
UCLASS(meta = (DisplayName = "Nexus Text Box"))
class VAESENGAME_API UNexusEditableTextBox : public UEditableTextBox
{
	GENERATED_BODY()

public:
#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;
};

/** One of the theme's pictures: a divider, an ornament, a slot's layer... */
UCLASS(meta = (DisplayName = "Nexus Image"))
class VAESENGAME_API UNexusImage : public UImage
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	ENexusBrush Picture = ENexusBrush::Divider;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;
};

/** A border drawn with one of the theme's pictures, around one child. */
UCLASS(meta = (DisplayName = "Nexus Border"))
class VAESENGAME_API UNexusBorder : public UBorder
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	ENexusBrush Picture = ENexusBrush::InsetFrame;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;
};

/** A bar; Kind picks the fill. Set the percent as on any progress bar. */
UCLASS(meta = (DisplayName = "Nexus Progress Bar"))
class VAESENGAME_API UNexusProgressBar : public UProgressBar
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	ENexusBarKind Kind = ENexusBarKind::Neutral;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;
};

/** A window: the theme's panel background with its frame drawn over it, around one child. */
UCLASS(meta = (DisplayName = "Nexus Panel"))
class VAESENGAME_API UNexusPanel : public UContentWidget
{
	GENERATED_BODY()

public:
	UNexusPanel();

	/** Between the frame and the content. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	FMargin Padding = FMargin(36.0f);

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetPadding(FMargin InPadding);

	virtual void SynchronizeProperties() override;
	virtual void ReleaseSlateResources(bool bReleaseChildren) override;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;
	virtual void OnSlotAdded(UPanelSlot* InSlot) override;
	virtual void OnSlotRemoved(UPanelSlot* InSlot) override;

private:
	// Copies, so the Slate widgets have something that outlives a change of theme.
	UPROPERTY(Transient)
	FSlateBrush BackgroundBrush;

	UPROPERTY(Transient)
	FSlateBrush FrameBrush;

	TSharedPtr<SBorder> MyBackground;
	TSharedPtr<SBorder> MyFrame;
};

/** A key and what it does: "[E] Use". */
UCLASS(meta = (DisplayName = "Nexus Key Hint"))
class VAESENGAME_API UNexusKeyHint : public UWidget
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	FText Key;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	FText Label;

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetHint(FText InKey, FText InLabel);

	virtual void SynchronizeProperties() override;
	virtual void ReleaseSlateResources(bool bReleaseChildren) override;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;

private:
	UPROPERTY(Transient)
	FSlateBrush KeyCapBrush;

	TSharedPtr<STextBlock> MyKey;
	TSharedPtr<STextBlock> MyLabel;
};

/** A name and its figure on one line, with a hairline under it: "Damage ........ 3". */
UCLASS(meta = (DisplayName = "Nexus Stat Row"))
class VAESENGAME_API UNexusStatRow : public UWidget
{
	GENERATED_BODY()

public:
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	FText Label;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Nexus")
	FText Value;

	UFUNCTION(BlueprintCallable, Category = "Nexus")
	void SetStat(FText InLabel, FText InValue);

	virtual void SynchronizeProperties() override;
	virtual void ReleaseSlateResources(bool bReleaseChildren) override;

#if WITH_EDITOR
	virtual const FText GetPaletteCategory() override;
#endif

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;

private:
	UPROPERTY(Transient)
	FSlateBrush RuleBrush;

	TSharedPtr<STextBlock> MyLabel;
	TSharedPtr<STextBlock> MyValue;
};
