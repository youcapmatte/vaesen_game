#include "UI/Notes/SVaesenNotes.h"

#include "Styling/CoreStyle.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SBox.h"
#include "Widgets/Layout/SScrollBox.h"
#include "Widgets/SBoxPanel.h"
#include "Widgets/SOverlay.h"
#include "Widgets/Text/STextBlock.h"

void SVaesenNotes::Construct(const FArguments& InArgs)
{
	SetVisibility(EVisibility::HitTestInvisible);

	const TSharedRef<SVerticalBox> List = SNew(SVerticalBox);
	List->AddSlot()
		.AutoHeight()
		.Padding(0.0f, 0.0f, 0.0f, 10.0f)
		[
			SNew(STextBlock)
			.Text(FText::FromString(InArgs._Title))
			.Font(FCoreStyle::GetDefaultFontStyle("Bold", 16))
			.ColorAndOpacity(FLinearColor(0.95f, 0.9f, 0.78f))
			.AutoWrapText(true)
		];

	if (InArgs._Lines.IsEmpty())
	{
		List->AddSlot().AutoHeight()
		[
			SNew(STextBlock)
			.Text(FText::FromString(TEXT("Nothing is written here yet.")))
			.Font(FCoreStyle::GetDefaultFontStyle("Italic", 11))
			.ColorAndOpacity(FLinearColor(0.8f, 0.8f, 0.8f))
		];
	}

	for (const FString& Line : InArgs._Lines)
	{
		List->AddSlot()
			.AutoHeight()
			.Padding(0.0f, 0.0f, 0.0f, 7.0f)
			[
				SNew(STextBlock)
				.Text(FText::FromString(Line))
				.Font(FCoreStyle::GetDefaultFontStyle("Regular", 11))
				.ColorAndOpacity(FLinearColor(0.92f, 0.92f, 0.9f))
				.AutoWrapText(true)
			];
	}

	ChildSlot
	[
		SNew(SOverlay)
		+ SOverlay::Slot()
		.HAlign(HAlign_Left)
		.VAlign(VAlign_Top)
		.Padding(FMargin(30.0f, 60.0f, 0.0f, 170.0f))
		[
			SNew(SBox)
			.WidthOverride(520.0f)
			[
				SNew(SBorder)
				.BorderImage(FCoreStyle::Get().GetBrush("WhiteBrush"))
				.BorderBackgroundColor(FLinearColor(0.02f, 0.02f, 0.03f, 0.82f))
				.Padding(FMargin(18.0f, 14.0f))
				[
					SNew(SScrollBox)
					+ SScrollBox::Slot()
					[
						List
					]
				]
			]
		]
	];
}
