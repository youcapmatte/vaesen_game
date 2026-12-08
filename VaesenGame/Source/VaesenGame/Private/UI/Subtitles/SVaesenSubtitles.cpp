#include "UI/Subtitles/SVaesenSubtitles.h"

#include "Components/CapsuleComponent.h"
#include "Fonts/FontMeasure.h"
#include "Framework/Application/SlateApplication.h"
#include "GameFramework/Character.h"
#include "GameFramework/PlayerController.h"
#include "Rendering/DrawElements.h"
#include "Styling/CoreStyle.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SBox.h"
#include "Widgets/SBoxPanel.h"
#include "Widgets/SOverlay.h"
#include "Widgets/Text/STextBlock.h"

namespace
{
	// At most this many speakers at once; the one who has been silent longest makes room.
	constexpr int32 MaxLines = 3;

	// How long a sentence stays up: a moment to find it, plus reading time. Usually the next sentence replaces it first.
	constexpr double BaseSeconds = 2.0;
	constexpr double SecondsPerCharacter = 0.07;
	constexpr double MaxSeconds = 12.0;

	constexpr float WrapWidth = 900.0f;
	// Clear of the quick bar.
	constexpr float BottomPadding = 150.0f;

	// The speaker's name over their head: this far above the top of the head (cm), in the colour their line has.
	constexpr float MarkAboveHead = 22.0f;
	constexpr int32 MarkFontSize = 15;
	const FLinearColor SpeakerColor(1.0f, 0.86f, 0.45f);
}

void SVaesenSubtitles::Construct(const FArguments& InArgs)
{
	SetVisibility(EVisibility::HitTestInvisible);
	SetCanTick(true);

	ChildSlot
	[
		SNew(SOverlay)
		+ SOverlay::Slot()
		.HAlign(HAlign_Center)
		.VAlign(VAlign_Bottom)
		.Padding(FMargin(40.0f, 0.0f, 40.0f, BottomPadding))
		[
			SAssignNew(Box, SVerticalBox)
		]
	];
}

void SVaesenSubtitles::Say(const FString& Key, const FString& Speaker, const FString& Text, const AActor* Actor, const APlayerController* InViewer)
{
	Lines.RemoveAll([&Key](const FLine& Line) { return Line.Key == Key; });
	if (!Text.IsEmpty())
	{
		while (Lines.Num() >= MaxLines)
		{
			Lines.RemoveAt(0);
		}
		FLine& Line = Lines.AddDefaulted_GetRef();
		Line.Key = Key;
		Line.Speaker = Speaker;
		Line.Text = Text;
		Line.Actor = Actor;
		if (InViewer)
		{
			Viewer = InViewer;
		}
		Line.Until = FSlateApplication::Get().GetCurrentTime() + FMath::Min(BaseSeconds + SecondsPerCharacter * Text.Len(), MaxSeconds);
	}
	Rebuild();
}

void SVaesenSubtitles::Tick(const FGeometry& AllottedGeometry, const double InCurrentTime, const float InDeltaTime)
{
	SCompoundWidget::Tick(AllottedGeometry, InCurrentTime, InDeltaTime);
	if (Lines.RemoveAll([InCurrentTime](const FLine& Line) { return Line.Until <= InCurrentTime; }) > 0)
	{
		Rebuild();
	}
}

int32 SVaesenSubtitles::OnPaint(const FPaintArgs& Args, const FGeometry& AllottedGeometry, const FSlateRect& MyCullingRect, FSlateWindowElementList& OutDrawElements,
	int32 LayerId, const FWidgetStyle& InWidgetStyle, bool bParentEnabled) const
{
	LayerId = SCompoundWidget::OnPaint(Args, AllottedGeometry, MyCullingRect, OutDrawElements, LayerId, InWidgetStyle, bParentEnabled);
	const APlayerController* const Player = Viewer.Get();
	if (!Player)
	{
		return LayerId;
	}

	const FSlateFontInfo Font = FCoreStyle::GetDefaultFontStyle("Bold", MarkFontSize);
	const TSharedRef<FSlateFontMeasure> Measure = FSlateApplication::Get().GetRenderer()->GetFontMeasureService();
	const FSlateBrush* const White = FCoreStyle::Get().GetBrush("WhiteBrush");
	const float Scale = AllottedGeometry.Scale > 0.0f ? AllottedGeometry.Scale : 1.0f;
	for (const FLine& Line : Lines)
	{
		const AActor* const Actor = Line.Actor.Get();
		if (!Actor || Line.Speaker.IsEmpty())
		{
			continue;
		}

		const ACharacter* const Character = Cast<ACharacter>(Actor);
		const float HalfHeight = Character && Character->GetCapsuleComponent() ? Character->GetCapsuleComponent()->GetScaledCapsuleHalfHeight() : 90.0f;
		FVector2D Screen;
		if (!Player->ProjectWorldLocationToScreen(Actor->GetActorLocation() + FVector(0.0, 0.0, HalfHeight + MarkAboveHead), Screen, true))
		{
			continue;
		}

		// Screen is in pixels of the viewport, which this widget fills; Slate draws in its own units.
		const FVector2D At = Screen / Scale;
		const FVector2D TextSize = Measure->Measure(Line.Speaker, Font);
		const FVector2D Pad(10.0, 4.0);
		const FVector2D BoxSize = TextSize + Pad * 2.0;
		const FVector2D BoxAt(At.X - BoxSize.X * 0.5, At.Y - BoxSize.Y);
		FSlateDrawElement::MakeBox(OutDrawElements, LayerId + 1, AllottedGeometry.ToPaintGeometry(BoxSize, FSlateLayoutTransform(BoxAt)), White,
			ESlateDrawEffect::None, FLinearColor(0.0f, 0.0f, 0.0f, 0.65f));
		// A bar under the name in the speaker's colour, so the mark reads as "speaking" at a glance.
		FSlateDrawElement::MakeBox(OutDrawElements, LayerId + 2, AllottedGeometry.ToPaintGeometry(FVector2D(BoxSize.X, 3.0), FSlateLayoutTransform(FVector2D(BoxAt.X, BoxAt.Y + BoxSize.Y - 3.0))), White,
			ESlateDrawEffect::None, SpeakerColor);
		FSlateDrawElement::MakeText(OutDrawElements, LayerId + 2, AllottedGeometry.ToPaintGeometry(TextSize, FSlateLayoutTransform(BoxAt + Pad)), Line.Speaker, Font,
			ESlateDrawEffect::None, SpeakerColor);
	}
	return LayerId + 2;
}

void SVaesenSubtitles::Rebuild()
{
	Box->ClearChildren();
	for (const FLine& Line : Lines)
	{
		Box->AddSlot()
		.AutoHeight()
		.HAlign(HAlign_Center)
		.Padding(0.0f, 3.0f)
		[
			SNew(SBorder)
			.BorderImage(FCoreStyle::Get().GetBrush("WhiteBrush"))
			.BorderBackgroundColor(FLinearColor(0.0f, 0.0f, 0.0f, 0.6f))
			.Padding(FMargin(14.0f, 6.0f))
			[
				SNew(STextBlock)
				.Text(FText::FromString(Line.Speaker.IsEmpty() ? Line.Text : FString::Printf(TEXT("%s: %s"), *Line.Speaker, *Line.Text)))
				.Font(FCoreStyle::GetDefaultFontStyle(Line.Speaker.IsEmpty() ? "Italic" : "Regular", 18))
				.ColorAndOpacity(Line.Speaker.IsEmpty() ? FLinearColor(0.85f, 0.82f, 0.7f) : FLinearColor::White)
				.ShadowOffset(FVector2D(1.0f, 1.0f))
				.ShadowColorAndOpacity(FLinearColor(0.0f, 0.0f, 0.0f, 0.8f))
				.Justification(ETextJustify::Center)
				.AutoWrapText(false)
				.WrapTextAt(WrapWidth)
			]
		];
	}
}
