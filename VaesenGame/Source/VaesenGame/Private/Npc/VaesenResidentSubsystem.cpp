#include "Npc/VaesenResidentSubsystem.h"

#include "Algo/Reverse.h"
#include "Algo/BinarySearch.h"
#include "Algo/ForEach.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/CapsuleComponent.h"
#include "Dom/JsonObject.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "Game/VaesenGameState.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/PlayerController.h"
#include "HAL/IConsoleManager.h"
#include "Misc/App.h"
#include "Misc/FileHelper.h"
#include "Misc/Paths.h"
#include "Npc/VaesenNpcSubsystem.h"
#include "Serialization/JsonReader.h"
#include "Serialization/JsonSerializer.h"
#include "TimerManager.h"
#include "World/VaesenDoor.h"
#include "World/VaesenServerRegion.h"
#include "World/VaesenWorldTime.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenResidents, Log, All);

static TAutoConsoleVariable<int32> CVarVaesenResidents(
	TEXT("Vaesen.Residents.Bodies"), -1,
	TEXT("On the server: the most of Uppsala's residents with a body at one time. Below 0: as in the config (MaxBodies)."), ECVF_Cheat);

static TAutoConsoleVariable<int32> CVarVaesenWeekday(
	TEXT("Vaesen.Residents.Weekday"), -1,
	TEXT("On the server: the day of the week Uppsala's residents live, 0 Monday .. 6 Sunday. Below 0: today."), ECVF_Cheat);

static FAutoConsoleCommandWithWorldArgsAndOutputDevice GVaesenResidentsCommand(
	TEXT("Vaesen.Residents.List"),
	TEXT("Vaesen.Residents.List [text]: what Uppsala's residents are doing, those with the text in their line (server)."),
	FConsoleCommandWithWorldArgsAndOutputDeviceDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World, FOutputDevice& Out)
	{
		if (const UVaesenResidentSubsystem* const Residents = World ? World->GetSubsystem<UVaesenResidentSubsystem>() : nullptr)
		{
			// Asked by a player through ServerExec, it is still to stand in the server's own log.
			Residents->Describe(FString::Join(Args, TEXT(" ")), World->GetNetMode() == NM_DedicatedServer ? static_cast<FOutputDevice&>(*GLog) : Out);
		}
	}));

#if !UE_BUILD_SHIPPING
static TAutoConsoleVariable<int32> CVarVaesenResidentsBlind(
	TEXT("Vaesen.Residents.Blind"), 0,
	TEXT("To see that the test of the residents' ways can fail: 1, they do not open doors; 2, they walk straight at where they are going."), ECVF_Cheat);

static FAutoConsoleCommandWithWorldAndArgs GVaesenResidentsWatchCommand(
	TEXT("Vaesen.Residents.Watch"),
	TEXT("Vaesen.Residents.Watch <minutes> [quit]: puts the player in the middle of the square, and after that long says in the log how the residents got on (server)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		if (UVaesenResidentSubsystem* const Residents = World ? World->GetSubsystem<UVaesenResidentSubsystem>() : nullptr)
		{
			Residents->Watch(Args.IsEmpty() ? 5.0f : FCString::Atof(*Args[0]), Args.Contains(TEXT("quit")));
		}
	}));

static FAutoConsoleCommandWithWorldAndArgs GVaesenResidentsTestCommand(
	TEXT("Vaesen.Residents.Test"),
	TEXT("Vaesen.Residents.Test [place|all] [part] [parts] [quit]: has somebody walk from the street into every room of those places, and says who could not (server)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		if (UVaesenResidentSubsystem* const Residents = World ? World->GetSubsystem<UVaesenResidentSubsystem>() : nullptr)
		{
			Residents->TestDoors(Args.IsEmpty() || Args[0] == TEXT("all") ? FString() : Args[0], Args.Num() > 1 ? FCString::Atoi(*Args[1]) : 0, Args.Num() > 2 ? FCString::Atoi(*Args[2]) : 1, Args.Contains(TEXT("quit")));
		}
	}));
#endif

namespace VaesenResidents
{
	constexpr double DayMinutes = 1440.0;
	constexpr double Speed = AVaesenBaseCharacter::NpcWalkSpeed;
	/** Longer than any way in the quarter takes (minutes): whoever set off before that is there. */
	constexpr double LongestWalk = 15.0;
	/** A walker keeps this far from what stands beside the way, and at most so far from its middle (cm). */
	constexpr float Elbow = 60.0f;
	constexpr float FarthestAside = 180.0f;

	TSharedPtr<FJsonObject> Read(const TCHAR* Name)
	{
		FString Text;
		TSharedPtr<FJsonObject> Json;
		const FString Path = FPaths::ProjectContentDir() / TEXT("Vaesen/Data/Uppsala") / Name;
		if (!FFileHelper::LoadFileToString(Text, *Path) || !FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Text), Json) || !Json)
		{
			UE_LOG(LogVaesenResidents, Error, TEXT("Nobody lives in Uppsala: could not read %s"), *Path);
			return nullptr;
		}
		return Json;
	}

	FVector ToVector(const TArray<TSharedPtr<FJsonValue>>& Of)
	{
		return FVector(Of[0]->AsNumber(), Of[1]->AsNumber(), Of[2]->AsNumber());
	}
}

bool UVaesenResidentSubsystem::DoesSupportWorldType(const EWorldType::Type WorldType) const
{
	return WorldType == EWorldType::Game || WorldType == EWorldType::PIE;
}

void UVaesenResidentSubsystem::OnWorldBeginPlay(UWorld& InWorld)
{
	Super::OnWorldBeginPlay(InWorld);
	if (InWorld.GetNetMode() != NM_Client && !Map.IsEmpty() && InWorld.GetOutermost()->GetName().Contains(Map) && !Load())
	{
		Residents.Reset();
	}
}

bool UVaesenResidentSubsystem::Load()
{
	const double Began = FPlatformTime::Seconds();
	const TSharedPtr<FJsonObject> Town = VaesenResidents::Read(TEXT("ways.json"));
	const TSharedPtr<FJsonObject> People = VaesenResidents::Read(TEXT("residents.json"));
	if (!Town || !People)
	{
		return false;
	}

	for (const TSharedPtr<FJsonValue>& Node : Town->GetArrayField(TEXT("nodes")))
	{
		Nodes.Add(VaesenResidents::ToVector(Node->AsArray()));
	}
	Ways.SetNum(Nodes.Num());
	Indoors.Init(true, Nodes.Num());
	for (const TSharedPtr<FJsonValue>& Link : Town->GetArrayField(TEXT("links")))
	{
		const TArray<TSharedPtr<FJsonValue>>& Of = Link->AsArray();
		const int32 A = (int32)Of[0]->AsNumber(), B = (int32)Of[1]->AsNumber();
		if (!Nodes.IsValidIndex(A) || !Nodes.IsValidIndex(B))
		{
			UE_LOG(LogVaesenResidents, Error, TEXT("Nobody lives in Uppsala: ways.json has a way between places that are not in it."));
			return false;
		}
		const float Length = (float)FVector::Dist2D(Nodes[A], Nodes[B]);
		const float Room = (float)Of[2]->AsNumber();
		Ways[A].Add({ B, Length, Room });
		Ways[B].Add({ A, Length, Room });
		if (Room > 0.0f)
		{
			Indoors[A] = false;
			Indoors[B] = false;
		}
	}
	for (const TPair<FString, TSharedPtr<FJsonValue>>& Place : Town->GetObjectField(TEXT("places"))->Values)
	{
		const TSharedPtr<FJsonObject> Of = Place.Value->AsObject();
		FHouse& House = Houses.AddDefaulted_GetRef();
		House.Id = Place.Key;
		House.Outside = (int32)Of->GetNumberField(TEXT("outside"));
		House.Door = VaesenResidents::ToVector(Of->GetArrayField(TEXT("door")));
		HouseByOutside.Add(House.Outside, Houses.Num() - 1);
	}
	for (const TPair<FString, TSharedPtr<FJsonValue>>& Spot : Town->GetObjectField(TEXT("spots"))->Values)
	{
		const TArray<TSharedPtr<FJsonValue>>& Of = Spot.Value->AsArray();
		Spots.Add(Spot.Key, { (int32)Of[0]->AsNumber(), (float)Of[1]->AsNumber() });
	}
	const TArray<TSharedPtr<FJsonValue>>& Square = Town->GetArrayField(TEXT("square"));
	FVector Middle = FVector::ZeroVector;
	for (const TSharedPtr<FJsonValue>& Node : Square)
	{
		Middle += Nodes[(int32)Node->AsNumber()] / Square.Num();
	}
	FRandomStream Dice(1880);
	for (int32 Index = 0; Index < Square.Num(); ++Index)
	{
		// Facing more or less in towards the square.
		const int32 Node = (int32)Square[Index]->AsNumber();
		Spots.Add(FString::Printf(TEXT("square/%d"), Index), { Node, (float)(Middle - Nodes[Node]).Rotation().Yaw + Dice.FRandRange(-80.0f, 80.0f) });
	}
	const TArray<TSharedPtr<FJsonValue>>& Edge = Town->GetArrayField(TEXT("edge"));
	for (int32 Index = 0; Index < Edge.Num(); ++Index)
	{
		Spots.Add(FString::Printf(TEXT("edge/%d"), Index), { (int32)Edge[Index]->AsNumber(), 0.0f });
	}

	for (const TSharedPtr<FJsonValue>& Person : People->GetArrayField(TEXT("people")))
	{
		const TSharedPtr<FJsonObject> Of = Person->AsObject();
		FResident One;
		One.Id = Of->GetStringField(TEXT("id"));
		One.Name = Of->GetStringField(TEXT("name"));
		One.Role = Of->GetStringField(TEXT("role"));
		One.Home = Of->GetStringField(TEXT("home"));
		One.Seed = (uint32)Of->GetNumberField(TEXT("seed"));
		One.Lane = FRandomStream((int32)One.Seed).FRandRange(0.25f, 1.0f);
		bool bGood = true;
		for (const TSharedPtr<FJsonValue>& Day : Of->GetArrayField(TEXT("days")))
		{
			TArray<FStay>& Stays = One.Days.AddDefaulted_GetRef();
			for (const TSharedPtr<FJsonValue>& Stay : Day->AsArray())
			{
				const TArray<TSharedPtr<FJsonValue>>& Has = Stay->AsArray();
				FStay& Made = Stays.AddDefaulted_GetRef();
				Made.From = (int32)Has[0]->AsNumber();
				Made.Activity = Has[1]->AsString();
				Made.Spot = Has[2]->AsString();
				Made.bHidden = Made.Activity == TEXT("sleep") || Made.Spot.StartsWith(TEXT("edge/"));
				if (const TPair<int32, float>* const Spot = Spots.Find(Made.Spot))
				{
					Made.Node = Spot->Key;
					Made.Yaw = Spot->Value;
				}
				else
				{
					bGood = false;
				}
			}
			bGood = bGood && !Stays.IsEmpty() && Stays[0].From == 0;
		}
		const TArray<TSharedPtr<FJsonValue>>& Week = Of->GetArrayField(TEXT("week"));
		for (int32 Index = 0; Index < 7; ++Index)
		{
			One.Week[Index] = Week.IsValidIndex(Index) ? (int32)Week[Index]->AsNumber() : INDEX_NONE;
			bGood = bGood && One.Days.IsValidIndex(One.Week[Index]);
		}
		if (bGood)
		{
			Residents.Add(MoveTemp(One));
		}
		else
		{
			UE_LOG(LogVaesenResidents, Warning, TEXT("%s (%s) is left out: their days do not fit ways.json. Run Scripts/Uppsala/town_people.py again."), *One.Name, *One.Id);
		}
	}
	UE_LOG(LogVaesenResidents, Log, TEXT("%d people live in %d places; read in %.0f ms"), Residents.Num(), Houses.Num(), 1000.0 * (FPlatformTime::Seconds() - Began));
	return true;
}

int32 UVaesenResidentSubsystem::FindWeekday() const
{
	if (const int32 Told = CVarVaesenWeekday.GetValueOnGameThread(); Told >= 0)
	{
		return Told % 7;
	}
	const AVaesenGameState* const GameState = GetWorld()->GetGameState<AVaesenGameState>();
	const FDateTime Utc = FDateTime::UtcNow();
	// EDayOfWeek begins with Monday.
	return (int32)(GameState ? VaesenServerRegion::LocalTime(GameState->GetServerRegion(), Utc) : Utc).GetDayOfWeek();
}

const UVaesenResidentSubsystem::FStay* UVaesenResidentSubsystem::GetStay(const FResident& One) const
{
	return One.Days.IsValidIndex(One.Day) && One.Days[One.Day].IsValidIndex(One.Stay) ? &One.Days[One.Day][One.Stay] : nullptr;
}

bool UVaesenResidentSubsystem::FindPath(int32 From, int32 To, TArray<int32>& OutPath) const
{
	OutPath.Reset();
	Cost.Init(MAX_flt, Nodes.Num());
	Came.Init(INDEX_NONE, Nodes.Num());
	using FOpen = TPair<float, int32>;
	const auto Before = [](const FOpen& A, const FOpen& B) { return A.Key < B.Key; };
	TArray<FOpen> Open;
	Cost[From] = 0.0f;
	Open.HeapPush({ 0.0f, From }, Before);
	while (!Open.IsEmpty())
	{
		FOpen Top;
		Open.HeapPop(Top, Before, EAllowShrinking::No);
		const int32 Node = Top.Value;
		if (Node == To)
		{
			for (int32 Step = To; Step != INDEX_NONE; Step = Came[Step])
			{
				OutPath.Add(Step);
			}
			Algo::Reverse(OutPath);
			return true;
		}
		if (Top.Key > Cost[Node] + (float)FVector::Dist2D(Nodes[Node], Nodes[To]) + 1.0f)
		{
			continue;
		}
		for (const FWay& Way : Ways[Node])
		{
			const float There = Cost[Node] + Way.Length;
			if (There < Cost[Way.To])
			{
				Cost[Way.To] = There;
				Came[Way.To] = Node;
				Open.HeapPush({ There + (float)FVector::Dist2D(Nodes[Way.To], Nodes[To]), Way.To }, Before);
			}
		}
	}
	return false;
}

bool UVaesenResidentSubsystem::SetOff(FResident& One, int32 From, int32 To) const
{
	One.Points.Reset();
	One.At.Reset();
	One.Along = 0.0;
	One.Next = 0;
	One.StuckFor = 0.0f;
	One.Nearest = MAX_dbl;
	One.bThere = false;
	if (!FindPath(From, To, One.Path))
	{
		One.Path = { To };
	}

#if !UE_BUILD_SHIPPING
	if (CVarVaesenResidentsBlind.GetValueOnGameThread() == 2)
	{
		One.Path = { From, To };
	}
#endif
	const TArray<int32>& Path = One.Path;
	const auto RoomOf = [this](int32 A, int32 B)
	{
		const FWay* const Way = Ways[A].FindByPredicate([B](const FWay& Each) { return Each.To == B; });
		return Way ? Way->Room : 0.0f;
	};
	for (int32 Index = 0; Index < Path.Num(); ++Index)
	{
		FVector Point = Nodes[Path[Index]];
		if (Index > 0 && Index + 1 < Path.Num())
		{
			// Keeps to the right, as far as the narrower of the two ways that meet here lets them.
			const float Room = FMath::Min(RoomOf(Path[Index - 1], Path[Index]), RoomOf(Path[Index], Path[Index + 1]));
			const float Aside = FMath::Clamp(Room - VaesenResidents::Elbow, 0.0f, VaesenResidents::FarthestAside) * One.Lane;
			if (Aside > 1.0f)
			{
				const FVector In = (Point - Nodes[Path[Index - 1]]).GetSafeNormal2D();
				const FVector Out = (Nodes[Path[Index + 1]] - Point).GetSafeNormal2D();
				const FVector Along = (In + Out).GetSafeNormal2D();
				// The way turns right with yaw: right of (x, y) is (-y, x).
				Point += FVector(-Along.Y, Along.X, 0.0) * Aside;
			}
		}
		One.At.Add(Index == 0 ? 0.0 : One.At.Last() + FVector::Dist2D(One.Points.Last(), Point));
		One.Points.Add(Point);
	}
	return Path.Num() > 1 || From == To;
}

void UVaesenResidentSubsystem::PutOne(FResident& One, int32 Weekday, double Minute) const
{
	One.Day = One.Week[Weekday];
	const TArray<FStay>& Stays = One.Days[One.Day];
	One.Stay = 0;
	while (One.Stay + 1 < Stays.Num() && Stays[One.Stay + 1].From <= Minute)
	{
		++One.Stay;
	}
	const FStay& Now = Stays[One.Stay];
	const double Since = Minute - Now.From;
	if (One.Stay > 0 && Since < VaesenResidents::LongestWalk && Stays[One.Stay - 1].Node != Now.Node && SetOff(One, Stays[One.Stay - 1].Node, Now.Node))
	{
		One.Along = Since * 60.0 * VaesenResidents::Speed;
		One.bThere = One.Along >= One.At.Last();
	}
	else
	{
		One.bThere = true;
	}
}

void UVaesenResidentSubsystem::PutEverybody(int32 Weekday, double Minute)
{
	const double Began = FPlatformTime::Seconds();
	int32 Out = 0;
	for (FResident& One : Residents)
	{
		TakeBody(One);
		PutOne(One, Weekday, Minute);
		Out += One.bThere ? 0 : 1;
	}
	UE_LOG(LogVaesenResidents, Log, TEXT("%02d:%02d on day %d: %d of %d are on their way somewhere; reckoned in %.1f ms"), (int32)Minute / 60, (int32)Minute % 60, Weekday, Out, Residents.Num(), 1000.0 * (FPlatformTime::Seconds() - Began));
}

void UVaesenResidentSubsystem::Advance(FResident& One, int32 Weekday, double Minute, float DeltaTime)
{
	const int32 Day = One.Week[Weekday];
	const TArray<FStay>& Stays = One.Days[Day];
	int32 Index = Day == One.Day ? FMath::Max(One.Stay, 0) : 0;
	while (Index + 1 < Stays.Num() && Stays[Index + 1].From <= Minute)
	{
		++Index;
	}
	if (Day != One.Day || Index != One.Stay)
	{
		const FStay* const Before = GetStay(One);
		const int32 To = Stays[Index].Node;
		// From where they are: their spot, or the point they were making for.
		int32 From = Before ? Before->Node : To;
		if (!One.bThere && !One.Path.IsEmpty())
		{
			const int32 Towards = One.Body.IsValid() ? One.Next : FMath::Min(Algo::UpperBound(One.At, One.Along), One.Path.Num() - 1);
			From = One.Path[FMath::Clamp(Towards, 0, One.Path.Num() - 1)];
		}
		const bool bSame = Before && Before->Node == To;
		One.Day = Day;
		One.Stay = Index;
		if (!bSame)
		{
			SetOff(One, From, To);
		}
	}

	if (!One.bThere && !One.Body.IsValid())
	{
		One.Along += DeltaTime * VaesenResidents::Speed;
		One.bThere = One.At.IsEmpty() || One.Along >= One.At.Last();
	}
}

FVector UVaesenResidentSubsystem::WhereIs(const FResident& One, FVector* OutAhead) const
{
	const FStay* const Stay = GetStay(One);
	if (One.bThere || One.Points.IsEmpty())
	{
		const FVector Here = Stay ? Nodes[Stay->Node] : FVector::ZeroVector;
		if (OutAhead)
		{
			*OutAhead = Here + (Stay ? FRotator(0.0, Stay->Yaw, 0.0).Vector() : FVector::ForwardVector) * 100.0;
		}
		return Here;
	}
	const int32 Next = FMath::Clamp(Algo::UpperBound(One.At, One.Along), 1, FMath::Max(1, One.Points.Num() - 1));
	if (!One.Points.IsValidIndex(Next))
	{
		return One.Points[0];
	}
	const double Length = One.At[Next] - One.At[Next - 1];
	if (OutAhead)
	{
		*OutAhead = One.Points[Next];
	}
	return FMath::Lerp(One.Points[Next - 1], One.Points[Next], Length > 1.0 ? FMath::Clamp((One.Along - One.At[Next - 1]) / Length, 0.0, 1.0) : 1.0);
}

bool UVaesenResidentSubsystem::IsIndoors(const FResident& One) const
{
	if (One.bThere || One.Path.IsEmpty())
	{
		const FStay* const Stay = GetStay(One);
		return Stay && Indoors[Stay->Node];
	}
	const int32 Next = One.Body.IsValid() ? One.Next : Algo::UpperBound(One.At, One.Along);
	return Indoors[One.Path[FMath::Clamp(Next, 0, One.Path.Num() - 1)]];
}

void UVaesenResidentSubsystem::LookForPlayers()
{
	const double Now = GetWorld()->GetTimeSeconds();
	TArray<FOnlooker> Found;
	for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
	{
		const APlayerController* const Player = It->Get();
		APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		if (!Pawn)
		{
			continue;
		}
		FOnlooker& Made = Found.AddDefaulted_GetRef();
		FRotator Looks;
		Player->GetPlayerViewPoint(Made.Eyes, Looks);
		Made.Looks = Looks.Vector();
		Made.Pawn = Pawn;
		const FOnlooker* const Before = Onlookers.FindByPredicate([Pawn](const FOnlooker& Each) { return Each.Pawn == Pawn; });
		// Whoever has just come, or been put somewhere else, finds the people there already.
		Made.ArrivedAt = Before && FVector::DistSquared(Before->Eyes, Made.Eyes) < FMath::Square(2500.0) ? Before->ArrivedAt : Now;
	}
	Onlookers = MoveTemp(Found);
}

bool UVaesenResidentSubsystem::IsSeen(const FVector& Where, float Within) const
{
	const FVector Head = Where + FVector(0.0, 0.0, 150.0);
	for (const FOnlooker& Player : Onlookers)
	{
		const FVector To = Head - Player.Eyes;
		const double Distance = To.Size();
		if (Distance > Within || (Distance > 200.0 && FVector::DotProduct(To / Distance, Player.Looks) < 0.4))
		{
			continue;
		}
		FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenResidentSeen), false, Player.Pawn.Get());
		if (!GetWorld()->LineTraceTestByObjectType(Player.Eyes, Head, FCollisionObjectQueryParams(ECC_WorldStatic), Params))
		{
			return true;
		}
	}
	return false;
}

void UVaesenResidentSubsystem::ChooseBodies()
{
	struct FNear
	{
		double Distance;
		int32 Index;
	};
	const double Now = GetWorld()->GetTimeSeconds();
	TArray<FNear> Near;
	for (int32 Index = 0; Index < Residents.Num(); ++Index)
	{
		FResident& One = Residents[Index];
		const FStay* const Stay = GetStay(One);
		const AVaesenBaseCharacter* const Body = One.Body.Get();
		const FVector Where = Body ? Body->GetActorLocation() - FVector(0.0, 0.0, 96.0) : WhereIs(One);
		double Distance = MAX_dbl;
		for (const FOnlooker& Player : Onlookers)
		{
			Distance = FMath::Min(Distance, FVector::Dist(Player.Eyes, Where));
		}
		const bool bGone = One.bThere && Stay && Stay->bHidden;
		// Somebody on their way counts as out of doors while still inside: they must have a body before they step out of
		// the door, for once in sight they cannot be given one.
		// A little further before they go than before they come, so that nobody flickers at the border.
		const double Range = (One.bThere && IsIndoors(One) ? IndoorRange : OutdoorRange) + (Body ? 1000.0 : 0.0);
		if (bGone || Distance > Range)
		{
			if (Body && (Distance > Range + 2000.0 || !IsSeen(Where, OutdoorRange)))
			{
				TakeBody(One);
			}
			else if (Body)
			{
				Near.Add({ Distance, Index });
			}
			continue;
		}
		// Somebody who is there already goes before somebody just as near who is not.
		Near.Add({ Distance - (Body ? 500.0 : 0.0), Index });
	}
	Near.Sort([](const FNear& A, const FNear& B) { return A.Distance < B.Distance; });

	const int32 Told = CVarVaesenResidents.GetValueOnGameThread();
	const int32 Most = Told >= 0 ? Told : MaxBodies;
	int32 Bodies = 0;
	for (const FNear& Each : Near)
	{
		Bodies += Residents[Each.Index].Body.IsValid() ? 1 : 0;
	}
	// The furthest make way for those nearer, where nobody sees it.
	for (int32 Index = Near.Num() - 1; Index >= Most && Bodies >= Most; --Index)
	{
		FResident& One = Residents[Near[Index].Index];
		if (One.Body.IsValid() && (Told >= 0 || !IsSeen(WhereIs(One), OutdoorRange)))
		{
			TakeBody(One);
			--Bodies;
		}
	}
	// One at a time: each has a face and clothes to put on.
	for (int32 Index = 0; Index < Near.Num() && Index < Most && Bodies < Most; ++Index)
	{
		FResident& One = Residents[Near[Index].Index];
		if (One.Body.IsValid())
		{
			continue;
		}
		bool bArrived = false;
		for (const FOnlooker& Player : Onlookers)
		{
			bArrived = bArrived || (Now - Player.ArrivedAt < 8.0 && FVector::Dist(Player.Eyes, WhereIs(One)) < OutdoorRange);
		}
		if ((bArrived || !IsSeen(WhereIs(One), AppearRange)) && GiveBody(One))
		{
			break;
		}
	}
}

bool UVaesenResidentSubsystem::GiveBody(FResident& One)
{
	UWorld* const World = GetWorld();
	const AGameModeBase* const GameMode = World->GetAuthGameMode();
	if (!GameMode || !GameMode->DefaultPawnClass)
	{
		return false;
	}
	FVector Ahead;
	FVector Where = WhereIs(One, &Ahead);
	const FRotator Facing(0.0, (Ahead - Where).Rotation().Yaw, 0.0);
	FHitResult Ground;
	if (!World->LineTraceSingleByObjectType(Ground, Where + FVector(0.0, 0.0, 120.0), Where - FVector(0.0, 0.0, 250.0), FCollisionObjectQueryParams(ECC_WorldStatic), FCollisionQueryParams(SCENE_QUERY_STAT(VaesenResidentGround), true)))
	{
		// This part of the town is not here yet.
		return false;
	}
	Where = Ground.ImpactPoint + FVector(0.0, 0.0, 98.0);

	FActorSpawnParameters Params;
	Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
	Params.bDeferConstruction = true;
	const FTransform At(Facing, Where);
	AVaesenBaseCharacter* const Body = Cast<AVaesenBaseCharacter>(World->SpawnActor(GameMode->DefaultPawnClass, &At, Params));
	if (!Body)
	{
		return false;
	}
	Body->SetBystander(true);
	Body->SetNpcId(One.Id);
	Body->FinishSpawning(At);
	Body->SpawnDefaultController();
	if (AVaesenPlayerCharacter* const Dressed = Cast<AVaesenPlayerCharacter>(Body))
	{
		Dressed->ApplyGeneratedAppearance(One.Seed);
	}
	// People who live here know how to get past each other: in a doorway they would otherwise stand for ever.
	const auto PassEachOther = [Body](const FResident& Other)
	{
		if (AVaesenBaseCharacter* const Them = Other.Body.Get())
		{
			Body->MoveIgnoreActorAdd(Them);
			Them->MoveIgnoreActorAdd(Body);
		}
	};
	Algo::ForEach(Residents, PassEachOther);
	if (Test)
	{
		Algo::ForEach(Test->Walkers, PassEachOther);
	}

	One.Body = Body;
	One.Before = Where;
	One.StuckFor = 0.0f;
	One.Nearest = MAX_dbl;
	One.LooksAt = nullptr;
	One.Next = One.bThere ? 0 : FMath::Clamp(Algo::UpperBound(One.At, One.Along), 0, One.Points.Num() - 1);
	return true;
}

void UVaesenResidentSubsystem::TakeBody(FResident& One)
{
	if (AVaesenBaseCharacter* const Body = One.Body.Get())
	{
		if (UVaesenNpcSubsystem* const Npcs = GetWorld()->GetSubsystem<UVaesenNpcSubsystem>())
		{
			Npcs->AttendTo(One.Id, nullptr);
		}
		AController* const Controller = Body->GetController();
		Body->Destroy();
		if (Controller)
		{
			Controller->Destroy();
		}
	}
	One.Body = nullptr;
	One.LooksAt = nullptr;
}

void UVaesenResidentSubsystem::Walk(FResident& One, AVaesenBaseCharacter& Body, float DeltaTime)
{
	const FVector Here = Body.GetActorLocation();
	const FStay* const Stay = GetStay(One);
	// Whoever stands at their spot needs no working out of where they go next.
	UCharacterMovementComponent* const Movement = Body.GetCharacterMovement();
	const bool bRests = One.bThere && Movement->IsMovingOnGround() && Body.GetVelocity().IsNearlyZero(1.0);
	if (Movement->IsComponentTickEnabled() == bRests)
	{
		Movement->SetComponentTickEnabled(!bRests);
	}
	if (One.bThere)
	{
		if (Stay && !One.LooksAt.IsValid() && Body.GetVelocity().Size2D() < 5.0 && FMath::Abs(FMath::FindDeltaAngleDegrees((float)Body.GetActorRotation().Yaw, Stay->Yaw)) > 3.0f)
		{
			// Turned at once; what is seen of it steps round (UVaesenNpcAnimInstance).
			Body.SetActorRotation(FRotator(0.0, Stay->Yaw, 0.0));
		}
		return;
	}

	// Past every point they have come to, or gone by.
	while (One.Next < One.Points.Num())
	{
		const FVector To = One.Points[One.Next] - Here;
		const bool bLast = One.Next == One.Points.Num() - 1;
		const double Left = To.Size2D();
		const bool bNarrow = Indoors[One.Path[One.Next]];
		bool bBy = Left < (bLast ? 12.0 : bNarrow ? 25.0 : 60.0);
		if (!bBy && !bLast && One.Next > 0 && Left < (bNarrow ? 40.0 : 250.0))
		{
			const FVector Leg = One.Points[One.Next] - One.Points[One.Next - 1];
			bBy = FVector::DotProduct(To, FVector(Leg.X, Leg.Y, 0.0)) < 0.0;
		}
		if (!bBy)
		{
			break;
		}
		++One.Next;
		One.Nearest = MAX_dbl;
		One.StuckFor = 0.0f;
	}
	if (One.Next >= One.Points.Num())
	{
		One.Next = One.Points.Num() - 1;
		One.Along = One.At.Last();
		One.bThere = true;
		++Walked;
		return;
	}

	const FVector To = (One.Points[One.Next] - Here) * FVector(1.0, 1.0, 0.0);
	const double Left = To.Size();
	One.Along = FMath::Max(0.0, One.At[One.Next] - Left);

	// Not getting anywhere: past a player who stands in the way after a while, over anything else to the next point.
	if (Left < One.Nearest - 5.0)
	{
		One.Nearest = Left;
		One.StuckFor = 0.0f;
	}
	else
	{
		One.StuckFor += DeltaTime;
	}
	const bool bFallen = Here.Z < One.Points[One.Next].Z - 1500.0;
	if (One.StuckFor > 2.0f || bFallen)
	{
		bool bPlayer = false;
		for (const FOnlooker& Player : Onlookers)
		{
			if (Player.Pawn.IsValid() && FVector::Dist2D(Player.Pawn->GetActorLocation(), Here) < 150.0)
			{
				bPlayer = true;
				if (One.StuckFor > 5.0f)
				{
					Body.MoveIgnoreActorAdd(Player.Pawn.Get());
				}
			}
		}
		if (bFallen || One.StuckFor > (bPlayer ? 9.0f : 3.0f))
		{
			const FVector Point = One.Points[One.Next];
			const FHouse* House = nullptr;
			for (const FHouse& Each : Houses)
			{
				House = !House || FVector::DistSquared(Each.Door, Point) < FVector::DistSquared(House->Door, Point) ? &Each : House;
			}
			const FString Where = FString::Printf(TEXT("%s, node %d at %.0f %.0f %.0f"), House ? *House->Id : TEXT(""), One.Path[One.Next], Point.X, Point.Y, Point.Z);
			++Helped.FindOrAdd(Where);
			UE_LOG(LogVaesenResidents, Log, TEXT("%s was helped on near %s; stood at %s"), *One.Name, *Where, *Here.ToCompactString());
			FHitResult Ground;
			const FVector Floor = GetWorld()->LineTraceSingleByObjectType(Ground, Point + FVector(0.0, 0.0, 120.0), Point - FVector(0.0, 0.0, 250.0), FCollisionObjectQueryParams(ECC_WorldStatic)) ? Ground.ImpactPoint : Point;
			Body.TeleportTo(Floor + FVector(0.0, 0.0, 98.0), Body.GetActorRotation(), false, true);
			One.StuckFor = 0.0f;
			One.Nearest = MAX_dbl;
			return;
		}
	}

#if !UE_BUILD_SHIPPING
	if (CVarVaesenResidentsBlind.GetValueOnGameThread() != 1)
#endif
	{
		UseDoors(One, Body);
	}

	// Slower for the last bit, so as not to overshoot; whoever is spoken to on their way does not stop.
	const bool bLast = One.Next == One.Points.Num() - 1;

	// Moved as often as they are animated (AVaesenPlayerCharacter::TendBystander): every frame near a player, less far off.
	// Never on the last bit or indoors, where a longer step would carry them past a point.
	double Nearest = MAX_dbl;
	for (const FOnlooker& Player : Onlookers)
	{
		if (Player.Pawn.IsValid())
		{
			Nearest = FMath::Min(Nearest, FVector::Dist2D(Player.Pawn->GetActorLocation(), Here));
		}
	}
	const float Interval = bLast || Indoors[One.Path[One.Next]] || Nearest < 1500.0 ? 0.0f : Nearest < 3000.0 ? 1.0f / 30.0f : 1.0f / 15.0f;
	if (Movement->GetComponentTickInterval() != Interval)
	{
		Movement->SetComponentTickInterval(Interval);
	}
	Body.AddMovementInput(To / FMath::Max(Left, 1.0), bLast ? FMath::Clamp((float)Left / 80.0f, 0.25f, 1.0f) : 1.0f);
}

void UVaesenResidentSubsystem::UseDoors(const FResident& One, AVaesenBaseCharacter& Body)
{
	const double Now = GetWorld()->GetTimeSeconds();
	for (int32 Index = FMath::Max(0, One.Next - 3); Index < FMath::Min(One.Path.Num(), One.Next + 4); ++Index)
	{
		const int32* const Found = HouseByOutside.Find(One.Path[Index]);
		if (!Found || !((Index > 0 && Indoors[One.Path[Index - 1]]) || (Index + 1 < One.Path.Num() && Indoors[One.Path[Index + 1]])))
		{
			continue;
		}
		FHouse& House = Houses[*Found];
		if (FVector::Dist2D(House.Door, Body.GetActorLocation()) > 260.0)
		{
			continue;
		}
		if (!House.Actor.IsValid())
		{
			double Nearest = FMath::Square(250.0);
			for (TActorIterator<AVaesenDoor> It(GetWorld()); It; ++It)
			{
				const double Distance = FVector::DistSquared(It->GetActorLocation(), House.Door);
				if (Distance < Nearest)
				{
					Nearest = Distance;
					House.Actor = *It;
				}
			}
		}
		AVaesenDoor* const Door = House.Actor.Get();
		if (!Door)
		{
			continue;
		}
		House.LastUsed = Now;
		Body.MoveIgnoreActorAdd(Door);
		if (!Door->IsOpen())
		{
			House.bRelock = House.bRelock || Door->IsLocked();
			House.bOpened = true;
			Door->SetLocked(false);
			Door->SetOpen(true);
		}
	}
}

void UVaesenResidentSubsystem::ShutDoors()
{
	const double Now = GetWorld()->GetTimeSeconds();
	for (FHouse& House : Houses)
	{
		AVaesenDoor* const Door = House.bOpened ? House.Actor.Get() : nullptr;
		if (!House.bOpened || (Door && Now - House.LastUsed < 0.8))
		{
			continue;
		}
		// Not on somebody who stands in it.
		bool bInTheWay = false;
		for (const FOnlooker& Player : Onlookers)
		{
			bInTheWay = bInTheWay || (Player.Pawn.IsValid() && FVector::Dist2D(Player.Pawn->GetActorLocation(), House.Door) < 130.0);
		}
		if (Door && bInTheWay)
		{
			continue;
		}
		if (Door)
		{
			Door->SetOpen(false);
			Door->SetLocked(House.bRelock);
		}
		House.bOpened = false;
		House.bRelock = false;
	}
}

void UVaesenResidentSubsystem::LookAbout(FResident& One, AVaesenBaseCharacter& Body)
{
	UVaesenNpcSubsystem* const Npcs = GetWorld()->GetSubsystem<UVaesenNpcSubsystem>();
	const double Now = GetWorld()->GetTimeSeconds();
	APawn* Close = nullptr;
	bool bLookedAt = false;
	double Nearest = One.LooksAt.IsValid() ? 450.0 : 320.0;
	for (const FOnlooker& Player : Onlookers)
	{
		const FVector To = Body.GetActorLocation() - Player.Eyes;
		if (Player.Pawn.IsValid() && To.Size() < Nearest)
		{
			Nearest = To.Size();
			Close = Player.Pawn.Get();
			bLookedAt = FVector::DotProduct(To.GetSafeNormal2D(), Player.Looks.GetSafeNormal2D()) > 0.94;
		}
	}
	// A look at whoever comes close, and back to what one was doing; longer at somebody who looks back.
	if (One.LooksAt.IsValid())
	{
		One.LookUntil = bLookedAt ? FMath::Max(One.LookUntil, Now + 1.5) : One.LookUntil;
		if (!Close || Now > One.LookUntil)
		{
			One.LooksAt = nullptr;
			One.LookUntil = Now + FMath::FRandRange(8.0, 20.0);
			Npcs->AttendTo(One.Id, nullptr);
		}
	}
	else if (Close && (Now > One.LookUntil || (bLookedAt && Nearest < 220.0)))
	{
		One.LooksAt = Close;
		One.LookUntil = Now + FMath::FRandRange(2.5, 6.0);
		Npcs->AttendTo(One.Id, Close);
	}
}

void UVaesenResidentSubsystem::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	const AVaesenWorldTime* const Clock = Residents.IsEmpty() ? nullptr : AVaesenWorldTime::Get(GetWorld());
	if (!Clock)
	{
		return;
	}
	if (Test)
	{
		RunTest(DeltaTime);
		return;
	}

	const double Minute = Clock->GetMinute();
	const int32 Weekday = FindWeekday();
	const double Passed = Minute - LastMinute;
	const bool bNewDay = Weekday == (LastWeekday + 1) % 7 && Passed < -VaesenResidents::DayMinutes + 5.0;
	if (LastMinute < 0.0 || (!bNewDay && (Weekday != LastWeekday || Passed > 2.0 || Passed < -0.5)))
	{
		PutEverybody(Weekday, Minute);
	}
	LastMinute = Minute;
	LastWeekday = Weekday;

	for (FResident& One : Residents)
	{
		Advance(One, Weekday, Minute, DeltaTime);
		if (AVaesenBaseCharacter* const Body = One.Body.Get())
		{
			Walk(One, *Body, DeltaTime);
		}
	}
	++Frames;
	FramesTime += FApp::GetDeltaTime();
	FrameLongest = FMath::Max(FrameLongest, FApp::GetDeltaTime());
	UntilChoice -= DeltaTime;
	if (UntilChoice <= 0.0f)
	{
		UntilChoice = 0.2f;
		LookForPlayers();
		ChooseBodies();
		ShutDoors();
		for (FResident& One : Residents)
		{
			if (AVaesenBaseCharacter* const Body = One.Body.Get())
			{
				LookAbout(One, *Body);
			}
		}
	}
}

void UVaesenResidentSubsystem::Describe(const FString& Filter, FOutputDevice& Out) const
{
	int32 Bodies = 0, OnTheWay = 0;
	for (const FResident& One : Residents)
	{
		const FStay* const Stay = GetStay(One);
		Bodies += One.Body.IsValid() ? 1 : 0;
		OnTheWay += One.bThere ? 0 : 1;
		const FVector Where = One.Body.IsValid() ? One.Body->GetActorLocation() : WhereIs(One);
		const FString Line = FString::Printf(TEXT("%s %s, %s, lives at %s: %s %s (%s)%s at %s"), *One.Id, *One.Name, *One.Role, *One.Home,
			One.bThere ? TEXT("is at") : TEXT("is on the way to"), Stay ? *Stay->Spot : TEXT("?"), Stay ? *Stay->Activity : TEXT("?"), One.Body.IsValid() ? TEXT(", in the body") : TEXT(""), *Where.ToCompactString());
		if (!Filter.IsEmpty() && Line.Contains(Filter))
		{
			Out.Logf(TEXT("%s"), *Line);
		}
	}
	Out.Logf(TEXT("%d residents: %d on their way, %d with a body. %d journeys walked to their end."), Residents.Num(), OnTheWay, Bodies, Walked);
	Out.Logf(TEXT("  %d frames since last told: %.1f ms each, the longest %.1f"), Frames, 1000.0 * FramesTime / FMath::Max(Frames, 1), 1000.0 * FrameLongest);
	Frames = 0;
	FramesTime = FrameLongest = 0.0;
	for (const FOnlooker& Player : Onlookers)
	{
		int32 Near = 0, Seen = 0;
		for (const FResident& One : Residents)
		{
			const bool bNear = FVector::Dist(Player.Eyes, WhereIs(One)) < OutdoorRange;
			Near += bNear ? 1 : 0;
			Seen += bNear && IsSeen(WhereIs(One), OutdoorRange) ? 1 : 0;
		}
		Out.Logf(TEXT("  a player looks from %s: %d within range, %d of them in sight"), *Player.Eyes.ToCompactString(), Near, Seen);
	}
	for (const TPair<FString, int32>& Each : Helped)
	{
		Out.Logf(TEXT("  helped on %d times near %s"), Each.Value, *Each.Key);
	}
}

// ---------------------------------------------------------------- the test

void UVaesenResidentSubsystem::TestDoors(const FString& Filter, int32 Part, int32 Parts, bool bQuit)
{
	if (Residents.IsEmpty())
	{
		UE_LOG(LogVaesenResidents, Error, TEXT("TEST FAILED: nobody lives here"));
		return;
	}
	for (FResident& One : Residents)
	{
		TakeBody(One);
	}
	Test = MakeUnique<FTest>();
	for (int32 Index = 0; Index < Houses.Num(); ++Index)
	{
		if ((Filter.IsEmpty() || Houses[Index].Id.Contains(Filter)) && Index % FMath::Max(1, Parts) == Part)
		{
			Test->Houses.Add(Index);
		}
	}
	Test->bQuit = bQuit;
	Helped.Reset();
	Walked = 0;
}

void UVaesenResidentSubsystem::Watch(float Minutes, bool bQuit)
{
	FTimerManager& Timers = GetWorld()->GetTimerManager();
	Timers.SetTimer(WatchTimer, FTimerDelegate::CreateWeakLambda(this, [this, Minutes, bQuit]
	{
		const APlayerController* const Player = GetWorld()->GetFirstPlayerController();
		ACharacter* const Pawn = Player ? Cast<ACharacter>(Player->GetPawn()) : nullptr;
		const TPair<int32, float>* const Middle = Spots.Find(TEXT("square/12"));
		if (!Pawn || !Middle)
		{
			return;
		}
		Pawn->TeleportTo(Nodes[Middle->Key] + FVector(0.0, 0.0, 100.0), FRotator::ZeroRotator, false, true);
		GetWorld()->GetTimerManager().SetTimer(WatchTimer, FTimerDelegate::CreateWeakLambda(this, [this, bQuit]
		{
			Describe(TEXT("in the body"), *GLog);
			if (bQuit)
			{
				FPlatformMisc::RequestExit(false);
			}
		}), Minutes * 60.0f, false);
	}), 1.0f, true);
}

void UVaesenResidentSubsystem::RunTest(float DeltaTime)
{
	FTest& Run = *Test;
	APlayerController* const Player = GetWorld()->GetFirstPlayerController();
	ACharacter* const Pawn = Player ? Cast<ACharacter>(Player->GetPawn()) : nullptr;
	if (!Pawn)
	{
		return;
	}
	const auto Finish = [&]
	{
		for (FResident& One : Run.Walkers)
		{
			if (!One.bThere)
			{
				++Run.Failed;
				UE_LOG(LogVaesenResidents, Error, TEXT("TEST %s: never got to %s"), *Houses[Run.Houses[Run.House]].Id, *One.Role);
			}
			TakeBody(One);
		}
		Run.Walkers.Reset();
	};
	Run.Clock += DeltaTime;
	bool bDone = Run.bPlaced;
	for (FResident& One : Run.Walkers)
	{
		if (AVaesenBaseCharacter* const Body = One.Body.Get())
		{
			Walk(One, *Body, DeltaTime);
		}
		bDone = bDone && One.bThere;
	}
	LookForPlayers();
	ShutDoors();
	if (Run.House == INDEX_NONE || bDone || Run.Clock > 90.0f)
	{
		if (Run.House != INDEX_NONE)
		{
			if (!Run.bPlaced)
			{
				++Run.Failed;
				UE_LOG(LogVaesenResidents, Error, TEXT("TEST %s: no ground outside it"), *Houses[Run.Houses[Run.House]].Id);
			}
			UE_LOG(LogVaesenResidents, Display, TEXT("TEST %s: %d rooms in %.0f s"), *Houses[Run.Houses[Run.House]].Id, Run.Walkers.Num(), Run.Clock);
		}
		Finish();
		if (++Run.House >= Run.Houses.Num())
		{
			int32 Times = 0;
			for (const TPair<FString, int32>& Each : Helped)
			{
				Times += Each.Value;
				UE_LOG(LogVaesenResidents, Display, TEXT("TEST helped on %d times near %s"), Each.Value, *Each.Key);
			}
			UE_LOG(LogVaesenResidents, Display, TEXT("TEST DONE: %d places, %d rooms walked to, %d failed, helped on %d times"), Run.Houses.Num(), Run.Rooms, Run.Failed, Times);
			if (Run.bQuit)
			{
				FPlatformMisc::RequestExit(false);
			}
			Test.Reset();
			LastMinute = -1.0;
			return;
		}
		Run.Clock = 0.0f;
		Run.bPlaced = false;
		// The player hangs above the door, so that the town is there and nobody bumps into them.
		Pawn->GetCharacterMovement()->DisableMovement();
		Pawn->SetActorEnableCollision(false);
		Pawn->TeleportTo(Houses[Run.Houses[Run.House]].Door + FVector(0.0, 0.0, 2500.0), FRotator::ZeroRotator, false, true);
		return;
	}
	if (!Run.bPlaced && Run.Clock > 1.0f)
	{
		const FHouse& House = Houses[Run.Houses[Run.House]];
		// One to each room: the rooms are the spots' names up to the thing in it.
		TMap<FString, TPair<FString, int32>> Rooms;
		for (const TPair<FString, TPair<int32, float>>& Spot : Spots)
		{
			FString Place, Name;
			if (Spot.Key.Split(TEXT("/"), &Place, &Name) && Place == House.Id)
			{
				int32 Dash = INDEX_NONE;
				Name.FindLastChar(TEXT('-'), Dash);
				Rooms.FindOrAdd(Name.Left(Dash), { Name, Spot.Value.Key });
			}
		}
		int32 Index = 0;
		for (const TPair<FString, TPair<FString, int32>>& Room : Rooms)
		{
			FResident& One = Run.Walkers.AddDefaulted_GetRef();
			One.Id = FString::Printf(TEXT("test-%d"), Index++);
			One.Name = One.Id;
			One.Role = Room.Value.Key;
			One.Seed = Index;
			One.Days = { { FStay{ 0, Room.Value.Value } } };
			One.Day = One.Stay = 0;
			if (!SetOff(One, House.Outside, Room.Value.Value) || !GiveBody(One))
			{
				if (Run.Clock < 60.0f)
				{
					// The ground is not here yet.
					for (FResident& Each : Run.Walkers)
					{
						TakeBody(Each);
					}
					Run.Walkers.Reset();
					return;
				}
			}
		}
		Run.Rooms += Run.Walkers.Num();
		Run.bPlaced = true;
	}
}
