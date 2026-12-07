#include "Npc/VaesenNpcBehaviourSubsystem.h"

#include "AIController.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Core/VaesenSettings.h"
#include "Dom/JsonObject.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "GenericPlatform/GenericPlatformHttp.h"
#include "HAL/IConsoleManager.h"
#include "HttpModule.h"
#include "Interfaces/IHttpResponse.h"
#include "Npc/VaesenNpcSubsystem.h"
#include "Player/VaesenPlayerController.h"
#include "Player/VaesenPlayerState.h"
#include "Serialization/JsonWriter.h"
#include "World/VaesenWorldTime.h"
#include "Serialization/JsonReader.h"
#include "Serialization/JsonSerializer.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpcBehaviour, Log, All);

// "Vaesen.Npc.Schedule" in the server's console: what time it is in the world, and where everyone is bound and why.
static FAutoConsoleCommandWithWorld GVaesenNpcScheduleCommand(
	TEXT("Vaesen.Npc.Schedule"),
	TEXT("Logs the in-world time and each NPC's current task (server)."),
	FConsoleCommandWithWorldDelegate::CreateLambda([](UWorld* World)
	{
		if (const UVaesenNpcBehaviourSubsystem* const Behaviour = World ? World->GetSubsystem<UVaesenNpcBehaviourSubsystem>() : nullptr)
		{
			for (const FString& Line : Behaviour->Describe())
			{
				UE_LOG(LogVaesenNpcBehaviour, Display, TEXT("%s"), *Line);
			}
		}
	}));

namespace
{
	const TCHAR* const BehaviourWeekdays[] = { TEXT("monday"), TEXT("tuesday"), TEXT("wednesday"), TEXT("thursday"), TEXT("friday"), TEXT("saturday"), TEXT("sunday") };
	constexpr double BehaviourDayMinutes = 24.0 * 60.0;

	TSharedPtr<FJsonObject> BehaviourResultOf(const FHttpResponsePtr& Response)
	{
		TSharedPtr<FJsonObject> Json;
		const TSharedRef<TJsonReader<>> Reader = TJsonReaderFactory<>::Create(Response->GetContentAsString());
		if (!FJsonSerializer::Deserialize(Reader, Json) || !Json.IsValid())
		{
			return nullptr;
		}

		const TSharedPtr<FJsonObject>* Result = nullptr;
		return Json->TryGetObjectField(TEXT("result"), Result) ? *Result : nullptr;
	}
}

bool UVaesenNpcBehaviourSubsystem::DoesSupportWorldType(const EWorldType::Type WorldType) const
{
	return WorldType == EWorldType::Game || WorldType == EWorldType::PIE;
}

bool UVaesenNpcBehaviourSubsystem::IsServer() const
{
	const UWorld* const World = GetWorld();
	return World && World->GetNetMode() != NM_Client;
}

const FVaesenNpcCase* UVaesenNpcBehaviourSubsystem::FindCase() const
{
	const FString MapName = GetWorld()->GetOutermost()->GetName();
	return Cases.FindByPredicate([&MapName](const FVaesenNpcCase& Case)
	{
		return !Case.Map.IsEmpty() && MapName.Contains(Case.Map) && !Case.SocietyId.IsEmpty() && !Case.MysteryId.IsEmpty();
	});
}

FString UVaesenNpcBehaviourSubsystem::SocietyOf(const FVaesenNpcCase& Case) const
{
	const UVaesenNpcSubsystem* const Npcs = GetWorld()->GetSubsystem<UVaesenNpcSubsystem>();
	const FString Guild = Npcs ? Npcs->GetGuildId() : FString();
	return Guild.IsEmpty() ? Case.SocietyId : Guild;
}

FString UVaesenNpcBehaviourSubsystem::CaseUrl(const FVaesenNpcCase& Case, const TCHAR* What) const
{
	return FString::Printf(TEXT("%s/api/behaviour/%s/cases/%s/%s"), *UVaesenSettings::Get()->GetApiBaseUrl(),
		*FGenericPlatformHttp::UrlEncode(SocietyOf(Case)), *FGenericPlatformHttp::UrlEncode(Case.MysteryId), What);
}

void UVaesenNpcBehaviourSubsystem::OnWorldBeginPlay(UWorld& InWorld)
{
	Super::OnWorldBeginPlay(InWorld);
	if (IsServer() && FindCase())
	{
		FetchCase();
	}
}

void UVaesenNpcBehaviourSubsystem::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	if (!IsServer() || !FindCase())
	{
		return;
	}

	// Until the API has answered with the schedules, ask again now and then: it may start after the server.
	if (People.IsEmpty())
	{
		TimeUntilCase -= DeltaTime;
		if (TimeUntilCase <= 0.0f && !bCaseInFlight)
		{
			TimeUntilCase = 10.0f;
			FetchCase();
		}
		return;
	}

	Walk(DeltaTime);

	TimeUntilClock -= DeltaTime;
	if (TimeUntilClock <= 0.0f && !bClockInFlight)
	{
		TimeUntilClock = ClockInterval;
		FetchClock();
	}

	TimeUntilBeats -= DeltaTime;
	if (TimeUntilBeats <= 0.0f && bHaveClock && !bBeatsInFlight)
	{
		TimeUntilBeats = BeatInterval;
		AskForBeats();
	}

	TimeUntilThink -= DeltaTime;
	if (TimeUntilThink <= 0.0f && bHaveClock)
	{
		TimeUntilThink = ThinkInterval;
		Think();
	}
}

void UVaesenNpcBehaviourSubsystem::FetchCase()
{
	const FVaesenNpcCase* const Case = FindCase();
	if (!Case)
	{
		return;
	}

	bCaseInFlight = true;
	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(FString::Printf(TEXT("%s/api/behaviour/%s/cases/%s"), *UVaesenSettings::Get()->GetApiBaseUrl(),
		*FGenericPlatformHttp::UrlEncode(SocietyOf(*Case)), *FGenericPlatformHttp::UrlEncode(Case->MysteryId)));
	Request->SetVerb(TEXT("GET"));
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		bCaseInFlight = false;
		const TSharedPtr<FJsonObject> Result = bConnected && Response.IsValid() && EHttpResponseCodes::IsOk(Response->GetResponseCode()) ? BehaviourResultOf(Response) : nullptr;
		if (!Result.IsValid())
		{
			UE_LOG(LogVaesenNpcBehaviour, Warning, TEXT("No schedules from the API yet (%d); asking again."), Response.IsValid() ? Response->GetResponseCode() : 0);
			return;
		}

		People.Reset();
		const TArray<TSharedPtr<FJsonValue>>* Listed = nullptr;
		if (Result->TryGetArrayField(TEXT("people"), Listed))
		{
			for (const TSharedPtr<FJsonValue>& Value : *Listed)
			{
				const TSharedPtr<FJsonObject> Person = Value->AsObject();
				const TSharedPtr<FJsonObject>* Days = nullptr;
				if (!Person.IsValid() || !Person->TryGetObjectField(TEXT("days"), Days))
				{
					continue;
				}

				FPerson& Added = People.Add(Person->GetStringField(TEXT("characterId")));
				for (const auto& Day : (*Days)->Values)
				{
					TArray<FStretch>& Stretches = Added.Days.Add(FString(Day.Key));
					for (const TSharedPtr<FJsonValue>& Item : Day.Value->AsArray())
					{
						const TSharedPtr<FJsonObject> Json = Item->AsObject();
						FStretch& Stretch = Stretches.AddDefaulted_GetRef();
						Stretch.From = Json->GetIntegerField(TEXT("from"));
						Stretch.To = Json->GetIntegerField(TEXT("to"));
						Stretch.Activity = Json->GetStringField(TEXT("activity"));
						Stretch.PlaceId = Json->GetStringField(TEXT("placeId"));
						PlaceIds.Add(Stretch.PlaceId);
						Json->TryGetStringField(TEXT("affordanceId"), Stretch.AffordanceId);
						Json->TryGetBoolField(TEXT("commitment"), Stretch.bCommitment);
					}
				}
			}
		}

		Clues.Reset();
		const TArray<TSharedPtr<FJsonValue>>* Found = nullptr;
		if (Result->TryGetArrayField(TEXT("clues"), Found))
		{
			for (const TSharedPtr<FJsonValue>& Value : *Found)
			{
				const TSharedPtr<FJsonObject> Json = Value->AsObject();
				FClue& Clue = Clues.AddDefaulted_GetRef();
				Clue.ChannelId = Json->GetStringField(TEXT("channelId"));
				Clue.PlaceId = Json->GetStringField(TEXT("placeId"));
				PlaceIds.Add(Clue.PlaceId);
				Json->TryGetStringField(TEXT("affordanceId"), Clue.AffordanceId);
				Json->TryGetStringArrayField(TEXT("rolls"), Clue.Rolls);
			}
		}

		Result->TryGetNumberField(TEXT("tension"), Tension);

		const TSharedPtr<FJsonObject>* Clock = nullptr;
		if (Result->TryGetObjectField(TEXT("clock"), Clock))
		{
			TakeClock(*Clock);
		}

		bPlaceEveryone = true;
		UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("Schedules for %d people and %d clues to find from the API."), People.Num(), Clues.Num());
	});
	Request->ProcessRequest();
}

void UVaesenNpcBehaviourSubsystem::FetchClock()
{
	const FVaesenNpcCase* const Case = FindCase();
	if (!Case)
	{
		return;
	}

	bClockInFlight = true;
	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(FString::Printf(TEXT("%s/api/behaviour/%s/clock?mysteryId=%s"), *UVaesenSettings::Get()->GetApiBaseUrl(),
		*FGenericPlatformHttp::UrlEncode(SocietyOf(*Case)), *FGenericPlatformHttp::UrlEncode(Case->MysteryId)));
	Request->SetVerb(TEXT("GET"));
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		bClockInFlight = false;
		if (bConnected && Response.IsValid() && EHttpResponseCodes::IsOk(Response->GetResponseCode()))
		{
			TakeClock(BehaviourResultOf(Response));
		}
		// Unreachable: the clock is carried forward at its last rate until the API answers again.
	});
	Request->ProcessRequest();
}

void UVaesenNpcBehaviourSubsystem::TakeClock(const TSharedPtr<FJsonObject>& Clock)
{
	if (!Clock.IsValid())
	{
		return;
	}

	ClockMinute = Clock->GetNumberField(TEXT("minute"));
	ClockRate = Clock->GetNumberField(TEXT("rate"));
	bRunning = Clock->GetStringField(TEXT("mode")) == TEXT("running");
	const FString Weekday = Clock->GetStringField(TEXT("weekday"));
	ClockWeekday = 0;
	for (int32 Index = 0; Index < UE_ARRAY_COUNT(BehaviourWeekdays); ++Index)
	{
		if (Weekday == BehaviourWeekdays[Index])
		{
			ClockWeekday = Index;
		}
	}

	const int32 Skips = Clock->GetIntegerField(TEXT("skips"));
	if (ClockSkips >= 0 && Skips != ClockSkips)
	{
		// Time was skipped: nobody walks through the gap.
		bPlaceEveryone = true;
	}

	ClockSkips = Skips;
	ClockTakenAt = GetWorld()->GetTimeSeconds();
	bHaveClock = true;

	// What every client sees of it: the time of day, which turns the sun.
	AVaesenWorldTime* Time = AVaesenWorldTime::Get(GetWorld());
	Time = Time ? Time : GetWorld()->SpawnActor<AVaesenWorldTime>();
	if (Time)
	{
		Time->SetTime(ClockMinute, ClockRate, bRunning);
	}
}

bool UVaesenNpcBehaviourSubsystem::GetClock(double& OutMinute, FString& OutWeekday) const
{
	if (!bHaveClock)
	{
		return false;
	}

	double Minute = ClockMinute + (bRunning ? (GetWorld()->GetTimeSeconds() - ClockTakenAt) * ClockRate : 0.0);
	int32 Weekday = ClockWeekday;
	while (Minute >= BehaviourDayMinutes)
	{
		Minute -= BehaviourDayMinutes;
		Weekday = (Weekday + 1) % UE_ARRAY_COUNT(BehaviourWeekdays);
	}

	OutMinute = Minute;
	OutWeekday = BehaviourWeekdays[Weekday];
	return true;
}

const UVaesenNpcBehaviourSubsystem::FStretch* UVaesenNpcBehaviourSubsystem::FindStretch(const FString& NpcId, double Minute, const FString& Weekday) const
{
	const FPerson* Person = People.Find(TEXT("npc-") + NpcId);
	Person = Person ? Person : People.Find(NpcId);
	const TArray<FStretch>* const Day = Person ? Person->Days.Find(Weekday) : nullptr;
	if (!Day)
	{
		return nullptr;
	}

	return Day->FindByPredicate([Minute](const FStretch& Stretch) { return Minute >= Stretch.From && Minute < Stretch.To; });
}

void UVaesenNpcBehaviourSubsystem::ReadMap()
{
	bMapRead = true;
	Markers.Reset();
	Nodes.Reset();
	Links.Reset();
	for (TActorIterator<AActor> It(GetWorld()); It; ++It)
	{
		FName Place, Way, At;
		TArray<FName> To;
		for (const FName& Tag : It->Tags)
		{
			const FString Text = Tag.ToString();
			if (Text.StartsWith(TEXT("place:")))
			{
				Place = Tag;
			}
			else if (Text.StartsWith(TEXT("way:")))
			{
				Way = FName(*Text.RightChop(4));
			}
			else if (Text.StartsWith(TEXT("to:")))
			{
				To.Add(FName(*Text.RightChop(3)));
			}
			else if (Text.StartsWith(TEXT("at:")))
			{
				At = FName(*Text.RightChop(3));
			}
		}

		if (!Way.IsNone())
		{
			Nodes.Add(Way, It->GetActorLocation());
			Links.Add(Way, To);
		}

		if (!Place.IsNone())
		{
			FMarker& Marker = Markers.Add(Place);
			Marker.Location = It->GetActorLocation();
			Marker.Yaw = It->GetActorRotation().Yaw;
			Marker.Node = At;
		}
	}

	UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("The map has %d places and %d waypoints."), Markers.Num(), Nodes.Num());
}

FName UVaesenNpcBehaviourSubsystem::NearestNode(const FVector& Location) const
{
	FName Best;
	double BestDistance = TNumericLimits<double>::Max();
	for (const TPair<FName, FVector>& Node : Nodes)
	{
		const double Distance = FVector::DistSquared2D(Node.Value, Location);
		if (Distance < BestDistance)
		{
			BestDistance = Distance;
			Best = Node.Key;
		}
	}

	return Best;
}

TArray<FVector> UVaesenNpcBehaviourSubsystem::FindWay(FName From, FName To) const
{
	// The shortest way over the waypoints (Dijkstra; a village has a few dozen of them).
	TArray<FVector> Way;
	if (!Nodes.Contains(From) || !Nodes.Contains(To))
	{
		return Way;
	}

	TMap<FName, double> Cost;
	TMap<FName, FName> Before;
	TSet<FName> Done;
	Cost.Add(From, 0.0);
	while (true)
	{
		FName Current;
		double CurrentCost = TNumericLimits<double>::Max();
		for (const TPair<FName, double>& Known : Cost)
		{
			if (!Done.Contains(Known.Key) && Known.Value < CurrentCost)
			{
				Current = Known.Key;
				CurrentCost = Known.Value;
			}
		}

		if (Current.IsNone() || Current == To)
		{
			break;
		}

		Done.Add(Current);
		for (const FName& Next : Links.FindRef(Current))
		{
			if (const FVector* const At = Nodes.Find(Next))
			{
				const double Through = CurrentCost + FVector::Dist2D(Nodes[Current], *At);
				if (!Cost.Contains(Next) || Through < Cost[Next])
				{
					Cost.Add(Next, Through);
					Before.Add(Next, Current);
				}
			}
		}
	}

	if (From != To && !Before.Contains(To))
	{
		return Way;
	}

	for (FName Step = To; ; Step = Before[Step])
	{
		Way.Insert(Nodes[Step], 0);
		if (Step == From)
		{
			break;
		}
	}

	return Way;
}

bool UVaesenNpcBehaviourSubsystem::FindPlace(const FStretch& Stretch, const FString& NpcId, FName& OutTag, FVector& OutSpot, float& OutYaw, FName& OutNode)
{
	if (!bMapRead)
	{
		ReadMap();
	}

	// The spot at the place where the map has it, the place itself otherwise.
	for (const FString& Id : { Stretch.AffordanceId, Stretch.PlaceId })
	{
		const FName Tag(*(TEXT("place:") + Id));
		if (const FMarker* const Marker = Id.IsEmpty() ? nullptr : Markers.Find(Tag))
		{
			// Each NPC has its own spot beside the marker, so two people sent to one place don't stand in each other.
			const uint32 Hash = GetTypeHash(NpcId);
			const float Angle = (Hash % 360) * UE_PI / 180.0f;
			const float Reach = 50.0f + (Hash / 360) % 70;
			OutTag = Tag;
			OutSpot = Marker->Location + FVector(FMath::Cos(Angle) * Reach, FMath::Sin(Angle) * Reach, 0.0f);
			OutYaw = Marker->Yaw;
			OutNode = Marker->Node;
			return true;
		}
	}

	return false;
}

void UVaesenNpcBehaviourSubsystem::Walk(float DeltaTime)
{
	const UVaesenNpcSubsystem* const Talk = GetWorld()->GetSubsystem<UVaesenNpcSubsystem>();
	const double Now = GetWorld()->GetTimeSeconds();
	for (TPair<FString, FTask>& Pair : Tasks)
	{
		FTask& Task = Pair.Value;
		AVaesenBaseCharacter* const Npc = Task.Npc.Get();
		if (!Npc || Task.Route.IsEmpty() || Task.bInConversation || Now < Task.HoldUntil || (Talk && Talk->IsInConversation(Pair.Key)))
		{
			continue;
		}

		FVector To = Task.Route[0] - Npc->GetActorLocation();
		To.Z = 0.0;
		// The last point is the spot itself; the ones before it only need passing.
		if (To.Size() <= (Task.Route.Num() == 1 ? 40.0 : 70.0))
		{
			Task.Route.RemoveAt(0);
			continue;
		}

		const FVector Direction = To.GetSafeNormal();
		Npc->AddMovementInput(Direction, 1.0f);
		const FRotator Facing(0.0, Direction.Rotation().Yaw, 0.0);
		Npc->SetActorRotation(FMath::RInterpConstantTo(Npc->GetActorRotation(), Facing, DeltaTime, 360.0f));
	}
}

void UVaesenNpcBehaviourSubsystem::Place(AVaesenBaseCharacter& Npc, FTask& Task) const
{
	Task.Route.Reset();
	Npc.TeleportTo(Task.Spot, FRotator(0.0, Task.Yaw, 0.0), false, true);
	Task.bThere = true;
	Task.WanderAt = GetWorld()->GetTimeSeconds() + FMath::FRandRange(8.0f, 20.0f);
}

void UVaesenNpcBehaviourSubsystem::Think()
{
	double Minute = 0.0;
	FString Weekday;
	if (!GetClock(Minute, Weekday))
	{
		return;
	}

	UWorld* const World = GetWorld();
	const double Now = World->GetTimeSeconds();
	const UVaesenNpcSubsystem* const Talk = World->GetSubsystem<UVaesenNpcSubsystem>();
	const bool bPlaceNow = bPlaceEveryone;
	bPlaceEveryone = false;

	for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
	{
		AVaesenBaseCharacter& Npc = **It;
		if (!Npc.IsNpc())
		{
			continue;
		}

		const FStretch* const Stretch = FindStretch(Npc.GetNpcId(), Minute, Weekday);
		if (!Stretch)
		{
			// Not in the case's schedules (the caretaker in another map): it stays where it was put.
			continue;
		}

		FTask& Task = Tasks.FindOrAdd(Npc.GetNpcId());
		Task.Npc = &Npc;
		if (UCharacterMovementComponent* const Movement = Npc.GetCharacterMovement())
		{
			Movement->MaxWalkSpeed = WalkSpeed;
		}

		// A conversation comes first: stop, and let the talking side turn it to the speaker (BH-080).
		if (Talk && Talk->IsInConversation(Npc.GetNpcId()))
		{
			Task.bInConversation = true;
			Task.HoldUntil = Now + LingerSeconds;
			Task.ProgressAt = Now;
			continue;
		}

		Task.bInConversation = false;
		if (Now < Task.CalledUntil)
		{
			// Brought somewhere for a deed: it stays until that is over.
			Task.ProgressAt = Now;
			continue;
		}

		FName Tag, Node;
		FVector Spot;
		float Yaw = 0.0f;
		if (!FindPlace(*Stretch, Npc.GetNpcId(), Tag, Spot, Yaw, Node))
		{
			UE_LOG(LogVaesenNpcBehaviour, Verbose, TEXT("'%s' is due at %s, which the map has no marker for."), *Npc.GetNpcId(), *Stretch->PlaceId);
			continue;
		}

		if (Task.Target != Tag)
		{
			// From where it is: by the waypoint its last place is entered from, or the nearest one the first time.
			const FName From = Task.Node.IsNone() ? NearestNode(Npc.GetActorLocation()) : Task.Node;
			Task.Route = FindWay(From, Node);
			Task.Route.Add(Spot);
			Task.Target = Tag;
			Task.Node = Node;
			Task.Spot = Spot;
			Task.Yaw = Yaw;
			Task.bThere = false;
			Task.bCommitment = Stretch->bCommitment;
			Task.Activity = Stretch->Activity;
			Task.ProgressAt = Now;
			Task.ProgressDistance = TNumericLimits<double>::Max();
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("%s %02d:%02d '%s' -> %s (%s%s), %d waypoints"), *Weekday, FMath::FloorToInt32(Minute / 60.0), FMath::FloorToInt32(Minute) % 60,
				*Npc.GetNpcId(), *Tag.ToString(), *Stretch->Activity, Stretch->bCommitment ? TEXT(", commitment") : TEXT(""), Task.Route.Num() - 1);
		}

		if (bPlaceNow)
		{
			Place(Npc, Task);
			continue;
		}

		if (Now < Task.HoldUntil)
		{
			Task.ProgressAt = Now;
			continue;
		}

		if (!Task.bThere)
		{
			if (Task.Route.IsEmpty())
			{
				Task.bThere = true;
				Task.WanderAt = Now + FMath::FRandRange(8.0f, 20.0f);
				Npc.SetActorRotation(FRotator(0.0, Task.Yaw, 0.0));
				UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("'%s' is at %s."), *Npc.GetNpcId(), *Tag.ToString());
				continue;
			}

			// Headway is measured to the next point on the way, so a long walk is not taken for being stuck.
			const double Distance = FVector::Dist2D(Npc.GetActorLocation(), Task.Route[0]) + 100000.0 * Task.Route.Num();
			if (Distance < Task.ProgressDistance - 50.0)
			{
				Task.ProgressDistance = Distance;
				Task.ProgressAt = Now;
			}

			if (Now - Task.ProgressAt > StuckSeconds)
			{
				// Being there matters more than how: the case may depend on it (BH-012).
				UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("'%s' could not walk to %s (stuck %.0f m from it); put there."), *Npc.GetNpcId(), *Tag.ToString(),
					FVector::Dist2D(Npc.GetActorLocation(), Task.Spot) / 100.0);
				Place(Npc, Task);
			}
		}
		else if (Now >= Task.WanderAt && Task.Activity != TEXT("sleep") && Task.Route.IsEmpty())
		{
			// Presence: a few steps about the spot now and then, so nobody stands frozen (BH-023).
			Task.WanderAt = Now + FMath::FRandRange(10.0f, 30.0f);
			Task.Route.Add(Task.Spot + FVector(FMath::FRandRange(-110.0f, 110.0f), FMath::FRandRange(-110.0f, 110.0f), 0.0f));
		}
	}

	LookForClues();

	// The whole village, once an in-world hour, for whoever reads the log.
	if (Now - LastLoggedAt > 60.0 / FMath::Max(ClockRate, 0.01))
	{
		LastLoggedAt = Now;
		for (const FString& Line : Describe())
		{
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("%s"), *Line);
		}
	}
}

FString UVaesenNpcBehaviourSubsystem::PlaceAt(const FVector& Location) const
{
	FString Nearest;
	double NearestDistance = PlaceRadius;
	for (const FString& PlaceId : PlaceIds)
	{
		if (const FMarker* const Marker = Markers.Find(FName(*(TEXT("place:") + PlaceId))))
		{
			const double Distance = FVector::Dist2D(Marker->Location, Location);
			if (Distance < NearestDistance)
			{
				NearestDistance = Distance;
				Nearest = PlaceId;
			}
		}
	}

	return Nearest;
}

void UVaesenNpcBehaviourSubsystem::AskForBeats()
{
	const FVaesenNpcCase* const Case = FindCase();
	if (!Case)
	{
		return;
	}

	if (!bMapRead)
	{
		ReadMap();
	}

	// Who is where: the engine needs to know whether anyone is there to see what happens.
	TMap<FString, TArray<TWeakObjectPtr<AVaesenPlayerController>>> There;
	for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
	{
		AVaesenPlayerController* const Player = Cast<AVaesenPlayerController>(It->Get());
		const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		const FString Place = Pawn ? PlaceAt(Pawn->GetActorLocation()) : FString();
		if (!Place.IsEmpty())
		{
			There.FindOrAdd(Place).Add(Player);
		}
	}

	FString Body;
	const TSharedRef<TJsonWriter<>> Writer = TJsonWriterFactory<>::Create(&Body);
	Writer->WriteObjectStart();
	Writer->WriteArrayStart(TEXT("placesWithPlayers"));
	for (const auto& Place : There)
	{
		Writer->WriteValue(Place.Key);
	}
	Writer->WriteArrayEnd();
	Writer->WriteObjectEnd();
	Writer->Close();

	bBeatsInFlight = true;
	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(FString::Printf(TEXT("%s/api/behaviour/%s/cases/%s/beats"), *UVaesenSettings::Get()->GetApiBaseUrl(),
		*FGenericPlatformHttp::UrlEncode(SocietyOf(*Case)), *FGenericPlatformHttp::UrlEncode(Case->MysteryId)));
	Request->SetVerb(TEXT("POST"));
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetContentAsString(Body);
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this, There = MoveTemp(There)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		bBeatsInFlight = false;
		if (!bConnected || !Response.IsValid() || !EHttpResponseCodes::IsOk(Response->GetResponseCode()))
		{
			return;
		}

		TSharedPtr<FJsonObject> Json;
		const TSharedRef<TJsonReader<>> Reader = TJsonReaderFactory<>::Create(Response->GetContentAsString());
		const TArray<TSharedPtr<FJsonValue>>* Happened = nullptr;
		if (!FJsonSerializer::Deserialize(Reader, Json) || !Json.IsValid() || !Json->TryGetArrayField(TEXT("result"), Happened))
		{
			return;
		}

		for (const TSharedPtr<FJsonValue>& Value : *Happened)
		{
			const TSharedPtr<FJsonObject> Beat = Value->AsObject();
			FString PlaceId, Description;
			bool bWitnessed = false;
			Beat->TryGetStringField(TEXT("placeId"), PlaceId);
			Beat->TryGetStringField(TEXT("description"), Description);
			Beat->TryGetBoolField(TEXT("witnessed"), bWitnessed);
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("Beat %s happened at %s (%s)."), *Beat->GetStringField(TEXT("beatId")), *PlaceId, bWitnessed ? TEXT("seen") : TEXT("nobody there"));
			if (!bWitnessed || Description.IsEmpty())
			{
				continue;
			}

			// Those who are there see it.
			const TArray<TWeakObjectPtr<AVaesenPlayerController>> Witnesses = There.FindRef(PlaceId);
			for (const TWeakObjectPtr<AVaesenPlayerController>& Player : Witnesses)
			{
				if (AVaesenPlayerController* const Seen = Player.Get())
				{
					Seen->ClientNotice(Description);
				}
			}

			// And it may frighten them: they run from the place.
			if (const FMarker* const Marker = Markers.Find(FName(*(TEXT("place:") + PlaceId))))
			{
				AskForFear(Beat->GetStringField(TEXT("beatId")), Witnesses, Marker->Location);
			}
		}
	});
	Request->ProcessRequest();
}

void UVaesenNpcBehaviourSubsystem::LookForClues()
{
	if (Clues.IsEmpty())
	{
		return;
	}

	if (!bMapRead)
	{
		ReadMap();
	}

	const double Now = GetWorld()->GetTimeSeconds();
	for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
	{
		AVaesenPlayerController* const Player = Cast<AVaesenPlayerController>(It->Get());
		const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		if (!Pawn)
		{
			continue;
		}

		for (const FClue& Clue : Clues)
		{
			// At the spot where the map has it, at the place otherwise.
			const FMarker* Marker = Clue.AffordanceId.IsEmpty() ? nullptr : Markers.Find(FName(*(TEXT("place:") + Clue.AffordanceId)));
			Marker = Marker ? Marker : Markers.Find(FName(*(TEXT("place:") + Clue.PlaceId)));
			if (!Marker)
			{
				continue;
			}

			const FString Key = FString::Printf(TEXT("%u/%s"), Player->GetUniqueID(), *Clue.ChannelId);
			FLook& Look = Looks.FindOrAdd(Key);
			const FVector Away = Pawn->GetActorLocation() - Marker->Location;
			if (Look.bSeen || Away.Size2D() > ClueRadius || FMath::Abs(Away.Z) > 300.0)
			{
				Look.Stayed = 0.0f;
				continue;
			}

			Look.Stayed += ThinkInterval;
			if (!Look.bAsking && Now >= Look.AskAgainAt && Look.Stayed >= (Clue.Rolls.IsEmpty() ? ClueSeconds : SearchSeconds))
			{
				AskForClue(*Player, Clue, Key);
			}
		}
	}
}

void UVaesenNpcBehaviourSubsystem::AskForClue(AVaesenPlayerController& Player, const FClue& Clue, const FString& Key)
{
	const FVaesenNpcCase* const Case = FindCase();
	if (!Case)
	{
		return;
	}

	Looks.FindOrAdd(Key).bAsking = true;
	const FMarker* Marker = Clue.AffordanceId.IsEmpty() ? nullptr : Markers.Find(FName(*(TEXT("place:") + Clue.AffordanceId)));
	Marker = Marker ? Marker : Markers.Find(FName(*(TEXT("place:") + Clue.PlaceId)));
	const FVector From = Marker ? Marker->Location : (Player.GetPawn() ? Player.GetPawn()->GetActorLocation() : FVector::ZeroVector);

	FString Body;
	const TSharedRef<TJsonWriter<>> Writer = TJsonWriterFactory<>::Create(&Body);
	Writer->WriteObjectStart();
	Writer->WriteValue(TEXT("channelId"), Clue.ChannelId);
	// No dice yet: having searched the spot for long enough stands in for the roll succeeding.
	Writer->WriteArrayStart(TEXT("rolls"));
	for (const FString& Roll : Clue.Rolls)
	{
		Writer->WriteValue(Roll);
	}
	Writer->WriteArrayEnd();
	Writer->WriteObjectEnd();
	Writer->Close();

	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(FString::Printf(TEXT("%s/api/behaviour/%s/cases/%s/found"), *UVaesenSettings::Get()->GetApiBaseUrl(),
		*FGenericPlatformHttp::UrlEncode(SocietyOf(*Case)), *FGenericPlatformHttp::UrlEncode(Case->MysteryId)));
	Request->SetVerb(TEXT("POST"));
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetContentAsString(Body);
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this, Key, From, ChannelId = Clue.ChannelId, WeakPlayer = TWeakObjectPtr<AVaesenPlayerController>(&Player)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		FLook& Look = Looks.FindOrAdd(Key);
		Look.bAsking = false;
		Look.AskAgainAt = GetWorld()->GetTimeSeconds() + 30.0;

		const TSharedPtr<FJsonObject> Result = bConnected && Response.IsValid() && EHttpResponseCodes::IsOk(Response->GetResponseCode()) ? BehaviourResultOf(Response) : nullptr;
		bool bFound = false;
		FString Reveal;
		if (!Result.IsValid() || !Result->TryGetBoolField(TEXT("found"), bFound) || !bFound || !Result->TryGetStringField(TEXT("reveal"), Reveal))
		{
			// Not to be found yet (the wrong time of day, or something they must learn first): they may look again later.
			return;
		}

		Look.bSeen = true;
		if (AVaesenPlayerController* const Finder = WeakPlayer.Get())
		{
			Finder->ClientNotice(Reveal);
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("A player found clue %s."), *ChannelId);

			// What they found may frighten them: they run from where it is.
			AskForFear(ChannelId, { WeakPlayer }, From);
		}
	});
	Request->ProcessRequest();
}

void UVaesenNpcBehaviourSubsystem::AskForFear(const FString& TriggerId, const TArray<TWeakObjectPtr<AVaesenPlayerController>>& Witnesses, const FVector& From)
{
	const FVaesenNpcCase* const Case = FindCase();
	if (!Case)
	{
		return;
	}

	// Who saw it, by character, with their Willpower and how many of the others are near enough to steady them.
	TMap<FString, TWeakObjectPtr<AVaesenPlayerController>> ByCharacter;
	FString Body;
	const TSharedRef<TJsonWriter<>> Writer = TJsonWriterFactory<>::Create(&Body);
	Writer->WriteObjectStart();
	Writer->WriteValue(TEXT("triggerId"), TriggerId);
	Writer->WriteArrayStart(TEXT("characters"));
	for (const TWeakObjectPtr<AVaesenPlayerController>& Witness : Witnesses)
	{
		const AVaesenPlayerController* const Player = Witness.Get();
		const AVaesenPlayerState* const State = Player ? Player->GetPlayerState<AVaesenPlayerState>() : nullptr;
		const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		if (!State || !Pawn || State->GetVoiceIdentity().IsEmpty())
		{
			continue;
		}

		int32 Companions = 0;
		for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
		{
			const APawn* const Other = It->Get() && It->Get() != Player ? It->Get()->GetPawn() : nullptr;
			Companions += Other && FVector::Dist(Other->GetActorLocation(), Pawn->GetActorLocation()) <= CompanionRadius ? 1 : 0;
		}

		ByCharacter.Add(State->GetVoiceIdentity(), Witness);
		Writer->WriteObjectStart();
		Writer->WriteValue(TEXT("characterId"), State->GetVoiceIdentity());
		Writer->WriteValue(TEXT("willpower"), State->GetWillpower());
		Writer->WriteValue(TEXT("companions"), Companions);
		Writer->WriteObjectEnd();
	}
	Writer->WriteArrayEnd();
	Writer->WriteObjectEnd();
	Writer->Close();
	if (ByCharacter.IsEmpty())
	{
		return;
	}

	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(CaseUrl(*Case, TEXT("fear")));
	Request->SetVerb(TEXT("POST"));
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetContentAsString(Body);
	Request->OnProcessRequestComplete().BindWeakLambda(this, [TriggerId, From, ByCharacter = MoveTemp(ByCharacter)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		if (!bConnected || !Response.IsValid() || !EHttpResponseCodes::IsOk(Response->GetResponseCode()))
		{
			return;
		}

		TSharedPtr<FJsonObject> Json;
		const TSharedRef<TJsonReader<>> Reader = TJsonReaderFactory<>::Create(Response->GetContentAsString());
		const TArray<TSharedPtr<FJsonValue>>* Checks = nullptr;
		if (!FJsonSerializer::Deserialize(Reader, Json) || !Json.IsValid() || !Json->TryGetArrayField(TEXT("result"), Checks))
		{
			return;
		}

		// Empty where there was nothing to fear, or they have faced it before.
		for (const TSharedPtr<FJsonValue>& Value : *Checks)
		{
			const TSharedPtr<FJsonObject> Check = Value->AsObject();
			const FString CharacterId = Check->GetStringField(TEXT("characterId"));
			const bool bPassed = Check->GetBoolField(TEXT("passed"));
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("Fear at %s (%s): %s rolled %d against %d and %s."), *TriggerId, *Check->GetStringField(TEXT("momentId")), *CharacterId,
				static_cast<int32>(Check->GetNumberField(TEXT("roll"))), static_cast<int32>(Check->GetNumberField(TEXT("target"))), bPassed ? TEXT("held") : TEXT("ran"));
			AVaesenPlayerController* const Player = ByCharacter.FindRef(CharacterId).Get();
			if (!Player)
			{
				continue;
			}

			Player->ClientNotice(Check->GetStringField(TEXT("text")));
			const double Seconds = Check->GetNumberField(TEXT("fleeSeconds"));
			if (!bPassed && Seconds > 0.0)
			{
				Player->ClientFlee(From, static_cast<float>(Seconds));
			}
		}
	});
	Request->ProcessRequest();
}

namespace
{
	/** How a case ended, as lines for the players to read. */
	TArray<FString> OutcomeLines(const FJsonObject& Outcome)
	{
		TArray<FString> Lines;
		Lines.Add(Outcome.GetStringField(TEXT("description")));
		const TArray<TSharedPtr<FJsonValue>>* World = nullptr;
		if (Outcome.TryGetArrayField(TEXT("world"), World))
		{
			for (const TSharedPtr<FJsonValue>& Line : *World)
			{
				Lines.Add(Line->AsString());
			}
		}

		const TArray<TSharedPtr<FJsonValue>>* Fates = nullptr;
		if (Outcome.TryGetArrayField(TEXT("fates"), Fates))
		{
			for (const TSharedPtr<FJsonValue>& Value : *Fates)
			{
				const TSharedPtr<FJsonObject> Fate = Value->AsObject();
				Lines.Add(FString::Printf(TEXT("%s: %s"), *Fate->GetStringField(TEXT("name")), *Fate->GetStringField(TEXT("reason"))));
			}
		}

		return Lines;
	}
}

bool UVaesenNpcBehaviourSubsystem::FetchNotes(TFunction<void(const FString& Title, const TArray<FString>& Lines, const TArray<FString>& DeedIds, const TArray<FString>& DeedLabels)> OnDone)
{
	const FVaesenNpcCase* const Case = IsServer() ? FindCase() : nullptr;
	if (!Case)
	{
		return false;
	}

	// The notes, and then where the case stands with its ending: both are the players' to see.
	const FString EndingUrl = CaseUrl(*Case, TEXT("ending"));
	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(CaseUrl(*Case, TEXT("notes")));
	Request->SetVerb(TEXT("GET"));
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this, EndingUrl, OnDone = MoveTemp(OnDone)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected) mutable
	{
		const TSharedPtr<FJsonObject> Result = bConnected && Response.IsValid() && EHttpResponseCodes::IsOk(Response->GetResponseCode()) ? BehaviourResultOf(Response) : nullptr;
		TArray<FString> Lines;
		if (!Result.IsValid())
		{
			OnDone(TEXT("Case notes"), { TEXT("The notes could not be fetched just now.") }, {}, {});
			return;
		}

		const TArray<TSharedPtr<FJsonValue>>* Notes = nullptr;
		if (Result->TryGetArrayField(TEXT("notes"), Notes))
		{
			for (const TSharedPtr<FJsonValue>& Value : *Notes)
			{
				const TSharedPtr<FJsonObject> Note = Value->AsObject();
				Lines.Add(FString::Printf(TEXT("%s  (%s)"), *Note->GetStringField(TEXT("text")), *Note->GetStringField(TEXT("from"))));
			}
		}

		const auto Ending = FHttpModule::Get().CreateRequest();
		UVaesenSettings::Get()->AddApiHeaders(*Ending);
		Ending->SetURL(EndingUrl);
		Ending->SetVerb(TEXT("GET"));
		Ending->OnProcessRequestComplete().BindWeakLambda(this, [Title = Result->GetStringField(TEXT("title")), Lines = MoveTemp(Lines), OnDone = MoveTemp(OnDone)](FHttpRequestPtr, FHttpResponsePtr Answer, bool bReached) mutable
		{
			const TSharedPtr<FJsonObject> Stands = bReached && Answer.IsValid() && EHttpResponseCodes::IsOk(Answer->GetResponseCode()) ? BehaviourResultOf(Answer) : nullptr;
			TArray<FString> DeedIds, DeedLabels;
			const TSharedPtr<FJsonObject>* Outcome = nullptr;
			const TArray<TSharedPtr<FJsonValue>>* Ways = nullptr;
			// How it ended, or what could end it, comes first: the notes below it grow long.
			TArray<FString> Notes = MoveTemp(Lines);
			Lines.Reset();
			if (Stands.IsValid() && Stands->TryGetObjectField(TEXT("outcome"), Outcome))
			{
				Lines.Add(TEXT("— How it ended —"));
				Lines.Append(OutcomeLines(**Outcome));
			}
			else if (Stands.IsValid() && Stands->TryGetArrayField(TEXT("ways"), Ways) && !Ways->IsEmpty())
			{
				Lines.Add(TEXT("— What could end it —"));
				for (int32 Index = 0; Index < Ways->Num(); ++Index)
				{
					if (Index > 0)
					{
						Lines.Add(TEXT("Or:"));
					}

					for (const TSharedPtr<FJsonValue>& Value : (*Ways)[Index]->AsObject()->GetArrayField(TEXT("deeds")))
					{
						const TSharedPtr<FJsonObject> Deed = Value->AsObject();
						const FString Description = Deed->GetStringField(TEXT("description"));
						const bool bDone = Deed->GetBoolField(TEXT("done"));
						Lines.Add(FString::Printf(TEXT("%s %s"), bDone ? TEXT("[done]") : TEXT("[ ]"), *Description));
						if (!bDone && Deed->GetBoolField(TEXT("open")))
						{
							DeedIds.Add(Deed->GetStringField(TEXT("deedId")));
							DeedLabels.Add(Description);
						}
					}
				}
			}

			if (!Lines.IsEmpty() && !Notes.IsEmpty())
			{
				Lines.Add(TEXT("— What you know —"));
			}

			Lines.Append(Notes);
			OnDone(Title, Lines, DeedIds, DeedLabels);
		});
		Ending->ProcessRequest();
	});
	Request->ProcessRequest();
	return true;
}

void UVaesenNpcBehaviourSubsystem::DoDeed(AVaesenPlayerController& Player, const FString& DeedId)
{
	const FVaesenNpcCase* const Case = IsServer() ? FindCase() : nullptr;
	const APawn* const Pawn = Player.GetPawn();
	if (!Case || !Pawn)
	{
		return;
	}

	if (!bMapRead)
	{
		ReadMap();
	}

	const AVaesenPlayerState* const State = Player.GetPlayerState<AVaesenPlayerState>();
	FString Body;
	const TSharedRef<TJsonWriter<>> Writer = TJsonWriterFactory<>::Create(&Body);
	Writer->WriteObjectStart();
	Writer->WriteValue(TEXT("deedId"), DeedId);
	Writer->WriteValue(TEXT("placeId"), PlaceAt(Pawn->GetActorLocation()));
	Writer->WriteValue(TEXT("characterId"), State ? State->GetVoiceIdentity() : FString());
	Writer->WriteObjectEnd();
	Writer->Close();

	const auto Request = FHttpModule::Get().CreateRequest();
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetURL(CaseUrl(*Case, TEXT("deeds")));
	Request->SetVerb(TEXT("POST"));
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetContentAsString(Body);
	Request->OnProcessRequestComplete().BindWeakLambda(this, [this, DeedId, WeakPlayer = TWeakObjectPtr<AVaesenPlayerController>(&Player)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		AVaesenPlayerController* const Doer = WeakPlayer.Get();
		const TSharedPtr<FJsonObject> Result = bConnected && Response.IsValid() && EHttpResponseCodes::IsOk(Response->GetResponseCode()) ? BehaviourResultOf(Response) : nullptr;
		bool bDone = false;
		if (!Result.IsValid() || !Result->TryGetBoolField(TEXT("done"), bDone) || !bDone)
		{
			FString Why = TEXT("That cannot be done just now.");
			if (Result.IsValid())
			{
				Result->TryGetStringField(TEXT("why"), Why);
			}

			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("Deed %s was not carried out: %s"), *DeedId, *Why);
			if (Doer)
			{
				Doer->ClientNotice(Why);
			}
			return;
		}

		UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("Deed %s was carried out."), *DeedId);
		TArray<FString> Bring;
		Result->TryGetStringArrayField(TEXT("bring"), Bring);
		FString PlaceId, AffordanceId;
		Result->TryGetStringField(TEXT("placeId"), PlaceId);
		Result->TryGetStringField(TEXT("affordanceId"), AffordanceId);
		BringTo(Bring, PlaceId, AffordanceId);

		// Everyone in the guild's world is told: what was done, and how it ended if this ended it.
		const TSharedPtr<FJsonObject>* Outcome = nullptr;
		const bool bEnded = Result->TryGetObjectField(TEXT("outcome"), Outcome);
		const FString Done = TEXT("Done: ") + Result->GetStringField(TEXT("description"));
		for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
		{
			if (AVaesenPlayerController* const Told = Cast<AVaesenPlayerController>(It->Get()))
			{
				Told->ClientNotice(Done);
				if (bEnded)
				{
					Told->ClientShowNotes(TEXT("The case is closed"), OutcomeLines(**Outcome), {}, {});
				}
			}
		}

		if (bEnded)
		{
			// Time has stopped with it.
			UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("The case has ended (%s)."), *(*Outcome)->GetStringField(TEXT("leverId")));
			FetchClock();
		}
	});
	Request->ProcessRequest();
}

void UVaesenNpcBehaviourSubsystem::BringTo(const TArray<FString>& CastIds, const FString& PlaceId, const FString& AffordanceId)
{
	const FMarker* Marker = AffordanceId.IsEmpty() ? nullptr : Markers.Find(FName(*(TEXT("place:") + AffordanceId)));
	Marker = Marker ? Marker : Markers.Find(FName(*(TEXT("place:") + PlaceId)));
	if (!Marker)
	{
		return;
	}

	const double Now = GetWorld()->GetTimeSeconds();
	int32 Brought = 0;
	for (TActorIterator<AVaesenBaseCharacter> It(GetWorld()); It; ++It)
	{
		AVaesenBaseCharacter& Npc = **It;
		if (!Npc.IsNpc() || !(CastIds.Contains(Npc.GetNpcId()) || CastIds.Contains(TEXT("npc-") + Npc.GetNpcId())))
		{
			continue;
		}

		// Side by side at the spot, facing as its marker does. Afterwards they find their own way back into their day.
		FTask& Task = Tasks.FindOrAdd(Npc.GetNpcId());
		Task.Npc = &Npc;
		Task.Target = NAME_None;
		Task.Node = Marker->Node;
		Task.Spot = Marker->Location + FRotator(0.0, Marker->Yaw, 0.0).RotateVector(FVector(0.0, 120.0 * (Brought - (CastIds.Num() - 1) * 0.5), 0.0));
		Task.Yaw = Marker->Yaw;
		Task.CalledUntil = Now + CalledSeconds;
		Place(Npc, Task);
		++Brought;
		UE_LOG(LogVaesenNpcBehaviour, Log, TEXT("'%s' was brought to %s for a deed."), *Npc.GetNpcId(), *PlaceId);
	}
}

TArray<FString> UVaesenNpcBehaviourSubsystem::Describe() const
{
	TArray<FString> Lines;
	double Minute = 0.0;
	FString Weekday;
	if (!GetClock(Minute, Weekday))
	{
		return Lines;
	}

	Lines.Add(FString::Printf(TEXT("It is %s %02d:%02d in the world (%s, %.2f in-world minutes a second)."), *Weekday, FMath::FloorToInt32(Minute / 60.0), FMath::FloorToInt32(Minute) % 60,
		bRunning ? TEXT("running") : TEXT("paused"), ClockRate));
	for (const TPair<FString, FTask>& Task : Tasks)
	{
		Lines.Add(FString::Printf(TEXT("  %s: %s at %s%s%s"), *Task.Key, *Task.Value.Activity, *Task.Value.Target.ToString(),
			Task.Value.bThere ? TEXT("") : TEXT(" (on the way)"), Task.Value.bCommitment ? TEXT(" [commitment]") : TEXT("")));
	}

	return Lines;
}
