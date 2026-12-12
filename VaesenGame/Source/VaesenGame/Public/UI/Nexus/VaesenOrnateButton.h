#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "Containers/Ticker.h"
#include "VaesenOrnateButton.generated.h"

class UButton;
class UImage;
class USizeBox;
class USoundBase;
class UTextBlock;

DECLARE_DYNAMIC_MULTICAST_DELEGATE(FVaesenOrnateButtonClicked);

/**
 * The ornate gilt button: one widget for Log in, Continue, Play, Accept... on every screen. A dark bronze plate in
 * an antique gold frame with a point at each end, light on its top and bottom edges, and a label in capitals.
 * The pictures, the font and the colours come from the Nexus theme (UNexusUITheme); this class only lays the
 * layers over each other and moves between the states:
 *
 *   normal             the plate dimmed a little, a faint light on the edges
 *   hovered / focused  the plate at its brightest, the light full (the same for the mouse, the keyboard and a gamepad)
 *   pressed            the plate dark, the light low, the whole button a touch smaller
 *   disabled           plate and frame without their colour, the label dim, no light
 *
 * Widget Blueprint (WBP_VaesenButton, parent class VaesenOrnateButton) controls by these exact names:
 *   Size            (Size Box)   - the button's size on screen: ButtonWidth x ButtonHeight
 *     Btn_Action    (Button)     - what is pressed; it draws nothing itself
 *       (Scale Box, scale to fit)
 *         NativeSize (Size Box)  - the layers at the size the pictures are drawn at, scaled to the button by the box above
 *           (Overlay)
 *             Img_Plate, Img_Frame, Img_GlowTop, Img_GlowBottom (Image), Txt_Label (Text)   - none takes the mouse
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built; make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenOrnateButton : public UUserWidget
{
	GENERATED_BODY()

public:
	/** What the button says. Shown in capitals by the font; write it as a word ("Log in" is "LOGIN" when one word is wanted). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button", meta = (ExposeOnSpawn = "true"))
	FText ButtonText;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button", meta = (ExposeOnSpawn = "true", ClampMin = "120"))
	float ButtonWidth = 360.0f;

	/** The pictures are drawn for 72 (at 1920x1080); another height scales the whole button, label and all. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button", meta = (ExposeOnSpawn = "true", ClampMin = "24"))
	float ButtonHeight = 72.0f;

	/** How strong the light on the edges is: 0 = none, 1 = as drawn. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button", meta = (ExposeOnSpawn = "true", ClampMin = "0", ClampMax = "2"))
	float GlowIntensity = 1.0f;

	/** Moves between the states over 150 milliseconds. Off: at once. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button", meta = (ExposeOnSpawn = "true"))
	bool bEnableHoverAnimation = true;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button|Sound", meta = (ExposeOnSpawn = "true"))
	bool bEnableHoverSound = true;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button|Sound", meta = (ExposeOnSpawn = "true"))
	bool bEnableClickSound = true;

	/** Played when the mouse comes over it or it takes the focus. None = silent. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button|Sound")
	TObjectPtr<USoundBase> HoverSound;

	/** Played when it is pressed. None = silent. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Category = "Button|Sound")
	TObjectPtr<USoundBase> ClickSound;

	UPROPERTY(BlueprintAssignable, Category = "Button")
	FVaesenOrnateButtonClicked OnClicked;

	UFUNCTION(BlueprintCallable, Category = "Button")
	void SetButtonText(const FText& InText);

	UFUNCTION(BlueprintCallable, Category = "Button")
	void SetButtonSize(float InWidth, float InHeight);

	/** The button inside, for code that wants a UButton (its OnClicked, its focus). */
	UFUNCTION(BlueprintPure, Category = "Button")
	UButton* GetButton() const { return Btn_Action; }

	virtual void SetIsEnabled(bool bInIsEnabled) override;

protected:
	virtual void NativePreConstruct() override;
	virtual void NativeOnInitialized() override;
	virtual void NativeDestruct() override;
	virtual void NativeOnAddedToFocusPath(const FFocusEvent& InFocusEvent) override;
	virtual void NativeOnRemovedFromFocusPath(const FFocusEvent& InFocusEvent) override;
	virtual FReply NativeOnFocusReceived(const FGeometry& InGeometry, const FFocusEvent& InFocusEvent) override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<USizeBox> Size;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> Btn_Action;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<USizeBox> NativeSize;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UImage> Img_Plate;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UImage> Img_Frame;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UImage> Img_GlowTop;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UImage> Img_GlowBottom;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> Txt_Label;

private:
	/** How the button looks at one moment: what the states differ in. */
	struct FLook
	{
		float Plate = 1.0f;
		float Glow = 0.0f;
		float Scale = 1.0f;
	};

	UFUNCTION()
	void HandleClicked();

	UFUNCTION()
	void HandleHovered();

	UFUNCTION()
	void HandleUnhovered();

	UFUNCTION()
	void HandlePressed();

	UFUNCTION()
	void HandleReleased();

	/** Pictures, font, colours and sizes: everything that doesn't change with the state. */
	void ApplyTheme();
	FLook GetTargetLook() const;
	/** Towards the look of the state it is in now: over 150 ms, or at once. */
	void GoToState(bool bAtOnce = false);
	void ApplyLook(const FLook& Look);
	bool Animate(float DeltaTime);
	void PlaySound(USoundBase* Sound) const;

	FLook Current;
	FLook From;
	float Progress = 1.0f;
	FTSTicker::FDelegateHandle AnimationHandle;
	bool bHovered = false;
	bool bFocused = false;
	bool bPressed = false;
};
