#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "GameFramework/Actor.h"
#include "VaesenPlaceLabel.generated.h"

class UTextBlock;
class UWidgetComponent;

/** What a place label shows: a name, and under it a line saying what the place is. Laid out in code; restyle by subclassing. */
UCLASS()
class VAESENGAME_API UVaesenPlaceLabelWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/** bNear: close enough for the second line too. */
	void SetLabel(const FText& Title, const FText& Subtitle, bool bNear);

protected:
	virtual TSharedRef<SWidget> RebuildWidget() override;

private:
	UPROPERTY(Transient)
	TObjectPtr<UTextBlock> TitleText;

	UPROPERTY(Transient)
	TObjectPtr<UTextBlock> SubtitleText;
};

/**
 * A name floating over a place that is something: "Uppsala domkyrka / Cathedral", "Apoteket Kronan / Apothecary".
 * For grey-box maps, where a block does not say what it is.
 *
 * It shows to a player within Range of it, the name alone from afar and the second line too from within half of
 * that. It is only something players see: nothing of it runs on a server.
 */
UCLASS()
class VAESENGAME_API AVaesenPlaceLabel : public AActor
{
	GENERATED_BODY()

public:
	AVaesenPlaceLabel();

	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Label")
	FText Title;

	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Label")
	FText Subtitle;

	/** From how far it shows. */
	UPROPERTY(EditAnywhere, BlueprintReadWrite, Category = "Label", meta = (ClampMin = "0", Units = "cm"))
	float Range = 10000.0f;

protected:
	virtual void BeginPlay() override;
	virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;

	/** Shows or hides it by how far the local player's view is from it. */
	void Refresh();

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Label")
	TObjectPtr<UWidgetComponent> Widget;

private:
	FTimerHandle RefreshTimer;
	int32 Shown = -1;
};
