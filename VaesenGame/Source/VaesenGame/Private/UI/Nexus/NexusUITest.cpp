// A walk through the in-game menu for looking at it without playing: Vaesen.UI.TestMenu in the console.
// Not in shipping builds.

#include "CoreMinimal.h"

#if !UE_BUILD_SHIPPING

#include "Blueprint/WidgetBlueprintLibrary.h"
#include "Containers/Ticker.h"
#include "Engine/World.h"
#include "GameFramework/Pawn.h"
#include "HAL/IConsoleManager.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenItem.h"
#include "Misc/Paths.h"
#include "Player/VaesenPlayerController.h"
#include "UI/Inventory/VaesenInventoryPanelWidget.h"
#include "UnrealClient.h"

DEFINE_LOG_CATEGORY_STATIC(LogNexusUITest, Log, All);

namespace NexusUITest
{
	struct FWalk
	{
		TWeakObjectPtr<UWorld> World;
		FString Folder;
		float Wait = 0.0f;
		int32 Step = 0;
		bool bQuit = false;
		TArray<FString> Items;

		UVaesenInventoryPanelWidget* PlayerPanel() const
		{
			TArray<UUserWidget*> Found;
			UWidgetBlueprintLibrary::GetAllWidgetsOfClass(World.Get(), Found, UVaesenInventoryPanelWidget::StaticClass(), false);
			for (UUserWidget* Widget : Found)
			{
				if (Widget->GetName() == TEXT("PlayerPanel"))
				{
					return Cast<UVaesenInventoryPanelWidget>(Widget);
				}
			}
			return nullptr;
		}

		void Picture(const TCHAR* Name) const
		{
			FScreenshotRequest::RequestScreenshot(Folder / Name, true, false);
		}

		bool Tick(float DeltaTime)
		{
			AVaesenPlayerController* const Controller = World.IsValid() ? Cast<AVaesenPlayerController>(World->GetFirstPlayerController()) : nullptr;
			if (!Controller)
			{
				return false;
			}
			Wait -= DeltaTime;
			if (Wait > 0.0f || !Controller->GetPawn())
			{
				return true;
			}
			Wait = 1.0f;
			UVaesenInventoryPanelWidget* const Panel = PlayerPanel();
			switch (Step++)
			{
			case 0:
				if (UVaesenInventoryComponent* const Inventory = Controller->GetPawn()->FindComponentByClass<UVaesenInventoryComponent>(); Inventory && Controller->HasAuthority())
				{
					for (const FString& Item : Items)
					{
						if (UClass* const ItemClass = LoadClass<UVaesenItem>(nullptr, *Item))
						{
							Inventory->TryAddItemOfClass(ItemClass, 3);
						}
					}
				}
				Controller->OpenInventory();
				Wait = 3.0f;
				break;
			case 1: Picture(TEXT("1_open.png")); break;
			case 2: if (Panel) { Panel->SetSelectedIndex(0); } break;
			case 3: Picture(TEXT("2_selected.png")); break;
			case 4: if (Panel) { Panel->SetFilter(EVaesenItemFilter::Equipment); } break;
			case 5: Picture(TEXT("3_equipment.png")); break;
			case 6: if (Panel) { Panel->SetFilter(EVaesenItemFilter::Quest); } break;
			case 7: Picture(TEXT("4_empty.png")); break;
			case 8: if (Panel) { Panel->SetFilter(EVaesenItemFilter::All); } break;
			default:
				UE_LOG(LogNexusUITest, Display, TEXT("menu walk: done"));
				if (bQuit)
				{
					Controller->ConsoleCommand(TEXT("quit"));
				}
				return false;
			}
			return true;
		}
	};
}

static FAutoConsoleCommandWithWorldAndArgs GNexusUITestMenuCommand(
	TEXT("Vaesen.UI.TestMenu"),
	TEXT("Vaesen.UI.TestMenu [quit] [item class paths...]: opens the in-game menu, selects, filters, and takes pictures to Saved/NexusUI. The items named are put in the inventory first (where this is the server)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		const TSharedRef<NexusUITest::FWalk> Walk = MakeShared<NexusUITest::FWalk>();
		Walk->World = World;
		Walk->Folder = FPaths::ProjectSavedDir() / TEXT("NexusUI");
		for (const FString& Arg : Args)
		{
			if (Arg == TEXT("quit"))
			{
				Walk->bQuit = true;
			}
			else
			{
				Walk->Items.Add(Arg);
			}
		}
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Walk](float DeltaTime) { return Walk->Tick(DeltaTime); }));
	}));

static FAutoConsoleCommandWithWorldAndArgs GNexusUITestShotCommand(
	TEXT("Vaesen.UI.TestShot"),
	TEXT("Vaesen.UI.TestShot [seconds] [name] [quit]: after the seconds, takes a picture with the interface to Saved/NexusUI."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		const float Seconds = Args.Num() > 0 ? FCString::Atof(*Args[0]) : 3.0f;
		const FString Name = Args.Num() > 1 ? Args[1] : TEXT("shot");
		const bool bQuit = Args.Num() > 2 && Args[2] == TEXT("quit");
		const TSharedRef<float> Left = MakeShared<float>(Seconds);
		const TSharedRef<bool> bTaken = MakeShared<bool>(false);
		FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateLambda([Left, bTaken, Name, bQuit](float DeltaTime)
		{
			*Left -= DeltaTime;
			if (*Left > 0.0f)
			{
				return true;
			}
			if (!*bTaken)
			{
				*bTaken = true;
				*Left = 1.5f;
				FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("NexusUI") / (Name + TEXT(".png")), true, false);
				return true;
			}
			if (bQuit)
			{
				FPlatformMisc::RequestExit(false);
			}
			return false;
		}));
	}));

#endif
