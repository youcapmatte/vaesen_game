#include "UI/Nexus/VaesenOrnateButton.h"

#include "Components/Button.h"
#include "Components/Image.h"
#include "Components/OverlaySlot.h"
#include "Components/SizeBox.h"
#include "Components/TextBlock.h"
#include "Kismet/GameplayStatics.h"
#include "Sound/SoundBase.h"
#include "Styling/SlateTypes.h"
#include "UI/Nexus/NexusUITheme.h"

namespace
{
	/** The height the pictures are drawn at, and the one they are drawn for on a 1080p screen. */
	constexpr float NativeHeight = 144.0f;
	constexpr float ShownHeight = 72.0f;
	constexpr float TransitionSeconds = 0.15f;
}

void UVaesenOrnateButton::NativePreConstruct()
{
	Super::NativePreConstruct();
	ApplyTheme();
	GoToState(true);
}

void UVaesenOrnateButton::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	if (Btn_Action)
	{
		Btn_Action->OnClicked.AddDynamic(this, &UVaesenOrnateButton::HandleClicked);
		Btn_Action->OnHovered.AddDynamic(this, &UVaesenOrnateButton::HandleHovered);
		Btn_Action->OnUnhovered.AddDynamic(this, &UVaesenOrnateButton::HandleUnhovered);
		Btn_Action->OnPressed.AddDynamic(this, &UVaesenOrnateButton::HandlePressed);
		Btn_Action->OnReleased.AddDynamic(this, &UVaesenOrnateButton::HandleReleased);
	}
}

void UVaesenOrnateButton::NativeDestruct()
{
	FTSTicker::RemoveTicker(AnimationHandle);
	AnimationHandle.Reset();
	bHovered = bFocused = bPressed = false;
	Super::NativeDestruct();
}

void UVaesenOrnateButton::SetButtonText(const FText& InText)
{
	ButtonText = InText;
	if (Txt_Label)
	{
		Txt_Label->SetText(ButtonText);
	}
}

void UVaesenOrnateButton::SetButtonSize(float InWidth, float InHeight)
{
	ButtonWidth = InWidth;
	ButtonHeight = InHeight;
	ApplyTheme();
}

void UVaesenOrnateButton::SetIsEnabled(bool bInIsEnabled)
{
	Super::SetIsEnabled(bInIsEnabled);
	if (!bInIsEnabled)
	{
		bHovered = bPressed = false;
	}
	ApplyTheme();
	GoToState();
}

void UVaesenOrnateButton::ApplyTheme()
{
	const UNexusUITheme* Theme = UNexusUITheme::Get();
	const bool bEnabled = GetIsEnabled();

	if (Size)
	{
		Size->SetWidthOverride(ButtonWidth);
		Size->SetHeightOverride(ButtonHeight);
	}
	if (NativeSize)
	{
		// The layers keep the height they are drawn at; a wider button is a wider middle, the ends keep their shape.
		NativeSize->SetWidthOverride(ButtonWidth * NativeHeight / FMath::Max(ButtonHeight, 1.0f));
		NativeSize->SetHeightOverride(NativeHeight);
	}
	if (Btn_Action)
	{
		// The layers are the button's look: it draws nothing itself.
		FButtonStyle Style;
		Style.Normal = Style.Hovered = Style.Pressed = Style.Disabled = FSlateNoResource();
		Style.NormalPadding = Style.PressedPadding = FMargin(0.0f);
		Btn_Action->SetStyle(Style);
		Btn_Action->SetColorAndOpacity(FLinearColor::White);
		Btn_Action->SetBackgroundColor(FLinearColor::White);
	}
	if (Img_Plate)
	{
		Img_Plate->SetBrush(Theme->GetBrush(bEnabled ? ENexusBrush::OrnatePlate : ENexusBrush::OrnatePlateDisabled));
		Img_Plate->SetVisibility(ESlateVisibility::HitTestInvisible);
	}
	if (Img_Frame)
	{
		Img_Frame->SetBrush(Theme->GetBrush(bEnabled ? ENexusBrush::OrnateFrame : ENexusBrush::OrnateFrameDisabled));
		Img_Frame->SetVisibility(ESlateVisibility::HitTestInvisible);
	}
	for (UImage* Glow : { Img_GlowTop.Get(), Img_GlowBottom.Get() })
	{
		if (Glow)
		{
			Glow->SetBrush(Theme->GetBrush(ENexusBrush::OrnateGlow));
			Glow->SetVisibility(ESlateVisibility::HitTestInvisible);
			// Centred on the frame's top or bottom line, over the middle two thirds of the button.
			if (UOverlaySlot* GlowSlot = Cast<UOverlaySlot>(Glow->Slot))
			{
				const float Side = ButtonWidth * NativeHeight / FMath::Max(ButtonHeight, 1.0f) * 0.17f;
				const bool bTop = Glow == Img_GlowTop;
				GlowSlot->SetPadding(FMargin(Side, bTop ? -22.0f : 0.0f, Side, bTop ? 0.0f : -22.0f));
			}
		}
	}
	if (Txt_Label)
	{
		// The role's size is the one seen at 1080p; the layers are drawn larger and scaled down.
		FSlateFontInfo Font = Theme->GetFont(ENexusTextRole::OrnateButton);
		Font.Size *= NativeHeight / ShownHeight;
		Txt_Label->SetFont(Font);
		Txt_Label->SetText(ButtonText);
		Txt_Label->SetJustification(ETextJustify::Center);
		Txt_Label->SetColorAndOpacity(bEnabled ? Theme->GetColor(ENexusColor::Text) : Theme->GetColor(ENexusColor::Muted, 0.6f));
		Txt_Label->SetShadowOffset(FVector2D(0.0, 3.0));
		Txt_Label->SetShadowColorAndOpacity(FLinearColor(0.0f, 0.0f, 0.0f, 0.65f));
		Txt_Label->SetVisibility(ESlateVisibility::HitTestInvisible);
	}
}

UVaesenOrnateButton::FLook UVaesenOrnateButton::GetTargetLook() const
{
	// The plate's picture is as bright as it gets; the states darken it.
	if (!GetIsEnabled())
	{
		return { 1.0f, 0.0f, 1.0f };
	}
	if (bPressed)
	{
		return { 0.42f, 0.25f, 0.985f };
	}
	if (bHovered || bFocused)
	{
		return { 1.0f, 1.0f, 1.0f };
	}
	return { 0.62f, 0.45f, 1.0f };
}

void UVaesenOrnateButton::GoToState(bool bAtOnce)
{
	FTSTicker::RemoveTicker(AnimationHandle);
	AnimationHandle.Reset();
	// In the designer there is no time passing: show the state as it is.
	if (bAtOnce || !bEnableHoverAnimation || IsDesignTime())
	{
		Progress = 1.0f;
		ApplyLook(GetTargetLook());
		return;
	}
	From = Current;
	Progress = 0.0f;
	// Only while it is changing: nothing runs for a button at rest.
	AnimationHandle = FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateUObject(this, &UVaesenOrnateButton::Animate));
}

bool UVaesenOrnateButton::Animate(float DeltaTime)
{
	Progress = FMath::Min(1.0f, Progress + DeltaTime / TransitionSeconds);
	const float Eased = FMath::InterpEaseOut(0.0f, 1.0f, Progress, 2.0f);
	const FLook Target = GetTargetLook();
	ApplyLook({ FMath::Lerp(From.Plate, Target.Plate, Eased), FMath::Lerp(From.Glow, Target.Glow, Eased), FMath::Lerp(From.Scale, Target.Scale, Eased) });
	if (Progress >= 1.0f)
	{
		AnimationHandle.Reset();
		return false;
	}
	return true;
}

void UVaesenOrnateButton::ApplyLook(const FLook& Look)
{
	Current = Look;
	if (Img_Plate)
	{
		Img_Plate->SetColorAndOpacity(FLinearColor(Look.Plate, Look.Plate, Look.Plate, 1.0f));
	}
	for (UImage* Glow : { Img_GlowTop.Get(), Img_GlowBottom.Get() })
	{
		if (Glow)
		{
			Glow->SetRenderOpacity(FMath::Clamp(Look.Glow * GlowIntensity, 0.0f, 1.0f));
		}
	}
	if (NativeSize)
	{
		NativeSize->SetRenderTransformPivot(FVector2D(0.5, 0.5));
		NativeSize->SetRenderScale(FVector2D(Look.Scale, Look.Scale));
	}
}

void UVaesenOrnateButton::PlaySound(USoundBase* Sound) const
{
	if (Sound && !IsDesignTime())
	{
		UGameplayStatics::PlaySound2D(this, Sound);
	}
}

void UVaesenOrnateButton::HandleClicked()
{
	if (bEnableClickSound)
	{
		PlaySound(ClickSound);
	}
	OnClicked.Broadcast();
}

void UVaesenOrnateButton::HandleHovered()
{
	bHovered = true;
	if (bEnableHoverSound)
	{
		PlaySound(HoverSound);
	}
	GoToState();
}

void UVaesenOrnateButton::HandleUnhovered()
{
	bHovered = false;
	GoToState();
}

void UVaesenOrnateButton::HandlePressed()
{
	bPressed = true;
	GoToState();
}

void UVaesenOrnateButton::HandleReleased()
{
	bPressed = false;
	GoToState();
}

void UVaesenOrnateButton::NativeOnAddedToFocusPath(const FFocusEvent& InFocusEvent)
{
	Super::NativeOnAddedToFocusPath(InFocusEvent);
	// Reached with the keyboard or a gamepad: lit as under the mouse. A click with the mouse focuses it too, and
	// must not leave it lit after the mouse has gone.
	if (InFocusEvent.GetCause() != EFocusCause::Mouse && !bFocused)
	{
		bFocused = true;
		if (bEnableHoverSound)
		{
			PlaySound(HoverSound);
		}
		GoToState();
	}
}

void UVaesenOrnateButton::NativeOnRemovedFromFocusPath(const FFocusEvent& InFocusEvent)
{
	Super::NativeOnRemovedFromFocusPath(InFocusEvent);
	if (bFocused)
	{
		bFocused = false;
		GoToState();
	}
}

FReply UVaesenOrnateButton::NativeOnFocusReceived(const FGeometry& InGeometry, const FFocusEvent& InFocusEvent)
{
	// Focus given to the widget belongs to the button in it.
	if (Btn_Action)
	{
		Btn_Action->SetFocus();
		return FReply::Handled();
	}
	return Super::NativeOnFocusReceived(InGeometry, InFocusEvent);
}
