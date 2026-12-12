#pragma once

#include "CoreMinimal.h"
#include "Engine/DataAsset.h"
#include "Engine/DeveloperSettings.h"
#include "Fonts/SlateFontInfo.h"
#include "Styling/SlateBrush.h"
#include "Styling/SlateTypes.h"
#include "NexusUITheme.generated.h"

/**
 * The Nexus colour palette. Every text style, and every brush the theme makes by itself, names one of these rather
 * than holding a colour of its own, so the palette is the one place a colour is decided.
 */
UENUM(BlueprintType)
enum class ENexusColor : uint8
{
	/** #0B0E10 - behind everything. */
	Background,
	/** #141818 - panels. */
	Panel,
	/** #23282C - raised surfaces, quiet edges. */
	Surface,
	/** #8E7648 - antique brass: frames and rules. */
	Brass,
	/** #D6B874 - what is chosen or lit. */
	Accent,
	/** #E6DDC5 - primary text. */
	Text,
	/** #9D9582 - secondary text. */
	Muted,
	/** #74332E */
	Health,
	/** #526747 */
	Stamina,
	/** #425C77 */
	Focus,
	Count UMETA(Hidden)
};

/** What a piece of text is for. */
UENUM(BlueprintType)
enum class ENexusTextRole : uint8
{
	/** The name in the top bar. */
	Brand,
	/** A page in the top bar. */
	Nav,
	/** A screen's title, e.g. "Inventory". */
	Title,
	/** A panel's or an item's name. */
	Heading,
	Body,
	/** Secondary text: labels, kinds, hints. */
	Muted,
	/** A figure beside a label. */
	Value,
	/** Small print: counts on slots, captions. */
	Small,
	/** A button's label; takes the button's own colour for its state. */
	Button,
	/** The letter on a key cap. */
	KeyCap,
	/** The smallest print: a slot's label. */
	Caption,
	/** A line under a title, in italics. */
	Tagline,
	/** What is typed into a text box. */
	Field,
	/** The label of the grand button: capitals, widely spaced. */
	HeroButton,
	/** The label of the ornate gilt button (UVaesenOrnateButton). */
	OrnateButton,
	Count UMETA(Hidden)
};

/** The theme's pictures: what panels, slots and rules are drawn with. */
UENUM(BlueprintType)
enum class ENexusBrush : uint8
{
	/** Dims the game behind a full-screen menu. */
	Backdrop,
	/** The top bar. */
	Header,
	PanelBackground,
	/** The window frame, drawn over the panel background. */
	PanelFrame,
	/** The finer frame of a panel inside the window, and of tooltips. */
	InsetFrame,
	/** A line that fades at both ends. */
	Divider,
	/** A short line with a diamond. */
	Ornament,
	/** A hairline under a row. */
	Rule,
	SlotEmpty,
	SlotHover,
	SlotSelected,
	/** Over a slot that will not take what is being dragged. */
	SlotRefused,
	RarityUncommon,
	RarityRare,
	RarityEpic,
	KeyCap,
	/** The dark well a picture or a preview sits in. */
	Well,
	/** The picture behind the login screen. */
	LoginBackground,
	/** The game's logo, as on the login screen. */
	Logo,
	/** Laid over a picture: fades its edges into the panel around it. */
	Vignette,
	/** The ornate gilt button's layers (UVaesenOrnateButton): the bronze plate, the gold frame, both without colour for a button that can't be pressed, and the light on its edges. */
	OrnatePlate,
	OrnateFrame,
	OrnatePlateDisabled,
	OrnateFrameDisabled,
	OrnateGlow,
	Count UMETA(Hidden)
};

UENUM(BlueprintType)
enum class ENexusButtonVariant : uint8
{
	/** An ordinary action. */
	Secondary,
	/** The main action of a panel. */
	Primary,
	/** A category tab; lit when selected. */
	Tab,
	/** A page in the top bar; underlined when selected. */
	Nav,
	/** The cross that closes a window. The picture is the button; it has no label. */
	Close,
	/** The one grand button of a screen, such as Log in: gilt, with an ornament at each end. */
	Hero,
	Count UMETA(Hidden)
};

UENUM(BlueprintType)
enum class ENexusBarKind : uint8
{
	/** Brass: experience, durability, anything without a colour of its own. */
	Neutral,
	Health,
	Stamina,
	Focus,
	Count UMETA(Hidden)
};

/** One text role: which of the theme's two fonts, how large, and which palette colour. */
USTRUCT(BlueprintType)
struct FNexusTextStyle
{
	GENERATED_BODY()

	/** The title font (headings, navigation) rather than the body font. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text")
	bool bTitleFont = false;

	/** The weight or style, by the name it has in the font asset: Regular, Medium, SemiBold, Bold, MediumItalic... */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text")
	FName Typeface = TEXT("Regular");

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text", meta = (ClampMin = "6"))
	int32 Size = 16;

	/** Extra space between letters, in thousandths of an em. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text")
	int32 LetterSpacing = 0;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text")
	ENexusColor Color = ENexusColor::Text;

	/** Takes the colour of the button it is in (normal, hovered, pressed, disabled) instead of Color. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Text")
	bool bUseButtonColor = false;
};

/**
 * The look of the Nexus UI, in one place: the palette, the two fonts, the text roles, the pictures and the button
 * and bar styles. The Nexus widgets (Nexus Panel, Nexus Button, Nexus Text Block, Nexus Image, Nexus Border, Nexus
 * Progress Bar, Nexus Key Hint, Nexus Stat Row) read everything from here and hold no look of their own, so the
 * whole game changes by editing this asset, without touching a screen or the code behind it.
 *
 * Make a Data Asset of this class (DA_NexusUITheme) and pick it in Project Settings > Game > Nexus UI. Without one
 * the built-in defaults are used: the same palette, drawn with plain boxes instead of textures.
 * Widget Blueprints pick up changes when they are recompiled or reopened.
 */
UCLASS(BlueprintType)
class VAESENGAME_API UNexusUITheme : public UDataAsset
{
	GENERATED_BODY()

public:
	UNexusUITheme();

	/** The theme chosen in the project settings, else the built-in defaults. */
	static const UNexusUITheme* Get();

	/** A palette colour, linear (the palette is stored as sRGB, as it is written in hex). */
	UFUNCTION(BlueprintPure, Category = "Nexus UI")
	FLinearColor GetColor(ENexusColor Color, float Opacity = 1.0f) const;

	FSlateFontInfo GetFont(ENexusTextRole Role) const;
	FSlateColor GetTextColor(ENexusTextRole Role) const;
	const FSlateBrush& GetBrush(ENexusBrush Brush) const { return Brushes[static_cast<int32>(Brush)]; }
	const FButtonStyle& GetButtonStyle(ENexusButtonVariant Variant, bool bSelected) const;
	FProgressBarStyle GetBarStyle(ENexusBarKind Kind) const;

	/** A box to type in: dark, brass-edged, brighter-edged while typed in. */
	FEditableTextBoxStyle GetTextBoxStyle() const;

	/** The palette, as sRGB (what a hex colour is). */
	UPROPERTY(EditAnywhere, Category = "Palette", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusColor"))
	FColor Palette[static_cast<int32>(ENexusColor::Count)];

	/** Headings, navigation and buttons (Cinzel). A Font asset with a typeface per weight. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Fonts", meta = (AllowedClasses = "/Script/Engine.Font"))
	TObjectPtr<const UObject> TitleFont;

	/** Everything else (Cormorant Garamond). A Font asset with a typeface per weight and style. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Fonts", meta = (AllowedClasses = "/Script/Engine.Font"))
	TObjectPtr<const UObject> BodyFont;

	UPROPERTY(EditAnywhere, Category = "Text", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusTextRole"))
	FNexusTextStyle TextStyles[static_cast<int32>(ENexusTextRole::Count)];

	UPROPERTY(EditAnywhere, Category = "Pictures", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusBrush"))
	FSlateBrush Brushes[static_cast<int32>(ENexusBrush::Count)];

	UPROPERTY(EditAnywhere, Category = "Buttons", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusButtonVariant"))
	FButtonStyle Buttons[static_cast<int32>(ENexusButtonVariant::Count)];

	/** The same buttons while selected (a chosen tab or page). */
	UPROPERTY(EditAnywhere, Category = "Buttons", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusButtonVariant"))
	FButtonStyle SelectedButtons[static_cast<int32>(ENexusButtonVariant::Count)];

	/** The trough of every progress bar. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Bars")
	FSlateBrush BarBackground;

	UPROPERTY(EditAnywhere, Category = "Bars", meta = (ArraySizeEnum = "/Script/VaesenGame.ENexusBarKind"))
	FSlateBrush BarFills[static_cast<int32>(ENexusBarKind::Count)];

	/** The name shown in the top bar. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Brand")
	FText BrandName;
};

/** Project Settings > Game > Nexus UI. */
UCLASS(Config = Game, DefaultConfig, meta = (DisplayName = "Nexus UI"))
class VAESENGAME_API UNexusUISettings : public UDeveloperSettings
{
	GENERATED_BODY()

public:
	virtual FName GetCategoryName() const override { return TEXT("Game"); }

	/** The theme every Nexus widget takes its look from, e.g. DA_NexusUITheme. Empty = the built-in defaults. */
	UPROPERTY(Config, EditAnywhere, Category = "Theme")
	TSoftObjectPtr<UNexusUITheme> Theme;
};
