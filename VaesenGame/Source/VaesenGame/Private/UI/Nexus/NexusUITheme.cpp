#include "UI/Nexus/NexusUITheme.h"

#include "Brushes/SlateColorBrush.h"
#include "Brushes/SlateNoResource.h"
#include "Brushes/SlateRoundedBoxBrush.h"
#include "Components/Widget.h"
#include "Engine/Font.h"
#include "Engine/Texture.h"
#if WITH_EDITOR
#include "TextureCompiler.h"
#endif
#include "UObject/ConstructorHelpers.h"

UNexusUITheme::UNexusUITheme()
{
	// The palette of the Nexus UI kit (DesignTokens.json), with the bar colours of its artwork.
	const auto SetColor = [this](ENexusColor Color, const TCHAR* Hex)
	{
		Palette[static_cast<int32>(Color)] = FColor::FromHex(Hex);
	};
	SetColor(ENexusColor::Background, TEXT("0B0E10"));
	SetColor(ENexusColor::Panel, TEXT("141818"));
	SetColor(ENexusColor::Surface, TEXT("23282C"));
	SetColor(ENexusColor::Brass, TEXT("8E7648"));
	SetColor(ENexusColor::Accent, TEXT("D6B874"));
	SetColor(ENexusColor::Text, TEXT("E6DDC5"));
	SetColor(ENexusColor::Muted, TEXT("9D9582"));
	SetColor(ENexusColor::Health, TEXT("74332E"));
	SetColor(ENexusColor::Stamina, TEXT("526747"));
	SetColor(ENexusColor::Focus, TEXT("425C77"));

	BrandName = INVTEXT("NEXUS");

	// Cinzel for what is a title or is pressed, Cormorant Garamond for what is read.
	const auto SetText = [this](ENexusTextRole Role, bool bTitle, const TCHAR* Typeface, int32 Size, ENexusColor Color, int32 LetterSpacing = 0, bool bButton = false)
	{
		FNexusTextStyle& Style = TextStyles[static_cast<int32>(Role)];
		Style.bTitleFont = bTitle;
		Style.Typeface = Typeface;
		Style.Size = Size;
		Style.Color = Color;
		Style.LetterSpacing = LetterSpacing;
		Style.bUseButtonColor = bButton;
	};
	SetText(ENexusTextRole::Brand, true, TEXT("Regular"), 24, ENexusColor::Text, 500);
	SetText(ENexusTextRole::Nav, true, TEXT("Medium"), 15, ENexusColor::Muted, 80, true);
	SetText(ENexusTextRole::Title, true, TEXT("Medium"), 26, ENexusColor::Text);
	SetText(ENexusTextRole::Heading, true, TEXT("Medium"), 18, ENexusColor::Text);
	SetText(ENexusTextRole::Body, false, TEXT("Medium"), 18, ENexusColor::Text);
	SetText(ENexusTextRole::Muted, false, TEXT("Medium"), 17, ENexusColor::Muted);
	SetText(ENexusTextRole::Value, false, TEXT("SemiBold"), 18, ENexusColor::Text);
	SetText(ENexusTextRole::Small, false, TEXT("SemiBold"), 16, ENexusColor::Text);
	SetText(ENexusTextRole::Button, true, TEXT("SemiBold"), 13, ENexusColor::Text, 100, true);
	SetText(ENexusTextRole::KeyCap, true, TEXT("SemiBold"), 11, ENexusColor::Text);
	SetText(ENexusTextRole::Caption, false, TEXT("Medium"), 13, ENexusColor::Muted);
	SetText(ENexusTextRole::Tagline, false, TEXT("MediumItalic"), 22, ENexusColor::Text, 150);
	SetText(ENexusTextRole::HeroButton, true, TEXT("SemiBold"), 17, ENexusColor::Text, 320, true);
	SetText(ENexusTextRole::OrnateButton, true, TEXT("Medium"), 24, ENexusColor::Text, 200);
	SetText(ENexusTextRole::Field, false, TEXT("SemiBold"), 18, ENexusColor::Text);

	// Without textures the same look is drawn with plain boxes; DA_NexusUITheme puts the artwork in.
	const auto Box = [this](ENexusColor Fill, float FillOpacity, ENexusColor Outline, float OutlineOpacity, float Width = 1.0f)
	{
		return FSlateRoundedBoxBrush(GetColor(Fill, FillOpacity), 0.0f, GetColor(Outline, OutlineOpacity), Width);
	};
	const auto SetBrush = [this](ENexusBrush Brush, const FSlateBrush& Value)
	{
		Brushes[static_cast<int32>(Brush)] = Value;
	};
	SetBrush(ENexusBrush::Backdrop, FSlateColorBrush(GetColor(ENexusColor::Background, 0.88f)));
	SetBrush(ENexusBrush::Header, FSlateColorBrush(GetColor(ENexusColor::Background, 0.94f)));
	SetBrush(ENexusBrush::PanelBackground, FSlateColorBrush(GetColor(ENexusColor::Panel, 0.97f)));
	SetBrush(ENexusBrush::PanelFrame, Box(ENexusColor::Panel, 0.0f, ENexusColor::Brass, 0.9f));
	SetBrush(ENexusBrush::InsetFrame, Box(ENexusColor::Background, 0.55f, ENexusColor::Brass, 0.55f));
	SetBrush(ENexusBrush::Divider, FSlateColorBrush(GetColor(ENexusColor::Brass, 0.6f)));
	SetBrush(ENexusBrush::Ornament, FSlateColorBrush(GetColor(ENexusColor::Accent, 0.8f)));
	SetBrush(ENexusBrush::Rule, FSlateColorBrush(GetColor(ENexusColor::Surface, 0.9f)));
	SetBrush(ENexusBrush::SlotEmpty, Box(ENexusColor::Background, 0.92f, ENexusColor::Surface, 1.0f));
	SetBrush(ENexusBrush::SlotHover, Box(ENexusColor::Accent, 0.06f, ENexusColor::Brass, 1.0f));
	SetBrush(ENexusBrush::SlotSelected, Box(ENexusColor::Accent, 0.10f, ENexusColor::Accent, 1.0f, 2.0f));
	SetBrush(ENexusBrush::SlotRefused, Box(ENexusColor::Health, 0.12f, ENexusColor::Health, 1.0f));
	SetBrush(ENexusBrush::RarityUncommon, Box(ENexusColor::Stamina, 0.0f, ENexusColor::Stamina, 1.0f, 2.0f));
	SetBrush(ENexusBrush::RarityRare, Box(ENexusColor::Focus, 0.0f, ENexusColor::Focus, 1.0f, 2.0f));
	SetBrush(ENexusBrush::RarityEpic, Box(ENexusColor::Accent, 0.0f, ENexusColor::Accent, 1.0f, 2.0f));
	SetBrush(ENexusBrush::KeyCap, Box(ENexusColor::Background, 0.9f, ENexusColor::Muted, 0.7f));
	SetBrush(ENexusBrush::Well, FSlateColorBrush(GetColor(ENexusColor::Background, 0.6f)));
	SetBrush(ENexusBrush::LoginBackground, FSlateColorBrush(GetColor(ENexusColor::Background)));
	SetBrush(ENexusBrush::Logo, FSlateNoResource());
	SetBrush(ENexusBrush::Vignette, FSlateNoResource());
	for (ENexusBrush Layer : { ENexusBrush::OrnatePlate, ENexusBrush::OrnateFrame, ENexusBrush::OrnatePlateDisabled, ENexusBrush::OrnateFrameDisabled, ENexusBrush::OrnateGlow })
	{
		SetBrush(Layer, FSlateNoResource());
	}

	BarBackground = Box(ENexusColor::Background, 0.95f, ENexusColor::Brass, 0.5f);
	BarFills[static_cast<int32>(ENexusBarKind::Neutral)] = FSlateColorBrush(GetColor(ENexusColor::Accent, 0.85f));
	BarFills[static_cast<int32>(ENexusBarKind::Health)] = FSlateColorBrush(GetColor(ENexusColor::Health));
	BarFills[static_cast<int32>(ENexusBarKind::Stamina)] = FSlateColorBrush(GetColor(ENexusColor::Stamina));
	BarFills[static_cast<int32>(ENexusBarKind::Focus)] = FSlateColorBrush(GetColor(ENexusColor::Focus));

	// Buttons: a dark plate with a brass edge; warmer and brighter-edged when hovered, never glossy.
	FButtonStyle Plate;
	Plate.Normal = Box(ENexusColor::Background, 0.96f, ENexusColor::Brass, 0.75f);
	Plate.Hovered = Box(ENexusColor::Accent, 0.16f, ENexusColor::Accent, 1.0f);
	Plate.Pressed = Box(ENexusColor::Accent, 0.08f, ENexusColor::Brass, 1.0f);
	Plate.Disabled = Box(ENexusColor::Background, 0.6f, ENexusColor::Muted, 0.3f);
	Plate.NormalForeground = GetColor(ENexusColor::Text);
	Plate.HoveredForeground = GetColor(ENexusColor::Text);
	Plate.PressedForeground = GetColor(ENexusColor::Accent);
	Plate.DisabledForeground = GetColor(ENexusColor::Muted, 0.5f);
	Plate.NormalPadding = FMargin(18.0f, 7.0f);
	Plate.PressedPadding = FMargin(18.0f, 8.0f, 18.0f, 6.0f);

	FButtonStyle Lit = Plate;
	Lit.Normal = Box(ENexusColor::Accent, 0.12f, ENexusColor::Accent, 0.9f);

	// Tabs and pages carry no plate until they are chosen: the words are enough.
	FButtonStyle Bare = Plate;
	Bare.Normal = FSlateNoResource();
	Bare.Hovered = FSlateNoResource();
	Bare.Pressed = FSlateNoResource();
	Bare.Disabled = FSlateNoResource();
	Bare.NormalForeground = GetColor(ENexusColor::Muted);
	Bare.DisabledForeground = GetColor(ENexusColor::Muted, 0.55f);

	FButtonStyle BareChosen = Bare;
	BareChosen.NormalForeground = GetColor(ENexusColor::Text);
	BareChosen.Normal = FSlateColorBrush(GetColor(ENexusColor::Accent, 0.06f));
	BareChosen.Hovered = BareChosen.Normal;
	BareChosen.Pressed = BareChosen.Normal;

	FButtonStyle Cross = Plate;
	Cross.NormalPadding = FMargin(0.0f);
	Cross.PressedPadding = FMargin(0.0f);

	const auto SetButton = [this](ENexusButtonVariant Variant, const FButtonStyle& Normal, const FButtonStyle& Selected)
	{
		Buttons[static_cast<int32>(Variant)] = Normal;
		SelectedButtons[static_cast<int32>(Variant)] = Selected;
	};
	SetButton(ENexusButtonVariant::Secondary, Plate, Lit);
	SetButton(ENexusButtonVariant::Primary, Lit, Lit);
	SetButton(ENexusButtonVariant::Tab, Bare, Lit);
	SetButton(ENexusButtonVariant::Nav, Bare, BareChosen);
	SetButton(ENexusButtonVariant::Close, Cross, Cross);
	FButtonStyle Grand = Lit;
	Grand.NormalForeground = GetColor(ENexusColor::Text);
	Grand.HoveredForeground = FLinearColor::White;
	Grand.NormalPadding = FMargin(56.0f, 10.0f);
	Grand.PressedPadding = FMargin(56.0f, 11.0f, 56.0f, 9.0f);
	SetButton(ENexusButtonVariant::Hero, Grand, Grand);

	// Widgets don't exist on a dedicated server, and the engine font may not be loaded there.
	if (!IsRunningDedicatedServer())
	{
		static ConstructorHelpers::FObjectFinder<UFont> DefaultFont(*UWidget::GetDefaultFontName());
		TitleFont = DefaultFont.Object;
		BodyFont = DefaultFont.Object;
	}
}

const UNexusUITheme* UNexusUITheme::Get()
{
	if (const UNexusUITheme* Theme = GetDefault<UNexusUISettings>()->Theme.LoadSynchronous())
	{
#if WITH_EDITOR
		// In the editor a texture is built in the background and stands in blurred until then; Slate keeps what it
		// first got, so a slot's thin frame would stay missing. Wait for the theme's pictures once.
		static TWeakObjectPtr<const UNexusUITheme> Finished;
		if (Finished != Theme)
		{
			Finished = Theme;
			TArray<UTexture*> Textures;
			const auto Add = [&Textures](const FSlateBrush& Brush)
			{
				if (UTexture* Texture = Cast<UTexture>(Brush.GetResourceObject()))
				{
					Textures.AddUnique(Texture);
				}
			};
			for (const FSlateBrush& Brush : Theme->Brushes)
			{
				Add(Brush);
			}
			for (const FButtonStyle* Styles : { Theme->Buttons, Theme->SelectedButtons })
			{
				for (int32 Index = 0; Index < static_cast<int32>(ENexusButtonVariant::Count); ++Index)
				{
					Add(Styles[Index].Normal);
					Add(Styles[Index].Hovered);
					Add(Styles[Index].Pressed);
					Add(Styles[Index].Disabled);
				}
			}
			FTextureCompilingManager::Get().FinishCompilation(Textures);
		}
#endif
		return Theme;
	}
	return GetDefault<UNexusUITheme>();
}

FEditableTextBoxStyle UNexusUITheme::GetTextBoxStyle() const
{
	const auto Box = [this](float FillOpacity, ENexusColor Outline, float OutlineOpacity)
	{
		return FSlateRoundedBoxBrush(GetColor(ENexusColor::Background, FillOpacity), 0.0f, GetColor(Outline, OutlineOpacity), 1.0f);
	};
	const FSlateFontInfo Font = GetFont(ENexusTextRole::Field);
	FEditableTextBoxStyle Style;
	Style.SetBackgroundImageNormal(Box(0.82f, ENexusColor::Brass, 0.7f));
	Style.SetBackgroundImageHovered(Box(0.82f, ENexusColor::Brass, 1.0f));
	Style.SetBackgroundImageFocused(Box(0.9f, ENexusColor::Accent, 1.0f));
	Style.SetBackgroundImageReadOnly(Box(0.6f, ENexusColor::Muted, 0.3f));
	Style.SetBackgroundColor(FLinearColor::White);
	Style.SetForegroundColor(GetColor(ENexusColor::Text));
	Style.SetFocusedForegroundColor(GetColor(ENexusColor::Text));
	Style.SetReadOnlyForegroundColor(GetColor(ENexusColor::Muted));
	Style.SetPadding(FMargin(14.0f, 9.0f));
	Style.SetFont(Font);
	Style.TextStyle.SetFont(Font);
	Style.TextStyle.SetColorAndOpacity(GetColor(ENexusColor::Text));
	return Style;
}

FLinearColor UNexusUITheme::GetColor(ENexusColor Color, float Opacity) const
{
	// The palette is written as sRGB; Slate works in linear.
	FLinearColor Linear = FLinearColor::FromSRGBColor(Palette[FMath::Clamp(static_cast<int32>(Color), 0, static_cast<int32>(ENexusColor::Count) - 1)]);
	Linear.A = Opacity;
	return Linear;
}

FSlateFontInfo UNexusUITheme::GetFont(ENexusTextRole Role) const
{
	const FNexusTextStyle& Style = TextStyles[static_cast<int32>(Role)];
	FSlateFontInfo Font(Style.bTitleFont ? TitleFont.Get() : BodyFont.Get(), Style.Size, Style.Typeface);
	Font.LetterSpacing = Style.LetterSpacing;
	return Font;
}

FSlateColor UNexusUITheme::GetTextColor(ENexusTextRole Role) const
{
	const FNexusTextStyle& Style = TextStyles[static_cast<int32>(Role)];
	return Style.bUseButtonColor ? FSlateColor::UseForeground() : FSlateColor(GetColor(Style.Color));
}

const FButtonStyle& UNexusUITheme::GetButtonStyle(ENexusButtonVariant Variant, bool bSelected) const
{
	return (bSelected ? SelectedButtons : Buttons)[static_cast<int32>(Variant)];
}

FProgressBarStyle UNexusUITheme::GetBarStyle(ENexusBarKind Kind) const
{
	FProgressBarStyle Style;
	Style.BackgroundImage = BarBackground;
	Style.FillImage = BarFills[static_cast<int32>(Kind)];
	Style.MarqueeImage = Style.FillImage;
	Style.EnableFillAnimation = false;
	return Style;
}
