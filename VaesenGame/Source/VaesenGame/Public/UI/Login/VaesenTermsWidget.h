#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "Online/VaesenApiTypes.h"
#include "VaesenTermsWidget.generated.h"

class UButton;
class UPanelWidget;
class UScrollBox;
class UTextBlock;

/**
 * The terms for playing, shown over the login screen after a sign-in when the player has not accepted the newest ones
 * (GET /api/play-terms/pending). All of them in one scroll, one section each: the game's, the mysteries' and so on.
 * Accept can be pressed once the player has scrolled to the end, and accepts them all; the API stores which and when.
 * The API lets nobody into the game without, so this dialog is the only way past.
 *
 * Widget Blueprint (WBP_Terms, parent class VaesenTermsWidget) controls by these exact names:
 *   TermsScrollBox  (Scroll Box)  - the sections are added to it
 *   AcceptButton    (Button)      - disabled until the end is reached
 *   DeclineButton   (Button)      - back to the login form, logged out
 *   HintText        (Text)        - optional; "Scroll to the end to accept." until the end is reached
 *   StatusText      (Text)        - optional; what went wrong
 * Set it in Project Settings > Game > Vaesen > Terms Widget.
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built; make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenTermsWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/** Shows these terms from the top; they have to be read to the end (again). */
	void SetTerms(const TArray<FVaesenPlayTerms>& InTerms);

	/** The API has stored that the player accepts everything. */
	FSimpleMulticastDelegate OnAccepted;

	/** The player doesn't accept: they go back to the login form. */
	FSimpleMulticastDelegate OnDeclined;

	/** Whether the player has scrolled to the end, or everything fits without scrolling. */
	UFUNCTION(BlueprintPure, Category = "Vaesen|Terms")
	bool HasReachedEnd() const { return bReachedEnd; }

protected:
	virtual void NativeOnInitialized() override;
	virtual void NativeTick(const FGeometry& MyGeometry, float InDeltaTime) override;
	virtual FReply NativeOnKeyDown(const FGeometry& InGeometry, const FKeyEvent& InKeyEvent) override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UScrollBox> TermsScrollBox;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> AcceptButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> DeclineButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> HintText;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> StatusText;

private:
	UFUNCTION()
	void HandleAcceptClicked();

	UFUNCTION()
	void HandleDeclineClicked();

	void UpdateControls();
	void WrapText(float Width);
	void SetStatus(const FText& Message);

	TArray<FVaesenPlayTerms> Terms;

	/** How long the terms have been laid out at this width: the text's height means nothing before it has wrapped. */
	float TimeShown = 0.0f;
	float WrapWidth = 0.0f;
	bool bReachedEnd = false;
	bool bSending = false;
};
