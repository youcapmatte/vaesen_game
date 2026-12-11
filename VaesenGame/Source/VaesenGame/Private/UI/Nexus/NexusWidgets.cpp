#include "UI/Nexus/NexusWidgets.h"

#include "Widgets/Images/SImage.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SBox.h"
#include "Widgets/SBoxPanel.h"
#include "Widgets/SNullWidget.h"
#include "Widgets/Text/STextBlock.h"

#define LOCTEXT_NAMESPACE "NexusWidgets"

namespace NexusWidgets
{
	FText PaletteCategory() { return LOCTEXT("Category", "Nexus"); }
}

// ---- Text ----

TSharedRef<SWidget> UNexusTextBlock::RebuildWidget()
{
	ApplyTheme();
	return Super::RebuildWidget();
}

void UNexusTextBlock::SetRole(ENexusTextRole InRole)
{
	Role = InRole;
	ApplyTheme();
}

void UNexusTextBlock::ApplyTheme()
{
	const UNexusUITheme* Theme = UNexusUITheme::Get();
	SetFont(Theme->GetFont(Role));
	SetColorAndOpacity(Theme->GetTextColor(Role));
	// Light text on dark panels reads without a shadow.
	SetShadowOffset(FVector2D::ZeroVector);
	SetShadowColorAndOpacity(FLinearColor::Transparent);
}

// ---- Button ----

TSharedRef<SWidget> UNexusButton::RebuildWidget()
{
	ApplyTheme();
	return Super::RebuildWidget();
}

void UNexusButton::SetSelected(bool bInSelected)
{
	if (bSelected != bInSelected)
	{
		bSelected = bInSelected;
		ApplyTheme();
	}
}

void UNexusButton::SetVariant(ENexusButtonVariant InVariant)
{
	Variant = InVariant;
	ApplyTheme();
}

void UNexusButton::ApplyTheme()
{
	SetStyle(UNexusUITheme::Get()->GetButtonStyle(Variant, bSelected));
}

// ---- Text box ----

TSharedRef<SWidget> UNexusEditableTextBox::RebuildWidget()
{
	WidgetStyle = UNexusUITheme::Get()->GetTextBoxStyle();
	return Super::RebuildWidget();
}

// ---- Image, border, bar ----

TSharedRef<SWidget> UNexusImage::RebuildWidget()
{
	SetBrush(UNexusUITheme::Get()->GetBrush(Picture));
	return Super::RebuildWidget();
}

TSharedRef<SWidget> UNexusBorder::RebuildWidget()
{
	SetBrush(UNexusUITheme::Get()->GetBrush(Picture));
	SetBrushColor(FLinearColor::White);
	return Super::RebuildWidget();
}

TSharedRef<SWidget> UNexusProgressBar::RebuildWidget()
{
	SetWidgetStyle(UNexusUITheme::Get()->GetBarStyle(Kind));
	SetFillColorAndOpacity(FLinearColor::White);
	// The fill lies inside the trough's edge.
	SetBorderPadding(FVector2D(1.0, 1.0));
	return Super::RebuildWidget();
}

// ---- Panel ----

UNexusPanel::UNexusPanel()
{
	bIsVariable = false;
	SetVisibilityInternal(ESlateVisibility::SelfHitTestInvisible);
}

TSharedRef<SWidget> UNexusPanel::RebuildWidget()
{
	const UNexusUITheme* Theme = UNexusUITheme::Get();
	BackgroundBrush = Theme->GetBrush(ENexusBrush::PanelBackground);
	FrameBrush = Theme->GetBrush(ENexusBrush::PanelFrame);

	MyFrame = SNew(SBorder)
		.BorderImage(&FrameBrush)
		.Padding(Padding);
	MyBackground = SNew(SBorder)
		.BorderImage(&BackgroundBrush)
		.Padding(0.0f)
		[
			MyFrame.ToSharedRef()
		];

	if (GetChildrenCount() > 0)
	{
		if (UWidget* Child = GetContentSlot()->Content)
		{
			MyFrame->SetContent(Child->TakeWidget());
		}
	}
	return MyBackground.ToSharedRef();
}

void UNexusPanel::SetPadding(FMargin InPadding)
{
	Padding = InPadding;
	if (MyFrame.IsValid())
	{
		MyFrame->SetPadding(Padding);
	}
}

void UNexusPanel::SynchronizeProperties()
{
	Super::SynchronizeProperties();
	if (MyFrame.IsValid())
	{
		MyFrame->SetPadding(Padding);
	}
}

void UNexusPanel::ReleaseSlateResources(bool bReleaseChildren)
{
	Super::ReleaseSlateResources(bReleaseChildren);
	MyFrame.Reset();
	MyBackground.Reset();
}

void UNexusPanel::OnSlotAdded(UPanelSlot* InSlot)
{
	if (MyFrame.IsValid() && InSlot->Content)
	{
		MyFrame->SetContent(InSlot->Content->TakeWidget());
	}
}

void UNexusPanel::OnSlotRemoved(UPanelSlot* InSlot)
{
	if (MyFrame.IsValid())
	{
		MyFrame->SetContent(SNullWidget::NullWidget);
	}
}

// ---- Key hint ----

TSharedRef<SWidget> UNexusKeyHint::RebuildWidget()
{
	const UNexusUITheme* Theme = UNexusUITheme::Get();
	KeyCapBrush = Theme->GetBrush(ENexusBrush::KeyCap);

	return SNew(SHorizontalBox)
		+ SHorizontalBox::Slot()
		.AutoWidth()
		.VAlign(VAlign_Center)
		[
			SNew(SBox)
			.MinDesiredWidth(26.0f)
			.HeightOverride(26.0f)
			[
				SNew(SBorder)
				.BorderImage(&KeyCapBrush)
				.Padding(FMargin(7.0f, 0.0f))
				.HAlign(HAlign_Center)
				.VAlign(VAlign_Center)
				[
					SAssignNew(MyKey, STextBlock)
					.Font(Theme->GetFont(ENexusTextRole::KeyCap))
					.ColorAndOpacity(Theme->GetTextColor(ENexusTextRole::KeyCap))
					.Text(Key)
				]
			]
		]
		+ SHorizontalBox::Slot()
		.AutoWidth()
		.VAlign(VAlign_Center)
		.Padding(FMargin(10.0f, 0.0f, 0.0f, 0.0f))
		[
			SAssignNew(MyLabel, STextBlock)
			.Font(Theme->GetFont(ENexusTextRole::Muted))
			.ColorAndOpacity(Theme->GetTextColor(ENexusTextRole::Muted))
			.Text(Label)
		];
}

void UNexusKeyHint::SetHint(FText InKey, FText InLabel)
{
	Key = InKey;
	Label = InLabel;
	SynchronizeProperties();
}

void UNexusKeyHint::SynchronizeProperties()
{
	Super::SynchronizeProperties();
	if (MyKey.IsValid())
	{
		MyKey->SetText(Key);
		MyLabel->SetText(Label);
	}
}

void UNexusKeyHint::ReleaseSlateResources(bool bReleaseChildren)
{
	Super::ReleaseSlateResources(bReleaseChildren);
	MyKey.Reset();
	MyLabel.Reset();
}

// ---- Stat row ----

TSharedRef<SWidget> UNexusStatRow::RebuildWidget()
{
	const UNexusUITheme* Theme = UNexusUITheme::Get();
	RuleBrush = Theme->GetBrush(ENexusBrush::Rule);

	return SNew(SVerticalBox)
		+ SVerticalBox::Slot()
		.AutoHeight()
		.Padding(FMargin(0.0f, 4.0f))
		[
			SNew(SHorizontalBox)
			+ SHorizontalBox::Slot()
			.FillWidth(1.0f)
			.VAlign(VAlign_Center)
			[
				SAssignNew(MyLabel, STextBlock)
				.Font(Theme->GetFont(ENexusTextRole::Muted))
				.ColorAndOpacity(Theme->GetTextColor(ENexusTextRole::Muted))
				.Text(Label)
			]
			+ SHorizontalBox::Slot()
			.AutoWidth()
			.VAlign(VAlign_Center)
			.Padding(FMargin(12.0f, 0.0f, 0.0f, 0.0f))
			[
				SAssignNew(MyValue, STextBlock)
				.Font(Theme->GetFont(ENexusTextRole::Value))
				.ColorAndOpacity(Theme->GetTextColor(ENexusTextRole::Value))
				.Text(Value)
			]
		]
		+ SVerticalBox::Slot()
		.AutoHeight()
		[
			SNew(SBox)
			.HeightOverride(1.0f)
			[
				SNew(SImage)
				.Image(&RuleBrush)
			]
		];
}

void UNexusStatRow::SetStat(FText InLabel, FText InValue)
{
	Label = InLabel;
	Value = InValue;
	SynchronizeProperties();
}

void UNexusStatRow::SynchronizeProperties()
{
	Super::SynchronizeProperties();
	if (MyLabel.IsValid())
	{
		MyLabel->SetText(Label);
		MyValue->SetText(Value);
	}
}

void UNexusStatRow::ReleaseSlateResources(bool bReleaseChildren)
{
	Super::ReleaseSlateResources(bReleaseChildren);
	MyLabel.Reset();
	MyValue.Reset();
}

#if WITH_EDITOR
const FText UNexusTextBlock::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusButton::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusEditableTextBox::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusImage::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusBorder::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusProgressBar::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusPanel::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusKeyHint::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
const FText UNexusStatRow::GetPaletteCategory() { return NexusWidgets::PaletteCategory(); }
#endif

#undef LOCTEXT_NAMESPACE
