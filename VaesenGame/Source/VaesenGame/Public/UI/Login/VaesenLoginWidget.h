#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "Types/SlateEnums.h"
#include "VaesenLoginWidget.generated.h"

class UButton;
class UVaesenOrnateButton;
class UEditableTextBox;
class UTextBlock;
class UVaesenLoginProgressWidget;
class UVaesenTermsWidget;

/**
 * Login screen: username/email and password. Pressing Login shows the progress box with the login steps;
 * on success the Character Select map opens, Cancel returns to the form.
 * When there are terms for playing the account hasn't accepted, they come first (UVaesenSettings::TermsWidget).
 *
 * Widget Blueprint (e.g. WBP_Login, parent class VaesenLoginWidget) controls by these exact names:
 *   UsernameTextBox  (Text Box)
 *   PasswordTextBox  (Text Box, "Is Password" ticked)
 *   LoginButton      (Button), or LoginOrnateButton (WBP_VaesenButton)
 *   LoginProgress    (WBP_LoginProgress, a VaesenLoginProgressWidget) - hidden until Login is pressed
 *   StatusText       (Text) - optional
 * Pressing Enter in the password box logs in. The last username is remembered on this machine.
 *
 * TEMPORARY: all bindings are BindWidgetOptional while the UI is being built; make them BindWidget when it's done.
 */
UCLASS(Abstract)
class VAESENGAME_API UVaesenLoginWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/**
	 * The session has an account: shows the terms it has to accept, if any, and then opens the Character Select map.
	 * Called by the form, and after a login without it (-DevPlayer).
	 */
	void ContinueAfterLogin();

protected:
	virtual void NativeOnInitialized() override;
	virtual void NativeConstruct() override;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UEditableTextBox> UsernameTextBox;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UEditableTextBox> PasswordTextBox;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UButton> LoginButton;

	/** The ornate button, in place of LoginButton: a screen has one or the other. */
	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UVaesenOrnateButton> LoginOrnateButton;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UVaesenLoginProgressWidget> LoginProgress;

	UPROPERTY(meta = (BindWidgetOptional))
	TObjectPtr<UTextBlock> StatusText;

private:
	UFUNCTION()
	void HandleLoginClicked();

	UFUNCTION()
	void HandlePasswordCommitted(const FText& Text, ETextCommit::Type CommitMethod);

	void HandleLoginCancelled();
	void ShowTerms(const TArray<struct FVaesenPlayTerms>& Terms);
	void HandleTermsAccepted();
	void HandleTermsDeclined();
	void CloseTerms();
	void OpenCharacterSelect();
	void ShowLoginError(const FString& Error);
	bool HasRequiredWidgets() const;
	void SetFormEnabled(bool bEnabled);
	void SetStatus(const FText& Message);

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTermsWidget> TermsWidget;

	bool bLoggingIn = false;
};
