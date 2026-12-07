#include "UI/Notes/SVaesenNotes.h"

#include "Styling/CoreStyle.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SBox.h"
#include "Widgets/Layout/SScrollBox.h"
#include "Widgets/Input/SButton.h"
#include "Widgets/SBoxPanel.h"
#include "Widgets/SOverlay.h"
#include "Widgets/Text/STextBlock.h"

void SVaesenNotes::Construct(const FArguments& InArgs)
{
	const bool bHasDeeds = !InArgs._DeedIds.IsEmpty();
	SetVisibility(bHasDeeds ? EVisibility::SelfHitTestInvisible : EVisibility::HitTestInvisible);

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

	if (bHasDeeds)
	{
		List->AddSlot()
			.AutoHeight()
			.Padding(0.0f, 8.0f, 0.0f, 6.0f)
			[
				SNew(STextBlock)
				.Text(FText::FromString(TEXT("Do now, where you stand:")))
				.Font(FCoreStyle::GetDefaultFontStyle("Bold", 12))
				.ColorAndOpacity(FLinearColor(0.95f, 0.9f, 0.78f))
			];
	}

	for (int32 Index = 0; Index < InArgs._DeedIds.Num(); ++Index)
	{
		const FString DeedId = InArgs._DeedIds[Index];
		const FOnVaesenDeedChosen OnChosen = InArgs._OnDeedChosen;
		List->AddSlot()
			.AutoHeight()
			.Padding(0.0f, 0.0f, 0.0f, 6.0f)
			[
				SNew(SButton)
				.OnClicked_Lambda([DeedId, OnChosen]()
				{
					OnChosen.ExecuteIfBound(DeedId);
					return FReply::Handled();
				})
				[
					SNew(STextBlock)
					.Text(FText::FromString(FString::Printf(TEXT("%d. %s"), Index + 1, InArgs._DeedLabels.IsValidIndex(Index) ? *InArgs._DeedLabels[Index] : *DeedId)))
					.Font(FCoreStyle::GetDefaultFontStyle("Regular", 11))
					.ColorAndOpacity(FLinearColor(0.98f, 0.95f, 0.85f))
					.AutoWrapText(true)
				]
			];
	}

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
		.Visibility(EVisibility::SelfHitTestInvisible)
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
