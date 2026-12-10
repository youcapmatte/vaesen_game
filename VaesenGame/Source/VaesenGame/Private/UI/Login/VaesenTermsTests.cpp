#include "Misc/AutomationTest.h"

#if WITH_AUTOMATION_TESTS

#include "Blueprint/WidgetTree.h"
#include "Components/Button.h"
#include "Components/ScrollBox.h"
#include "Core/VaesenSessionSubsystem.h"
#include "Core/VaesenSettings.h"
#include "Engine/Engine.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "Misc/CommandLine.h"
#include "Misc/PackageName.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "Online/VaesenApiSubsystem.h"
#include "Tests/AutomationCommon.h"
#include "UI/Login/VaesenLoginWidget.h"
#include "UI/Login/VaesenTermsWidget.h"
#include "UnrealClient.h"
#include "UObject/UObjectIterator.h"

/*
 * The terms dialog, in a running game on the login map:
 *   UnrealEditor.exe VaesenGame.uproject -game -windowed -ExecCmds="Automation RunTests Vaesen.Login.Terms"
 * EndToEnd also needs the API, and an account with terms left to accept (it accepts them):
 *   -ApiBaseUrl=http://localhost:5230 -DevPlayer=<username>
 * Pictures go to Saved/Screenshots/Terms.
 */

namespace VaesenTermsTest
{
	constexpr auto Flags = EAutomationTestFlags::ClientContext | EAutomationTestFlags::ProductFilter;
	constexpr double Timeout = 60.0;

	UWorld* GetGameWorld()
	{
		for (const FWorldContext& Context : GEngine->GetWorldContexts())
		{
			if (Context.WorldType == EWorldType::Game && Context.World())
			{
				return Context.World();
			}
		}
		return nullptr;
	}

	template <typename T>
	T* FindOnScreen()
	{
		for (TObjectIterator<T> It; It; ++It)
		{
			if (It->IsInViewport())
			{
				return *It;
			}
		}
		return nullptr;
	}

	template <typename T>
	T* Find(const UUserWidget* Widget, const TCHAR* Name)
	{
		return Widget && Widget->WidgetTree ? Cast<T>(Widget->WidgetTree->FindWidget(FName(Name))) : nullptr;
	}

	bool CanAccept(const UVaesenTermsWidget* Widget)
	{
		const UButton* const Button = Find<UButton>(Widget, TEXT("AcceptButton"));
		return Button && Button->GetIsEnabled();
	}

	void Press(const UUserWidget* Widget, const TCHAR* Name)
	{
		if (UButton* const Button = Find<UButton>(Widget, Name))
		{
			Button->OnClicked.Broadcast();
		}
	}

	void TakePicture(const TCHAR* Name)
	{
		FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("Screenshots/Terms") / Name + TEXT(".png"), /*bShowUI*/ true, /*bAddFilenameSuffix*/ false);
	}

	/** Waits until something is so; fails the test when it takes too long. */
	class FUntil : public IAutomationLatentCommand
	{
	public:
		FUntil(FAutomationTestBase* InTest, const TCHAR* InWhat, TFunction<bool()> InCondition)
			: Test(InTest), What(InWhat), Condition(MoveTemp(InCondition))
		{
		}

		virtual bool Update() override
		{
			if (Test->HasAnyErrors() || Condition())
			{
				return true;
			}
			if (GetCurrentRunTime() > Timeout)
			{
				Test->AddError(FString::Printf(TEXT("Waited in vain: %s"), *What));
				return true;
			}
			return false;
		}

	private:
		FAutomationTestBase* Test;
		FString What;
		TFunction<bool()> Condition;
	};

	/** Does something, unless the test has already failed (or even then: bAlways). */
	class FStep : public IAutomationLatentCommand
	{
	public:
		FStep(FAutomationTestBase* InTest, TFunction<void()> InAction, bool bInAlways) : Test(InTest), Action(MoveTemp(InAction)), bAlways(bInAlways) {}

		virtual bool Update() override
		{
			if (bAlways || !Test->HasAnyErrors())
			{
				Action();
			}
			return true;
		}

	private:
		FAutomationTestBase* Test;
		TFunction<void()> Action;
		bool bAlways;
	};

	void Until(FAutomationTestBase* Test, const TCHAR* What, TFunction<bool()> Condition)
	{
		FAutomationTestFramework::Get().EnqueueLatentCommand(MakeShared<FUntil>(Test, What, MoveTemp(Condition)));
	}

	void Then(FAutomationTestBase* Test, TFunction<void()> Action, bool bAlways = false)
	{
		FAutomationTestFramework::Get().EnqueueLatentCommand(MakeShared<FStep>(Test, MoveTemp(Action), bAlways));
	}

	void Wait(float Seconds)
	{
		FAutomationTestFramework::Get().EnqueueLatentCommand(MakeShared<FWaitLatentCommand>(Seconds));
	}

	FVaesenPlayTerms MakeTerms(const TCHAR* Title, int32 Lines)
	{
		FVaesenPlayTerms Terms;
		Terms.Id = Title;
		Terms.Number = 1;
		Terms.Title = Title;
		for (int32 Line = 0; Line < Lines; ++Line)
		{
			Terms.Text += TEXT("A paragraph long enough to wrap over more than one line when the dialog is as wide as it is on the login screen, or so one would think.\n\n");
		}
		return Terms;
	}
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenTermsScrollTest, "Vaesen.Login.Terms.AcceptOnlyAtTheEnd", VaesenTermsTest::Flags)

bool FVaesenTermsScrollTest::RunTest(const FString& Parameters)
{
	using namespace VaesenTermsTest;

	UWorld* const World = GetGameWorld();
	const TSubclassOf<UVaesenTermsWidget> TermsClass = UVaesenSettings::Get()->TermsWidget.LoadSynchronous();
	if (!TestNotNull(TEXT("A game world"), World) || !TestNotNull(TEXT("The Terms Widget of the project settings"), TermsClass.Get()))
	{
		return false;
	}

	const TStrongObjectPtr<UVaesenTermsWidget> Widget(CreateWidget<UVaesenTermsWidget>(World->GetFirstPlayerController(), TermsClass));
	for (const TCHAR* const Name : { TEXT("TermsScrollBox"), TEXT("AcceptButton"), TEXT("DeclineButton"), TEXT("HintText"), TEXT("StatusText") })
	{
		TestNotNull(Name, Find<UWidget>(Widget.Get(), Name));
	}
	Widget->AddToViewport(100);
	Widget->SetTerms({ MakeTerms(TEXT("Long"), 30), MakeTerms(TEXT("Another"), 2) });

	Wait(1.5f);
	Then(this, [this, Widget]()
	{
		TestFalse(TEXT("Accept is off before scrolling"), CanAccept(Widget.Get()));
		Find<UScrollBox>(Widget.Get(), TEXT("TermsScrollBox"))->SetScrollOffset(400.0f);
	});
	Wait(0.5f);
	Then(this, [this, Widget]()
	{
		TestFalse(TEXT("Accept is off part of the way"), CanAccept(Widget.Get()));
		Find<UScrollBox>(Widget.Get(), TEXT("TermsScrollBox"))->ScrollToEnd();
	});
	Wait(0.5f);
	Then(this, [this, Widget]()
	{
		TestTrue(TEXT("Accept is on at the end"), CanAccept(Widget.Get()));
		Find<UScrollBox>(Widget.Get(), TEXT("TermsScrollBox"))->ScrollToStart();
	});
	Wait(0.5f);
	Then(this, [this, Widget]()
	{
		TestTrue(TEXT("Accept stays on after scrolling back"), CanAccept(Widget.Get()));
		Widget->SetTerms({ MakeTerms(TEXT("Short"), 1) });
		TestFalse(TEXT("Other terms start over"), CanAccept(Widget.Get()));
	});
	Until(this, TEXT("Accept on when everything fits"), [Widget]() { return CanAccept(Widget.Get()); });
	Then(this, [Widget]() { Widget->RemoveFromParent(); }, /*bAlways*/ true);
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenTermsEndToEndTest, "Vaesen.Login.Terms.EndToEnd", VaesenTermsTest::Flags)

bool FVaesenTermsEndToEndTest::RunTest(const FString& Parameters)
{
	using namespace VaesenTermsTest;

	FString Player;
	UWorld* const World = GetGameWorld();
	if (!World || !FParse::Value(FCommandLine::Get(), TEXT("DevPlayer="), Player))
	{
		AddInfo(TEXT("Skipped: needs the API and -DevPlayer=<an account with terms left to accept>."));
		return true;
	}
	UGameInstance* const Game = World->GetGameInstance();

	// The engine logs this as an error for every front-end screen; it has nothing to do with the terms.
	AddExpectedErrorPlain(TEXT("Attempting to focus Non-Focusable widget"), EAutomationExpectedErrorFlags::Contains, -1);

	const auto TermsShown = []() { return FindOnScreen<UVaesenTermsWidget>() != nullptr; };
	Until(this, TEXT("the terms after the login"), TermsShown);
	Wait(1.5f);
	Then(this, [this]()
	{
		TestFalse(TEXT("Accept is off"), CanAccept(FindOnScreen<UVaesenTermsWidget>()));
		TakePicture(TEXT("1-Start"));
	});
	Wait(1.0f);

	Then(this, []() { Press(FindOnScreen<UVaesenTermsWidget>(), TEXT("DeclineButton")); });
	Wait(1.0f);
	Then(this, [this, Game]()
	{
		TestNull(TEXT("The terms after going back"), FindOnScreen<UVaesenTermsWidget>());
		TestFalse(TEXT("Logged in after going back"), Game->GetSubsystem<UVaesenSessionSubsystem>()->IsLoggedIn());
		const UButton* const Login = Find<UButton>(FindOnScreen<UVaesenLoginWidget>(), TEXT("LoginButton"));
		TestTrue(TEXT("The login form can be used"), Login && Login->GetIsEnabled());
		TakePicture(TEXT("2-Declined"));
	});
	Wait(1.0f);

	Then(this, [this, Game, Player]()
	{
		Game->GetSubsystem<UVaesenApiSubsystem>()->Login(Player, TEXT("dev"), nullptr, [this](bool bSuccess, const FString& Error)
		{
			UVaesenLoginWidget* const Login = FindOnScreen<UVaesenLoginWidget>();
			if (bSuccess && Login)
			{
				Login->ContinueAfterLogin();
			}
			else
			{
				AddError(TEXT("Second login: ") + Error);
			}
		});
	});
	Until(this, TEXT("the terms after the second login"), TermsShown);
	Wait(1.0f);
	Then(this, []() { Find<UScrollBox>(FindOnScreen<UVaesenTermsWidget>(), TEXT("TermsScrollBox"))->ScrollToEnd(); });
	Wait(1.0f);
	Then(this, [this]()
	{
		TestTrue(TEXT("Accept is on at the end"), CanAccept(FindOnScreen<UVaesenTermsWidget>()));
		TakePicture(TEXT("3-End"));
	});
	Wait(1.0f);

	Then(this, []() { Press(FindOnScreen<UVaesenTermsWidget>(), TEXT("AcceptButton")); });
	Until(this, TEXT("the character select map"), []()
	{
		const UWorld* const Now = GetGameWorld();
		return Now && Now->GetMapName() == FPackageName::GetShortName(UVaesenSettings::Get()->CharacterSelectMap.GetLongPackageName());
	});
	Wait(3.0f);
	Then(this, [this]()
	{
		const UWorld* const Now = GetGameWorld();
		TestTrue(TEXT("Still logged in"), Now && Now->GetGameInstance()->GetSubsystem<UVaesenSessionSubsystem>()->IsLoggedIn());
		TakePicture(TEXT("4-Accepted"));
	});
	Wait(1.0f);
	return true;
}

#endif
