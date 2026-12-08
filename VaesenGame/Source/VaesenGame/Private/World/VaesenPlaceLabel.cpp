#include "World/VaesenPlaceLabel.h"

#include "Blueprint/WidgetTree.h"
#include "Camera/PlayerCameraManager.h"
#include "Components/TextBlock.h"
#include "Components/VerticalBox.h"
#include "Components/VerticalBoxSlot.h"
#include "Components/WidgetComponent.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "TimerManager.h"

namespace
{
	UTextBlock* MakeLine(UWidgetTree* Tree, UVerticalBox* Box, int32 Size, const FLinearColor& Color)
	{
		UTextBlock* const Line = Tree->ConstructWidget<UTextBlock>();
		FSlateFontInfo Font = Line->GetFont();
		Font.Size = Size;
		Line->SetFont(Font);
		Line->SetColorAndOpacity(FSlateColor(Color));
		Line->SetShadowOffset(FVector2D(1.0, 1.0));
		Line->SetShadowColorAndOpacity(FLinearColor(0.0f, 0.0f, 0.0f, 0.85f));
		Line->SetJustification(ETextJustify::Center);
		UVerticalBoxSlot* const Slot = Box->AddChildToVerticalBox(Line);
		Slot->SetHorizontalAlignment(HAlign_Center);
		return Line;
	}
}

TSharedRef<SWidget> UVaesenPlaceLabelWidget::RebuildWidget()
{
	if (WidgetTree && !WidgetTree->RootWidget)
	{
		UVerticalBox* const Box = WidgetTree->ConstructWidget<UVerticalBox>(UVerticalBox::StaticClass(), TEXT("Root"));
		Box->SetVisibility(ESlateVisibility::HitTestInvisible);
		WidgetTree->RootWidget = Box;
		TitleText = MakeLine(WidgetTree, Box, 15, FLinearColor(0.96f, 0.92f, 0.8f));
		SubtitleText = MakeLine(WidgetTree, Box, 10, FLinearColor(0.82f, 0.8f, 0.74f));
	}
	return Super::RebuildWidget();
}

void UVaesenPlaceLabelWidget::SetLabel(const FText& Title, const FText& Subtitle, bool bNear)
{
	if (TitleText)
	{
		TitleText->SetText(Title);
	}
	if (SubtitleText)
	{
		SubtitleText->SetText(Subtitle);
		SubtitleText->SetVisibility(bNear && !Subtitle.IsEmpty() ? ESlateVisibility::HitTestInvisible : ESlateVisibility::Collapsed);
	}
}

AVaesenPlaceLabel::AVaesenPlaceLabel()
{
	PrimaryActorTick.bCanEverTick = false;

	Widget = CreateDefaultSubobject<UWidgetComponent>(TEXT("Label"));
	Widget->SetWidgetSpace(EWidgetSpace::Screen);
	Widget->SetDrawAtDesiredSize(true);
	Widget->SetWidgetClass(UVaesenPlaceLabelWidget::StaticClass());
	Widget->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Widget->SetVisibility(false);
	SetRootComponent(Widget);
}

void AVaesenPlaceLabel::BeginPlay()
{
	Super::BeginPlay();

	if (GetNetMode() != NM_DedicatedServer)
	{
		// Not all at once: a town has many.
		GetWorldTimerManager().SetTimer(RefreshTimer, this, &AVaesenPlaceLabel::Refresh, 0.4f, true, FMath::FRandRange(0.05f, 0.4f));
	}
}

void AVaesenPlaceLabel::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
	GetWorldTimerManager().ClearTimer(RefreshTimer);
	Super::EndPlay(EndPlayReason);
}

void AVaesenPlaceLabel::Refresh()
{
	const APlayerController* const Player = GetWorld()->GetFirstPlayerController();
	if (!Player || !Player->IsLocalController() || !Player->PlayerCameraManager)
	{
		return;
	}

	const double Distance = FVector::Dist(Player->PlayerCameraManager->GetCameraLocation(), GetActorLocation());
	const int32 NowShown = Distance > Range ? 0 : Distance > Range * 0.5 ? 1 : 2;
	if (NowShown == Shown)
	{
		return;
	}
	Shown = NowShown;
	Widget->SetVisibility(NowShown > 0);
	if (NowShown > 0)
	{
		if (!Widget->GetWidget())
		{
			Widget->InitWidget();
		}
		if (UVaesenPlaceLabelWidget* const Label = Cast<UVaesenPlaceLabelWidget>(Widget->GetWidget()))
		{
			Label->SetLabel(Title, Subtitle, NowShown > 1);
		}
	}
}
