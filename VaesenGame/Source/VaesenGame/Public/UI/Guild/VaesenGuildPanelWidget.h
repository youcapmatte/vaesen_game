#pragma once

#include "CoreMinimal.h"
#include "Blueprint/UserWidget.h"
#include "Online/VaesenApiTypes.h"
#include "Styling/SlateBrush.h"
#include "Types/SlateEnums.h"
#include "UI/Style/VaesenUIStyle.h"
#include "VaesenGuildPanelWidget.generated.h"

class IMenu;
class UBorder;
class UButton;
class UEditableTextBox;
class UTextBlock;
class UVaesenTextBlock;
class UVerticalBox;
class UWidget;
class UWidgetSwitcher;

/** Calls a function when a button is clicked; one per button the guild panel makes. */
UCLASS()
class UVaesenGuildClickHandler : public UObject
{
	GENERATED_BODY()

public:
	TFunction<void()> OnClicked;

	UFUNCTION()
	void Clicked();
};

/** One line of the guild panel's members list: a name and what they are. Tells the panel when it is right-clicked. */
UCLASS()
class VAESENGAME_API UVaesenGuildMemberRow : public UUserWidget
{
	GENERATED_BODY()

public:
	void Setup(const FString& Name, const FText& Tag, bool bMuted);

	/** Called with the cursor's screen position on a right-click. Not set for rows with nothing to offer. */
	TFunction<void(const FVector2D& ScreenPosition)> OnContextMenu;

protected:
	virtual void NativeOnInitialized() override;
	virtual FReply NativeOnMouseButtonDown(const FGeometry& InGeometry, const FPointerEvent& InMouseEvent) override;
	virtual void NativeOnMouseEnter(const FGeometry& InGeometry, const FPointerEvent& InMouseEvent) override;
	virtual void NativeOnMouseLeave(const FPointerEvent& InMouseEvent) override;

private:
	UPROPERTY(Transient)
	TObjectPtr<UBorder> Back;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> NameText;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> TagText;
};

/** A guild to select after the account's guilds changed (empty: whichever comes first), and what to tell the player. */
DECLARE_MULTICAST_DELEGATE_TwoParams(FVaesenGuildsChangedSignature, const FString& /*GuildIdToSelect*/, const FText& /*Message*/);

/**
 * The guild panel of the character select screen: who is in the selected guild, and what the signed-in account may do
 * about it.
 *   Everyone:      answers the invitations they have received (Join / Decline); these show with no guild selected too.
 *   A member:      leaves the guild.
 *   Guild master:  invites a player by username, takes an invitation back (right-click the invited), makes another
 *                  member guild master (right-click the member) and deletes the guild. The guild master can't leave:
 *                  they hand the guild over first, or delete it.
 * Leaving, deleting and handing over ask first.
 *
 * Builds its own controls, so it needs no Widget Blueprint. UVaesenCharacterSelectWidget makes one at the top right
 * of its canvas unless its Blueprint holds one named "GuildMembersPanel" (place it there to lay it out yourself).
 */
UCLASS()
class VAESENGAME_API UVaesenGuildPanelWidget : public UUserWidget
{
	GENERATED_BODY()

public:
	/** Shows this guild's people (empty id: no guild, only the account's invitations) and loads them. */
	void SetGuild(const FString& InGuildId, const FString& InGuildName);

	/** Loads the people and invitations again. Quiet: only when nothing is going on, and without touching the status line. */
	void Refresh(bool bQuiet);

	/** True while a request is under way or a question is open; the screen shouldn't change guild under it. */
	bool IsBusy() const { return PendingRequests > 0 || bConfirming; }

	/** The account joined, left or deleted a guild, or its guild master changed: the screen loads its guilds again. */
	FVaesenGuildsChangedSignature OnGuildsChanged;

protected:
	virtual void NativeOnInitialized() override;
	virtual void NativeDestruct() override;

private:
	void Build();
	UVaesenTextBlock* MakeText(const FText& Text, EVaesenTextRole Role);
	UButton* MakeButton(const FText& Label, TFunction<void()> OnClicked, bool bForRow = false, UVaesenTextBlock** OutLabel = nullptr);

	void ShowInvitations();
	void ShowPeople();
	void UpdateControls();
	void SetStatus(const FText& Message);

	FString GetMyAccountId() const;
	bool AmIGuildMaster() const;
	bool AmIMember() const;

	UFUNCTION()
	void HandleInviteCommitted(const FText& Text, ETextCommit::Type CommitMethod);

	void HandleInviteClicked();
	void HandleLeaveClicked();
	void HandleDeleteClicked();
	void AnswerInvitation(const FVaesenGuildInvitation& Invitation, bool bAccept);
	void Promote(const FVaesenGuildPerson& Person);
	void WithdrawInvitation(const FVaesenGuildPerson& Person);

	void OpenMenu(const FVaesenGuildPerson& Person, bool bInvited, const FVector2D& ScreenPosition);
	void CloseMenu();

	/** Asks before doing something that can't be taken back. */
	void Confirm(const FText& Question, const FText& ConfirmLabel, TFunction<void()> OnConfirmed);
	void EndConfirm(bool bConfirmed);

	/** Runs a request that changes something: counts it, shows Doing, and on failure shows the API's message. */
	using FSend = TFunction<void(class UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> OnComplete)>;
	void Run(const FText& Doing, FSend Send, TFunction<void()> OnSuccess);

	UPROPERTY(Transient)
	TObjectPtr<UWidgetSwitcher> Pages;

	UPROPERTY(Transient)
	TObjectPtr<UVerticalBox> InvitationsSection;

	UPROPERTY(Transient)
	TObjectPtr<UVerticalBox> InvitationsBox;

	UPROPERTY(Transient)
	TObjectPtr<UVerticalBox> GuildSection;

	UPROPERTY(Transient)
	TObjectPtr<UVerticalBox> MembersBox;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> HintText;

	UPROPERTY(Transient)
	TObjectPtr<UWidget> InviteRow;

	UPROPERTY(Transient)
	TObjectPtr<UEditableTextBox> InviteTextBox;

	UPROPERTY(Transient)
	TObjectPtr<UButton> InviteButton;

	UPROPERTY(Transient)
	TObjectPtr<UButton> LeaveButton;

	UPROPERTY(Transient)
	TObjectPtr<UButton> DeleteButton;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> StatusText;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> ConfirmText;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenTextBlock> ConfirmLabel;

	/** The right-click menu's entries; shown in a Slate menu, so kept here rather than in the widget tree. */
	UPROPERTY(Transient)
	TObjectPtr<UButton> MenuPromoteButton;

	UPROPERTY(Transient)
	TObjectPtr<UButton> MenuWithdrawButton;

	/** Handlers of the fixed buttons, and of the buttons in the lists (replaced with the lists). */
	UPROPERTY(Transient)
	TArray<TObjectPtr<UVaesenGuildClickHandler>> Handlers;

	UPROPERTY(Transient)
	TArray<TObjectPtr<UVaesenGuildClickHandler>> RowHandlers;

	FSlateBrush MenuBrush;
	TSharedPtr<IMenu> Menu;
	FVaesenGuildPerson MenuPerson;

	FString GuildId;
	FString GuildName;
	FVaesenGuildPeople People;
	TArray<FVaesenGuildInvitation> Invitations;
	bool bPeopleLoaded = false;

	TFunction<void()> PendingConfirm;
	bool bConfirming = false;
	int32 PendingRequests = 0;
	/** Incremented with every guild shown, so a slow answer about the previous guild is ignored. */
	int32 Shown = 0;
};
