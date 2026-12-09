#include "UI/Guild/VaesenGuildPanelWidget.h"

#include "Blueprint/WidgetTree.h"
#include "Brushes/SlateRoundedBoxBrush.h"
#include "Components/Border.h"
#include "Components/ButtonSlot.h"
#include "Components/HorizontalBox.h"
#include "Components/HorizontalBoxSlot.h"
#include "Components/ScrollBox.h"
#include "Components/SizeBox.h"
#include "Components/VerticalBox.h"
#include "Components/VerticalBoxSlot.h"
#include "Components/WidgetSwitcher.h"
#include "Core/VaesenSessionSubsystem.h"
#include "Framework/Application/IMenu.h"
#include "Framework/Application/SlateApplication.h"
#include "Online/VaesenApiSubsystem.h"
#include "UI/Widgets/VaesenButton.h"
#include "UI/Widgets/VaesenEditableTextBox.h"
#include "UI/Widgets/VaesenTextBlock.h"
#include "Widgets/Layout/SBorder.h"

#define LOCTEXT_NAMESPACE "VaesenGuildPanel"

namespace VaesenGuildPanel
{
	const FLinearColor Brass(0.62f, 0.50f, 0.32f);
	const FLinearColor PanelColor(0.06f, 0.05f, 0.04f, 0.92f);
	const FLinearColor HoverColor(1.0f, 1.0f, 1.0f, 0.07f);

	void Show(UWidget* Widget, bool bShow)
	{
		if (Widget)
		{
			Widget->SetVisibility(bShow ? ESlateVisibility::SelfHitTestInvisible : ESlateVisibility::Collapsed);
		}
	}

	UVerticalBoxSlot* AddRow(UVerticalBox* Box, UWidget* Child, float Bottom)
	{
		UVerticalBoxSlot* const Slot = Box->AddChildToVerticalBox(Child);
		Slot->SetPadding(FMargin(0.0f, 0.0f, 0.0f, Bottom));
		Slot->SetHorizontalAlignment(HAlign_Fill);
		return Slot;
	}

	bool Same(const TArray<FVaesenGuildPerson>& A, const TArray<FVaesenGuildPerson>& B)
	{
		if (A.Num() != B.Num())
		{
			return false;
		}
		for (int32 Index = 0; Index < A.Num(); ++Index)
		{
			if (A[Index].AccountId != B[Index].AccountId || A[Index].Username != B[Index].Username || A[Index].IsGuildMaster != B[Index].IsGuildMaster)
			{
				return false;
			}
		}
		return true;
	}

	bool Same(const TArray<FVaesenGuildInvitation>& A, const TArray<FVaesenGuildInvitation>& B)
	{
		if (A.Num() != B.Num())
		{
			return false;
		}
		for (int32 Index = 0; Index < A.Num(); ++Index)
		{
			if (A[Index].GuildId != B[Index].GuildId || A[Index].GuildName != B[Index].GuildName)
			{
				return false;
			}
		}
		return true;
	}
}

void UVaesenGuildClickHandler::Clicked()
{
	if (OnClicked)
	{
		OnClicked();
	}
}

// The row.

void UVaesenGuildMemberRow::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	if (WidgetTree->RootWidget)
	{
		return;
	}

	Back = WidgetTree->ConstructWidget<UBorder>(UBorder::StaticClass(), TEXT("Back"));
	Back->SetBrushColor(FLinearColor::Transparent);
	Back->SetPadding(FMargin(8.0f, 4.0f));
	WidgetTree->RootWidget = Back;

	UHorizontalBox* const Line = WidgetTree->ConstructWidget<UHorizontalBox>();
	Back->SetContent(Line);

	NameText = WidgetTree->ConstructWidget<UVaesenTextBlock>();
	NameText->Role = EVaesenTextRole::Body;
	UHorizontalBoxSlot* const NameSlot = Line->AddChildToHorizontalBox(NameText);
	NameSlot->SetSize(FSlateChildSize(ESlateSizeRule::Fill));
	NameSlot->SetVerticalAlignment(VAlign_Center);

	TagText = WidgetTree->ConstructWidget<UVaesenTextBlock>();
	TagText->Role = EVaesenTextRole::Label;
	UHorizontalBoxSlot* const TagSlot = Line->AddChildToHorizontalBox(TagText);
	TagSlot->SetVerticalAlignment(VAlign_Center);
	TagSlot->SetPadding(FMargin(8.0f, 0.0f, 0.0f, 0.0f));
}

void UVaesenGuildMemberRow::Setup(const FString& Name, const FText& Tag, bool bMuted)
{
	if (NameText)
	{
		NameText->SetText(FText::FromString(Name));
		NameText->SetRenderOpacity(bMuted ? 0.6f : 1.0f);
	}
	if (TagText)
	{
		TagText->SetText(Tag);
	}
}

FReply UVaesenGuildMemberRow::NativeOnMouseButtonDown(const FGeometry& InGeometry, const FPointerEvent& InMouseEvent)
{
	if (InMouseEvent.GetEffectingButton() == EKeys::RightMouseButton && OnContextMenu)
	{
		OnContextMenu(InMouseEvent.GetScreenSpacePosition());
		return FReply::Handled();
	}
	return Super::NativeOnMouseButtonDown(InGeometry, InMouseEvent);
}

void UVaesenGuildMemberRow::NativeOnMouseEnter(const FGeometry& InGeometry, const FPointerEvent& InMouseEvent)
{
	Super::NativeOnMouseEnter(InGeometry, InMouseEvent);
	// Only rows that answer a right-click light up.
	if (Back && OnContextMenu)
	{
		Back->SetBrushColor(VaesenGuildPanel::HoverColor);
	}
}

void UVaesenGuildMemberRow::NativeOnMouseLeave(const FPointerEvent& InMouseEvent)
{
	Super::NativeOnMouseLeave(InMouseEvent);
	if (Back)
	{
		Back->SetBrushColor(FLinearColor::Transparent);
	}
}

// The panel.

void UVaesenGuildPanelWidget::NativeOnInitialized()
{
	Super::NativeOnInitialized();
	if (!WidgetTree->RootWidget)
	{
		Build();
	}
	UpdateControls();
}

void UVaesenGuildPanelWidget::NativeDestruct()
{
	CloseMenu();
	Super::NativeDestruct();
}

UVaesenTextBlock* UVaesenGuildPanelWidget::MakeText(const FText& Text, EVaesenTextRole Role)
{
	UVaesenTextBlock* const Block = WidgetTree->ConstructWidget<UVaesenTextBlock>();
	Block->Role = Role;
	Block->SetText(Text);
	Block->SetAutoWrapText(true);
	return Block;
}

UButton* UVaesenGuildPanelWidget::MakeButton(const FText& Label, TFunction<void()> OnClicked, bool bForRow, UVaesenTextBlock** OutLabel)
{
	UVaesenGuildClickHandler* const Handler = NewObject<UVaesenGuildClickHandler>(this);
	Handler->OnClicked = MoveTemp(OnClicked);
	(bForRow ? RowHandlers : Handlers).Add(Handler);

	UVaesenButton* const Button = WidgetTree->ConstructWidget<UVaesenButton>();
	UVaesenTextBlock* const Text = MakeText(Label, EVaesenTextRole::Button);
	Text->SetAutoWrapText(false);
	if (UButtonSlot* const LabelSlot = Cast<UButtonSlot>(Button->AddChild(Text)))
	{
		LabelSlot->SetHorizontalAlignment(HAlign_Center);
		LabelSlot->SetVerticalAlignment(VAlign_Center);
	}
	Button->OnClicked.AddDynamic(Handler, &UVaesenGuildClickHandler::Clicked);
	if (OutLabel)
	{
		*OutLabel = Text;
	}
	return Button;
}

void UVaesenGuildPanelWidget::Build()
{
	using namespace VaesenGuildPanel;

	USizeBox* const Size = WidgetTree->ConstructWidget<USizeBox>(USizeBox::StaticClass(), TEXT("Root"));
	Size->SetWidthOverride(380.0f);
	WidgetTree->RootWidget = Size;

	UBorder* const Panel = WidgetTree->ConstructWidget<UBorder>();
	Panel->SetBrush(FSlateRoundedBoxBrush(PanelColor, 8.0f, Brass, 1.0f));
	Panel->SetPadding(FMargin(20.0f, 16.0f));
	Size->SetContent(Panel);

	Pages = WidgetTree->ConstructWidget<UWidgetSwitcher>();
	Panel->SetContent(Pages);

	// Page 0: the lists.
	UVerticalBox* const Main = WidgetTree->ConstructWidget<UVerticalBox>();
	Pages->AddChild(Main);

	InvitationsSection = WidgetTree->ConstructWidget<UVerticalBox>();
	AddRow(InvitationsSection, MakeText(LOCTEXT("Invitations", "Invitations"), EVaesenTextRole::Heading), 8.0f);
	InvitationsBox = WidgetTree->ConstructWidget<UVerticalBox>();
	AddRow(InvitationsSection, InvitationsBox, 8.0f);
	AddRow(Main, InvitationsSection, 0.0f);

	GuildSection = WidgetTree->ConstructWidget<UVerticalBox>();
	AddRow(Main, GuildSection, 0.0f);
	AddRow(GuildSection, MakeText(LOCTEXT("Members", "Members"), EVaesenTextRole::Heading), 8.0f);

	USizeBox* const ListSize = WidgetTree->ConstructWidget<USizeBox>();
	ListSize->SetMaxDesiredHeight(280.0f);
	UScrollBox* const Scroll = WidgetTree->ConstructWidget<UScrollBox>();
	ListSize->SetContent(Scroll);
	MembersBox = WidgetTree->ConstructWidget<UVerticalBox>();
	Scroll->AddChild(MembersBox);
	AddRow(GuildSection, ListSize, 8.0f);

	HintText = MakeText(LOCTEXT("MasterHint", "Right-click a member to make them guild master."), EVaesenTextRole::Label);
	AddRow(GuildSection, HintText, 12.0f);

	UHorizontalBox* const Invite = WidgetTree->ConstructWidget<UHorizontalBox>();
	InviteTextBox = WidgetTree->ConstructWidget<UVaesenEditableTextBox>();
	InviteTextBox->SetHintText(LOCTEXT("InviteHint", "Player's username"));
	InviteTextBox->OnTextCommitted.AddDynamic(this, &UVaesenGuildPanelWidget::HandleInviteCommitted);
	UHorizontalBoxSlot* const BoxSlot = Invite->AddChildToHorizontalBox(InviteTextBox);
	BoxSlot->SetSize(FSlateChildSize(ESlateSizeRule::Fill));
	BoxSlot->SetVerticalAlignment(VAlign_Center);
	InviteButton = MakeButton(LOCTEXT("Invite", "Invite"), [this]() { HandleInviteClicked(); });
	Invite->AddChildToHorizontalBox(InviteButton)->SetPadding(FMargin(8.0f, 0.0f, 0.0f, 0.0f));
	InviteRow = Invite;
	AddRow(GuildSection, Invite, 12.0f);

	LeaveButton = MakeButton(LOCTEXT("Leave", "Leave guild"), [this]() { HandleLeaveClicked(); });
	AddRow(GuildSection, LeaveButton, 8.0f)->SetHorizontalAlignment(HAlign_Left);
	DeleteButton = MakeButton(LOCTEXT("Delete", "Delete guild"), [this]() { HandleDeleteClicked(); });
	AddRow(GuildSection, DeleteButton, 8.0f)->SetHorizontalAlignment(HAlign_Left);

	StatusText = MakeText(FText::GetEmpty(), EVaesenTextRole::Status);
	AddRow(Main, StatusText, 0.0f);

	// Page 1: a question before something that can't be taken back.
	UVerticalBox* const Question = WidgetTree->ConstructWidget<UVerticalBox>();
	Pages->AddChild(Question);
	ConfirmText = MakeText(FText::GetEmpty(), EVaesenTextRole::Body);
	AddRow(Question, ConfirmText, 16.0f);
	UHorizontalBox* const Answers = WidgetTree->ConstructWidget<UHorizontalBox>();
	Answers->AddChildToHorizontalBox(MakeButton(LOCTEXT("Cancel", "Cancel"), [this]() { EndConfirm(false); }));
	UVaesenTextBlock* Label = nullptr;
	Answers->AddChildToHorizontalBox(MakeButton(FText::GetEmpty(), [this]() { EndConfirm(true); }, false, &Label))
		->SetPadding(FMargin(8.0f, 0.0f, 0.0f, 0.0f));
	ConfirmLabel = Label;
	AddRow(Question, Answers, 0.0f)->SetHorizontalAlignment(HAlign_Right);

	// The right-click menu's entries.
	MenuBrush = FSlateRoundedBoxBrush(FLinearColor(0.05f, 0.04f, 0.03f, 0.98f), 4.0f, Brass, 1.0f);
	MenuPromoteButton = MakeButton(LOCTEXT("MakeGuildMaster", "Make guild master"), [this]()
	{
		CloseMenu();
		Promote(MenuPerson);
	});
	MenuWithdrawButton = MakeButton(LOCTEXT("Withdraw", "Withdraw invitation"), [this]()
	{
		CloseMenu();
		WithdrawInvitation(MenuPerson);
	});
}

FString UVaesenGuildPanelWidget::GetMyAccountId() const
{
	const UGameInstance* const Game = GetGameInstance();
	const UVaesenSessionSubsystem* const Session = Game ? Game->GetSubsystem<UVaesenSessionSubsystem>() : nullptr;
	return Session ? Session->GetAccount().Id : FString();
}

bool UVaesenGuildPanelWidget::AmIGuildMaster() const
{
	const FString Me = GetMyAccountId();
	return People.Members.ContainsByPredicate([&Me](const FVaesenGuildPerson& Person) { return Person.IsGuildMaster && Person.AccountId == Me; });
}

bool UVaesenGuildPanelWidget::AmIMember() const
{
	const FString Me = GetMyAccountId();
	return People.Members.ContainsByPredicate([&Me](const FVaesenGuildPerson& Person) { return Person.AccountId == Me; });
}

void UVaesenGuildPanelWidget::SetGuild(const FString& InGuildId, const FString& InGuildName)
{
	CloseMenu();
	EndConfirm(false);

	if (GuildId != InGuildId)
	{
		++Shown;
		People = FVaesenGuildPeople();
		bPeopleLoaded = false;
		if (InviteTextBox)
		{
			InviteTextBox->SetText(FText::GetEmpty());
		}
		SetStatus(FText::GetEmpty());
	}
	GuildId = InGuildId;
	GuildName = InGuildName;

	ShowPeople();
	Refresh(false);
}

void UVaesenGuildPanelWidget::Refresh(bool bQuiet)
{
	UGameInstance* const Game = GetGameInstance();
	UVaesenApiSubsystem* const Api = Game ? Game->GetSubsystem<UVaesenApiSubsystem>() : nullptr;
	if (!Api || GetMyAccountId().IsEmpty() || (bQuiet && (IsBusy() || Menu.IsValid())))
	{
		return;
	}

	const TWeakObjectPtr<UVaesenGuildPanelWidget> WeakThis(this);
	Api->GetMyInvitations([WeakThis, bQuiet](bool bSuccess, const TArray<FVaesenGuildInvitation>& Loaded, const FString& Error)
	{
		UVaesenGuildPanelWidget* const This = WeakThis.Get();
		if (!This || (bQuiet && This->IsBusy()))
		{
			return;
		}
		if (!bSuccess)
		{
			if (!bQuiet)
			{
				This->SetStatus(FText::FromString(Error));
			}
			return;
		}
		if (!VaesenGuildPanel::Same(This->Invitations, Loaded))
		{
			This->Invitations = Loaded;
			This->ShowInvitations();
		}
	});

	if (GuildId.IsEmpty())
	{
		return;
	}

	const int32 ThisShown = Shown;
	Api->GetGuildPeople(GuildId, [WeakThis, bQuiet, ThisShown](bool bSuccess, const FVaesenGuildPeople& Loaded, const FString& Error)
	{
		UVaesenGuildPanelWidget* const This = WeakThis.Get();
		if (!This || This->Shown != ThisShown || (bQuiet && (This->IsBusy() || This->Menu.IsValid())))
		{
			return;
		}
		if (!bSuccess)
		{
			if (!bQuiet)
			{
				This->SetStatus(FText::FromString(Error));
			}
			return;
		}
		if (!This->bPeopleLoaded || !VaesenGuildPanel::Same(This->People.Members, Loaded.Members) || !VaesenGuildPanel::Same(This->People.Invited, Loaded.Invited))
		{
			This->People = Loaded;
			This->bPeopleLoaded = true;
			This->ShowPeople();
		}
	});
}

void UVaesenGuildPanelWidget::ShowInvitations()
{
	if (!InvitationsBox)
	{
		return;
	}

	InvitationsBox->ClearChildren();
	RowHandlers.Reset();
	for (const FVaesenGuildInvitation& Invitation : Invitations)
	{
		const FText Line = Invitation.InvitedByUsername.IsEmpty()
			? FText::FromString(Invitation.GuildName)
			: FText::Format(LOCTEXT("InvitedBy", "{0}, from {1}"), FText::FromString(Invitation.GuildName), FText::FromString(Invitation.InvitedByUsername));
		VaesenGuildPanel::AddRow(InvitationsBox, MakeText(Line, EVaesenTextRole::Body), 4.0f);

		UHorizontalBox* const Answers = WidgetTree->ConstructWidget<UHorizontalBox>();
		Answers->AddChildToHorizontalBox(MakeButton(LOCTEXT("Join", "Join"), [this, Invitation]() { AnswerInvitation(Invitation, true); }, true));
		Answers->AddChildToHorizontalBox(MakeButton(LOCTEXT("Decline", "Decline"), [this, Invitation]() { AnswerInvitation(Invitation, false); }, true))
			->SetPadding(FMargin(8.0f, 0.0f, 0.0f, 0.0f));
		VaesenGuildPanel::AddRow(InvitationsBox, Answers, 10.0f)->SetHorizontalAlignment(HAlign_Left);
	}
	UpdateControls();
}

void UVaesenGuildPanelWidget::ShowPeople()
{
	if (!MembersBox)
	{
		return;
	}

	MembersBox->ClearChildren();
	const FString Me = GetMyAccountId();
	const bool bMaster = AmIGuildMaster();
	const auto AddPerson = [this, bMaster, &Me](const FVaesenGuildPerson& Person, bool bInvited)
	{
		UVaesenGuildMemberRow* const Row = CreateWidget<UVaesenGuildMemberRow>(this, UVaesenGuildMemberRow::StaticClass());
		if (!Row)
		{
			return;
		}

		const bool bMe = Person.AccountId == Me;
		FText Tag;
		if (bInvited)
		{
			Tag = LOCTEXT("TagInvited", "Invited");
		}
		else if (Person.IsGuildMaster)
		{
			Tag = bMe ? LOCTEXT("TagMasterYou", "Guild master (you)") : LOCTEXT("TagMaster", "Guild master");
		}
		else if (bMe)
		{
			Tag = LOCTEXT("TagYou", "You");
		}
		Row->Setup(Person.Username.IsEmpty() ? Person.AccountId : Person.Username, Tag, bInvited);

		// The guild master's to give: the guild to another member, or an invitation back.
		if (bMaster && !bMe)
		{
			Row->OnContextMenu = [this, Person, bInvited](const FVector2D& ScreenPosition) { OpenMenu(Person, bInvited, ScreenPosition); };
		}
		MembersBox->AddChildToVerticalBox(Row)->SetHorizontalAlignment(HAlign_Fill);
	};

	for (const FVaesenGuildPerson& Person : People.Members)
	{
		AddPerson(Person, false);
	}
	for (const FVaesenGuildPerson& Person : People.Invited)
	{
		AddPerson(Person, true);
	}
	UpdateControls();
}

void UVaesenGuildPanelWidget::UpdateControls()
{
	using namespace VaesenGuildPanel;

	const bool bGuild = !GuildId.IsEmpty();
	const bool bMaster = bGuild && AmIGuildMaster();
	const bool bIdle = PendingRequests == 0;

	Show(InvitationsSection, !Invitations.IsEmpty());
	Show(GuildSection, bGuild);
	Show(HintText, bMaster && People.Members.Num() > 1);
	Show(InviteRow, bMaster);
	Show(DeleteButton, bMaster);
	Show(LeaveButton, bGuild && !bMaster && AmIMember());
	if (StatusText)
	{
		Show(StatusText, !StatusText->GetText().IsEmpty());
	}

	for (UWidget* const Control : { static_cast<UWidget*>(InviteTextBox), static_cast<UWidget*>(InviteButton), static_cast<UWidget*>(LeaveButton),
		static_cast<UWidget*>(DeleteButton), static_cast<UWidget*>(InvitationsBox) })
	{
		if (Control)
		{
			Control->SetIsEnabled(bIdle);
		}
	}

	// Nothing to show: no guild and nobody has invited the account.
	SetVisibility(bGuild || !Invitations.IsEmpty() ? ESlateVisibility::SelfHitTestInvisible : ESlateVisibility::Collapsed);
}

void UVaesenGuildPanelWidget::SetStatus(const FText& Message)
{
	if (StatusText)
	{
		StatusText->SetText(Message);
		VaesenGuildPanel::Show(StatusText, !Message.IsEmpty());
	}
}

void UVaesenGuildPanelWidget::Run(const FText& Doing, FSend Send, TFunction<void()> OnSuccess)
{
	UGameInstance* const Game = GetGameInstance();
	UVaesenApiSubsystem* const Api = Game ? Game->GetSubsystem<UVaesenApiSubsystem>() : nullptr;
	if (!Api || PendingRequests > 0)
	{
		return;
	}

	++PendingRequests;
	SetStatus(Doing);
	UpdateControls();
	Send(*Api, [WeakThis = TWeakObjectPtr<UVaesenGuildPanelWidget>(this), OnSuccess = MoveTemp(OnSuccess)](bool bSuccess, const FString& Error)
	{
		UVaesenGuildPanelWidget* const This = WeakThis.Get();
		if (!This)
		{
			return;
		}

		This->PendingRequests = FMath::Max(0, This->PendingRequests - 1);
		This->SetStatus(bSuccess ? FText::GetEmpty() : FText::FromString(Error));
		This->UpdateControls();
		if (bSuccess)
		{
			OnSuccess();
		}
		else
		{
			// What was refused may no longer be as the lists show it.
			This->Refresh(true);
		}
	});
}

void UVaesenGuildPanelWidget::HandleInviteCommitted(const FText& Text, ETextCommit::Type CommitMethod)
{
	if (CommitMethod == ETextCommit::OnEnter)
	{
		HandleInviteClicked();
	}
}

void UVaesenGuildPanelWidget::HandleInviteClicked()
{
	const FString Username = InviteTextBox ? InviteTextBox->GetText().ToString().TrimStartAndEnd() : FString();
	if (Username.IsEmpty())
	{
		SetStatus(LOCTEXT("InviteWho", "Enter the username of the player to invite."));
		return;
	}

	Run(FText::Format(LOCTEXT("Inviting", "Inviting {0}..."), FText::FromString(Username)),
		[Guild = GuildId, Username](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.InviteToGuild(Guild, Username, MoveTemp(Done)); },
		[this, Username]()
		{
			if (InviteTextBox)
			{
				InviteTextBox->SetText(FText::GetEmpty());
			}
			Refresh(false);
			SetStatus(FText::Format(LOCTEXT("Invited", "{0} has been invited."), FText::FromString(Username)));
		});
}

void UVaesenGuildPanelWidget::AnswerInvitation(const FVaesenGuildInvitation& Invitation, bool bAccept)
{
	const FText Name = FText::FromString(Invitation.GuildName);
	if (bAccept)
	{
		Run(FText::Format(LOCTEXT("Joining", "Joining {0}..."), Name),
			[Guild = Invitation.GuildId](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.AcceptGuildInvitation(Guild, MoveTemp(Done)); },
			[this, Invitation, Name]() { OnGuildsChanged.Broadcast(Invitation.GuildId, FText::Format(LOCTEXT("Joined", "You have joined {0}."), Name)); });
		return;
	}

	Run(FText::Format(LOCTEXT("Declining", "Declining {0}..."), Name),
		[Guild = Invitation.GuildId, Me = GetMyAccountId()](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.RemoveGuildInvitation(Guild, Me, MoveTemp(Done)); },
		[this]() { Refresh(false); });
}

void UVaesenGuildPanelWidget::WithdrawInvitation(const FVaesenGuildPerson& Person)
{
	Run(LOCTEXT("Withdrawing", "Withdrawing the invitation..."),
		[Guild = GuildId, Account = Person.AccountId](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.RemoveGuildInvitation(Guild, Account, MoveTemp(Done)); },
		[this]() { Refresh(false); });
}

void UVaesenGuildPanelWidget::Promote(const FVaesenGuildPerson& Person)
{
	const FText Name = FText::FromString(Person.Username);
	const FText Guild = FText::FromString(GuildName);
	Confirm(FText::Format(LOCTEXT("PromoteQuestion", "Make {0} guild master of {1}? You become an ordinary member, and only {0} can give the guild back."), Name, Guild),
		LOCTEXT("MakeGuildMaster", "Make guild master"),
		[this, Person, Name, Guild]()
		{
			Run(FText::Format(LOCTEXT("Promoting", "Handing the guild to {0}..."), Name),
				[Id = GuildId, Account = Person.AccountId](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.PromoteToGuildMaster(Id, Account, MoveTemp(Done)); },
				[this, Name, Guild]() { OnGuildsChanged.Broadcast(GuildId, FText::Format(LOCTEXT("Promoted", "{0} is now guild master of {1}."), Name, Guild)); });
		});
}

void UVaesenGuildPanelWidget::HandleLeaveClicked()
{
	const FText Guild = FText::FromString(GuildName);
	Confirm(FText::Format(LOCTEXT("LeaveQuestion", "Leave {0}? Its characters stay with the guild, and you need a new invitation to come back."), Guild),
		LOCTEXT("Leave", "Leave guild"),
		[this, Guild]()
		{
			Run(FText::Format(LOCTEXT("Leaving", "Leaving {0}..."), Guild),
				[Id = GuildId](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.LeaveGuild(Id, MoveTemp(Done)); },
				[this, Guild]() { OnGuildsChanged.Broadcast(FString(), FText::Format(LOCTEXT("Left", "You have left {0}."), Guild)); });
		});
}

void UVaesenGuildPanelWidget::HandleDeleteClicked()
{
	const FText Guild = FText::FromString(GuildName);
	Confirm(FText::Format(LOCTEXT("DeleteQuestion", "Delete {0}? Its characters are deleted with it, for every member. This cannot be undone."), Guild),
		LOCTEXT("Delete", "Delete guild"),
		[this, Guild]()
		{
			Run(FText::Format(LOCTEXT("Deleting", "Deleting {0}..."), Guild),
				[Id = GuildId](UVaesenApiSubsystem& Api, TFunction<void(bool, const FString&)> Done) { Api.DeleteGuild(Id, MoveTemp(Done)); },
				[this, Guild]() { OnGuildsChanged.Broadcast(FString(), FText::Format(LOCTEXT("Deleted", "{0} has been deleted."), Guild)); });
		});
}

void UVaesenGuildPanelWidget::Confirm(const FText& Question, const FText& InConfirmLabel, TFunction<void()> OnConfirmed)
{
	if (!Pages || PendingRequests > 0)
	{
		return;
	}

	PendingConfirm = MoveTemp(OnConfirmed);
	bConfirming = true;
	ConfirmText->SetText(Question);
	ConfirmLabel->SetText(InConfirmLabel);
	Pages->SetActiveWidgetIndex(1);
}

void UVaesenGuildPanelWidget::EndConfirm(bool bConfirmed)
{
	if (!bConfirming)
	{
		return;
	}

	bConfirming = false;
	Pages->SetActiveWidgetIndex(0);
	const TFunction<void()> Confirmed = MoveTemp(PendingConfirm);
	PendingConfirm = nullptr;
	if (bConfirmed && Confirmed)
	{
		Confirmed();
	}
}

void UVaesenGuildPanelWidget::OpenMenu(const FVaesenGuildPerson& Person, bool bInvited, const FVector2D& ScreenPosition)
{
	CloseMenu();
	UButton* const Entry = bInvited ? MenuWithdrawButton : MenuPromoteButton;
	const TSharedPtr<SWidget> Parent = GetCachedWidget();
	if (!Entry || !Parent.IsValid() || PendingRequests > 0 || bConfirming)
	{
		return;
	}

	MenuPerson = Person;
	Menu = FSlateApplication::Get().PushMenu(
		Parent.ToSharedRef(),
		FWidgetPath(),
		SNew(SBorder).BorderImage(&MenuBrush).Padding(4.0f)[Entry->TakeWidget()],
		ScreenPosition,
		FPopupTransitionEffect(FPopupTransitionEffect::ContextMenu));
	if (Menu.IsValid())
	{
		// Clicking elsewhere closes it too.
		Menu->GetOnMenuDismissed().AddWeakLambda(this, [this](TSharedRef<IMenu>) { Menu.Reset(); });
	}
}

void UVaesenGuildPanelWidget::CloseMenu()
{
	if (const TSharedPtr<IMenu> Open = MoveTemp(Menu))
	{
		Menu.Reset();
		Open->Dismiss();
	}
}

#undef LOCTEXT_NAMESPACE
