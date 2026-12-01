#include "UI/Subtitles/SVaesenSubtitles.h"

#include "Framework/Application/SlateApplication.h"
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

void SVaesenSubtitles::Say(const FString& Key, const FString& Speaker, const FString& Text)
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
