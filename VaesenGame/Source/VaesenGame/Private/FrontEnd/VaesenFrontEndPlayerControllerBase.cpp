#include "FrontEnd/VaesenFrontEndPlayerControllerBase.h"

#include "Blueprint/UserWidget.h"
#include "Engine/GameInstance.h"
#include "VaesenVoiceSubsystem.h"

void AVaesenFrontEndPlayerControllerBase::BeginPlay()
{
	Super::BeginPlay();

	if (!IsLocalController())
	{
		return;
	}

	SetShowMouseCursor(true);

	// Back at the front end, the player isn't in a world, so not in its voice room either.
	if (UVaesenVoiceSubsystem* Voice = GetGameInstance()->GetSubsystem<UVaesenVoiceSubsystem>())
	{
		Voice->Leave();
	}

	const TSubclassOf<UUserWidget> WidgetClass = ScreenWidgetClass ? ScreenWidgetClass : GetDefaultScreenWidgetClass();
	if (WidgetClass)
	{
		ScreenWidget = CreateWidget<UUserWidget>(this, WidgetClass);
		ScreenWidget->AddToViewport();

		FInputModeUIOnly InputMode;
		InputMode.SetWidgetToFocus(ScreenWidget->TakeWidget());
		SetInputMode(InputMode);
	}
	else
	{
		SetInputMode(FInputModeUIOnly());
	}
}
