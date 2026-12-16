#include "Misc/AutomationTest.h"

#if WITH_DEV_AUTOMATION_TESTS

#include "Characters/VaesenNPCCharacter.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Engine/Engine.h"
#include "Engine/World.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Interaction/VaesenInteractorComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenLibraryBook.h"
#include "Npc/VaesenAffordanceComponent.h"
#include "Npc/VaesenNpcPaths.h"
#include "World/VaesenItemPile.h"

namespace VaesenAffordanceTest
{
	constexpr EAutomationTestFlags Flags = EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ServerContext | EAutomationTestFlags::EngineFilter;

	/** An empty world in play, gone again with this. */
	struct FTestWorld
	{
		UWorld* World;

		FTestWorld()
		{
			World = UWorld::CreateWorld(EWorldType::Game, false);
			GEngine->CreateNewWorldContext(EWorldType::Game).SetCurrentWorld(World);
			World->InitializeActorsForPlay(FURL());
			World->BeginPlay();
		}

		~FTestWorld()
		{
			GEngine->DestroyWorldContext(World);
			World->DestroyWorld(false);
		}

		AVaesenItemPile* Pile(int32 Count, int32 Capacity)
		{
			FVaesenItemPileSetup Setup;
			Setup.Item = UVaesenLibraryBook::StaticClass();
			Setup.Count = Count;
			Setup.Capacity = Capacity;
			AVaesenItemPile* const Pile = World->SpawnActorDeferred<AVaesenItemPile>(AVaesenItemPile::StaticClass(), FTransform::Identity);
			Pile->SetUp(Setup);
			Pile->FinishSpawning(FTransform::Identity);
			// Without a game mode the world doesn't start actors by itself.
			if (!Pile->HasActorBegunPlay())
			{
				Pile->DispatchBeginPlay();
			}
			return Pile;
		}

		UVaesenInventoryComponent* Inventory(int32 Capacity)
		{
			AActor* const Owner = World->SpawnActor<AActor>();
			UVaesenInventoryComponent* const Inventory = NewObject<UVaesenInventoryComponent>(Owner);
			Inventory->Capacity = Capacity;
			Inventory->RegisterComponent();
			return Inventory;
		}
	};
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenItemPileTest, "Vaesen.Npc.Affordance.Pile", VaesenAffordanceTest::Flags)

bool FVaesenItemPileTest::RunTest(const FString& Parameters)
{
	VaesenAffordanceTest::FTestWorld Test;
	AVaesenItemPile* const Pile = Test.Pile(2, 2);
	UVaesenInventoryComponent* const Reader = Test.Inventory(20);
	UVaesenInventoryComponent* const Full = Test.Inventory(0);
	const TSubclassOf<UVaesenItem> Book = UVaesenLibraryBook::StaticClass();

	TestEqual(TEXT("It starts with what it was set up with"), Pile->GetCount(), 2);
	TestFalse(TEXT("Nothing is taken without room for it"), Pile->TakeOne(*Full));
	TestFalse(TEXT("Nothing is put in by someone without one"), Pile->PutOne(*Reader));

	TestTrue(TEXT("The first is taken"), Pile->TakeOne(*Reader));
	TestTrue(TEXT("The second is taken"), Pile->TakeOne(*Reader));
	TestFalse(TEXT("An empty pile gives nothing"), Pile->TakeOne(*Reader));
	TestEqual(TEXT("None are left"), Pile->GetCount(), 0);
	TestEqual(TEXT("Both are carried"), Reader->GetItemCount(Book), 2);

	TestTrue(TEXT("One more is had from elsewhere"), Reader->TryAddItemOfClass(Book, 1).AmountGiven == 1);
	TestTrue(TEXT("One is put back"), Pile->PutOne(*Reader));
	TestTrue(TEXT("Another is put back"), Pile->PutOne(*Reader));
	TestFalse(TEXT("A full pile takes no more"), Pile->PutOne(*Reader));
	TestEqual(TEXT("It is full"), Pile->GetCount(), 2);
	TestEqual(TEXT("The one too many is still carried"), Reader->GetItemCount(Book), 1);
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenAffordanceReserveTest, "Vaesen.Npc.Affordance.Reserve", VaesenAffordanceTest::Flags)

bool FVaesenAffordanceReserveTest::RunTest(const FString& Parameters)
{
	VaesenAffordanceTest::FTestWorld Test;
	AVaesenBaseCharacter* const First = Test.World->SpawnActor<AVaesenNPCCharacter>();
	AVaesenBaseCharacter* const Second = Test.World->SpawnActor<AVaesenNPCCharacter>();
	UVaesenAffordanceComponent* const Affordance = NewObject<UVaesenAffordanceComponent>(Test.World->SpawnActor<AActor>());
	if (!TestNotNull(TEXT("First"), First) || !TestNotNull(TEXT("Second"), Second))
	{
		return false;
	}

	bool bAllowed = true;
	int32 Done = 0;
	Affordance->CheckObject.BindLambda([&bAllowed](const AVaesenBaseCharacter&) { return bAllowed; });
	Affordance->ActOnObject.BindLambda([&Done](AVaesenBaseCharacter&) { ++Done; return true; });

	TestTrue(TEXT("The first one there gets it"), Affordance->Reserve(*First));
	TestFalse(TEXT("The second doesn't"), Affordance->Reserve(*Second));
	Affordance->Release(*Second);
	TestFalse(TEXT("Nor by letting go of what isn't theirs"), Affordance->Reserve(*Second));
	TestTrue(TEXT("The first does it"), Affordance->Perform(*First));
	Affordance->Release(*First);
	TestTrue(TEXT("Then it is the second's turn"), Affordance->Reserve(*Second));

	bAllowed = false;
	TestFalse(TEXT("What has become impossible isn't done"), Affordance->Perform(*Second));
	TestEqual(TEXT("It was done once"), Done, 1);

	bAllowed = true;
	Second->Destroy();
	TestTrue(TEXT("Someone who is gone keeps nothing"), Affordance->Reserve(*First));
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenNpcFocusTest, "Vaesen.Npc.Affordance.Focus", VaesenAffordanceTest::Flags)

bool FVaesenNpcFocusTest::RunTest(const FString& Parameters)
{
	// An NPC has the players' body, and its controller is local to the server: the host would see the card of whatever
	// the NPC stands at.
	VaesenAffordanceTest::FTestWorld Test;
	AVaesenItemPile* const Pile = Test.Pile(2, 2);
	FActorSpawnParameters Spawning;
	Spawning.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
	AVaesenPlayerCharacter* const Npc = Test.World->SpawnActor<AVaesenPlayerCharacter>(FVector(90.0, 0.0, 0.0), FRotator(0.0, 180.0, 0.0), Spawning);
	if (!TestNotNull(TEXT("The NPC"), Npc))
	{
		return false;
	}
	Npc->SpawnDefaultController();
	TestTrue(TEXT("Its controller is local"), Npc->IsLocallyControlled());
	TestTrue(TEXT("The pile is within its reach"), Pile->FindComponentByClass<UVaesenInteractionComponent>()->CanInteract(Npc));

	Test.World->TimeSeconds = 10.0;
	Npc->GetInteractor()->TickComponent(0.1f, LEVELTICK_All, nullptr);
	TestNull(TEXT("It looks at nothing, as a player would"), Npc->GetInteractor()->GetViewedInteractionComponent());
	return true;
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenNpcPathsTest, "Vaesen.Npc.Paths", VaesenAffordanceTest::Flags)

bool FVaesenNpcPathsTest::RunTest(const FString& Parameters)
{
	FVaesenNpcPaths Paths;
	const FVector Goal(1000.0, 1000.0, 0.0);
	TestEqual(TEXT("Without waypoints it is straight there"), Paths.FindRoute(FVector::ZeroVector, Goal), TArray<FVector>{ Goal });

	// Two ways from a to d: by b, and a long one by c. Nothing leads to e.
	const FVector A(0.0, 0.0, 0.0), B(500.0, 500.0, 0.0), C(5000.0, 0.0, 0.0), D(1000.0, 900.0, 0.0), E(-3000.0, 0.0, 0.0);
	Paths.AddNode(TEXT("a"), A, { TEXT("b"), TEXT("c") });
	Paths.AddNode(TEXT("b"), B, { TEXT("d") });
	Paths.AddNode(TEXT("c"), C, { TEXT("d") });
	Paths.AddNode(TEXT("d"), D, {});
	Paths.AddNode(TEXT("e"), E, {});
	TestEqual(TEXT("The shorter way"), Paths.FindWay(TEXT("a"), TEXT("d")), TArray<FVector>{ A, B, D });
	TestEqual(TEXT("No way"), Paths.FindWay(TEXT("a"), TEXT("e")).Num(), 0);
	TestEqual(TEXT("The route ends at the spot itself"), Paths.FindRoute(FVector(10.0, 0.0, 0.0), Goal), TArray<FVector>{ A, B, D, Goal });
	TestEqual(TEXT("Within one waypoint's reach it is straight there"), Paths.FindRoute(A, FVector(50.0, 0.0, 0.0)).Num(), 1);
	return true;
}

#endif
