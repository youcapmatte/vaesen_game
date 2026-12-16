#include "Npc/VaesenNpcSubsystem.h"

#include "Characters/VaesenBaseCharacter.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Dom/JsonObject.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/GameStateBase.h"
#include "GameFramework/PlayerStart.h"
#include "GenericPlatform/GenericPlatformHttp.h"
#include "HttpModule.h"
#include "Interfaces/IHttpResponse.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenItem.h"
#include "Misc/CommandLine.h"
#include "Npc/VaesenNpcRoutineSubsystem.h"
#include "Online/VaesenGameLiftSubsystem.h"
#include "Player/VaesenPlayerController.h"
#include "Player/VaesenPlayerState.h"
#include "Serialization/JsonReader.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpc, Log, All);

// "Vaesen.Npc.Attend <npc id> [0]" in the server's console: that NPC attends to the first player, as if they talked.
static FAutoConsoleCommandWithWorldAndArgs GVaesenNpcAttendCommand(
	TEXT("Vaesen.Npc.Attend"),
	TEXT("Vaesen.Npc.Attend <npc id> [0]: that NPC looks at and turns to the nearest player, without a conversation; 0 ends it (server)."),
	FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
	{
		UVaesenNpcSubsystem* const Npcs = World ? World->GetSubsystem<UVaesenNpcSubsystem>() : nullptr;
		if (!Npcs || Args.IsEmpty() || World->GetNetMode() == NM_Client)
		{
			return;
		}
		const AVaesenBaseCharacter* const Npc = UVaesenNpcSubsystem::FindNpcByVoiceIdentity(World, UVaesenNpcSubsystem::GetVoiceIdentity(Args[0]));
		APawn* Nearest = nullptr;
		if (Npc && (Args.Num() < 2 || Args[1] != TEXT("0")))
		{
			for (FConstPlayerControllerIterator It = World->GetPlayerControllerIterator(); It; ++It)
			{
				APawn* const Pawn = It->IsValid() ? (*It)->GetPawn() : nullptr;
				if (Pawn && (!Nearest || Npc->GetSquaredDistanceTo(Pawn) < Npc->GetSquaredDistanceTo(Nearest)))
				{
					Nearest = Pawn;
				}
			}
		}
		Npcs->AttendTo(Args[0], Nearest);
	}));

namespace VaesenNpc
{
	const TCHAR* IdentityPrefix = TEXT("npc-");

	// About the mouth of a standing character, from its root.
	const FVector HeadOffset(0.0, 0.0, 60.0);

	/** What the director knows an item by: its class, without the Blueprint's "_C". */
	FString ItemId(const UVaesenItem& Item)
	{
		FString Id = Item.GetClass()->GetName();
		Id.RemoveFromEnd(TEXT("_C"));
		return Id;
	}

	/** What an NPC has with it, a kind of item at a time. */
	TArray<TSharedPtr<FJsonValue>> Holdings(const AVaesenBaseCharacter& Npc)
	{
		TArray<TSharedPtr<FJsonValue>> Holds;
		const AVaesenPlayerCharacter* const Body = Cast<AVaesenPlayerCharacter>(&Npc);
		const UVaesenInventoryComponent* const Inventory = Body ? Body->GetInventory() : nullptr;
		if (!Inventory)
		{
			return Holds;
		}

		TMap<FString, TSharedRef<FJsonObject>> ById;
		for (const UVaesenItem* Item : Inventory->GetSlots())
		{
			if (!Item)
			{
				continue;
			}
			const FString Id = ItemId(*Item);
			if (const TSharedRef<FJsonObject>* const Known = ById.Find(Id))
			{
				(*Known)->SetNumberField(TEXT("count"), (*Known)->GetNumberField(TEXT("count")) + Item->GetQuantity());
				continue;
			}
			const TSharedRef<FJsonObject> Thing = MakeShared<FJsonObject>();
			Thing->SetStringField(TEXT("id"), Id);
			Thing->SetStringField(TEXT("name"), Item->ItemName.IsEmpty() ? Id : Item->ItemName.ToString());
			Thing->SetNumberField(TEXT("count"), Item->GetQuantity());
			Thing->SetBoolField(TEXT("quest"), Item->bQuestItem);
			ById.Add(Id, Thing);
			Holds.Add(MakeShared<FJsonValueObject>(Thing));
		}
		return Holds;
	}

	/** Where a player is looking from, and in which direction: their camera, as the server knows it. */
	void GetView(const APawn& Pawn, FVector& OutLocation, FVector& OutDirection)
	{
		FRotator Rotation;
		if (const AController* const Controller = Pawn.GetController())
		{
			Controller->GetPlayerViewPoint(OutLocation, Rotation);
		}
		else
		{
			OutLocation = Pawn.GetActorLocation() + HeadOffset;
			Rotation = Pawn.GetBaseAimRotation();
		}
		OutDirection = Rotation.Vector();
	}

	/** How far off the centre of a view a point is, in degrees. */
	float AngleOffCentre(const FVector& ViewLocation, const FVector& ViewDirection, const FVector& Point)
	{
		return FMath::RadiansToDegrees(FMath::Acos(FMath::Clamp(FVector::DotProduct(ViewDirection, (Point - ViewLocation).GetSafeNormal()), -1.0, 1.0)));
	}
}

FString UVaesenNpcSubsystem::GetVoiceIdentity(const FString& NpcId)
{
	return VaesenNpc::IdentityPrefix + NpcId;
}

AVaesenBaseCharacter* UVaesenNpcSubsystem::FindNpcByVoiceIdentity(const UWorld* World, const FString& Identity)
{
	FString NpcId = Identity;
	if (!World || !NpcId.RemoveFromStart(VaesenNpc::IdentityPrefix) || NpcId.IsEmpty())
	{
		return nullptr;
	}
	for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
	{
		if (It->GetNpcId() == NpcId)
		{
			return *It;
		}
	}
	return nullptr;
}

bool UVaesenNpcSubsystem::DoesSupportWorldType(const EWorldType::Type WorldType) const
{
	return WorldType == EWorldType::Game || WorldType == EWorldType::PIE;
}

bool UVaesenNpcSubsystem::IsServer() const
{
	const UWorld* const World = GetWorld();
	return World && (World->GetNetMode() == NM_DedicatedServer || World->GetNetMode() == NM_ListenServer);
}

FString UVaesenNpcSubsystem::GetVoiceRoom() const
{
	// The instance's voice room is named after its GameLift game session, as the API names it for players.
	const UGameInstance* const GameInstance = GetWorld() ? GetWorld()->GetGameInstance() : nullptr;
	if (const UVaesenGameLiftSubsystem* const GameLift = GameInstance ? GameInstance->GetSubsystem<UVaesenGameLiftSubsystem>() : nullptr)
	{
		if (!GameLift->GetGameSessionName().IsEmpty())
		{
			return GameLift->GetGameSessionName();
		}
	}

	// Without GameLift the server can't know it; say it on the command line when testing.
	FString Room;
	FParse::Value(FCommandLine::Get(), TEXT("VoiceRoom="), Room);
	return Room;
}

void UVaesenNpcSubsystem::OnWorldBeginPlay(UWorld& InWorld)
{
	Super::OnWorldBeginPlay(InWorld);
	if (IsServer())
	{
		SpawnDevNpcs();
	}
}

void UVaesenNpcSubsystem::SpawnDevNpcs()
{
	UWorld* const World = GetWorld();
	const AGameModeBase* const GameMode = World->GetAuthGameMode();
	const TActorIterator<APlayerStart> Start(World);
	if (DevNpcs.IsEmpty() || !GameMode || !GameMode->DefaultPawnClass)
	{
		return;
	}

	const FString MapName = World->GetOutermost()->GetName();
	for (const FVaesenNpcSpawn& Spawn : DevNpcs)
	{
		if (Spawn.NpcId.IsEmpty() || (!Spawn.Map.IsEmpty() && !MapName.Contains(Spawn.Map)))
		{
			continue;
		}

		FVector Location;
		FRotator Rotation;
		if (!Spawn.Place.IsEmpty())
		{
			// At its place in the map, facing as the marker does.
			const AActor* Marker = nullptr;
			for (TActorIterator<AActor> It(World); It && !Marker; ++It)
			{
				Marker = It->ActorHasTag(FName(*Spawn.Place)) ? *It : nullptr;
			}
			if (!Marker)
			{
				UE_LOG(LogVaesenNpc, Warning, TEXT("NPC '%s' has no place: nothing in the map is tagged '%s'."), *Spawn.NpcId, *Spawn.Place);
				continue;
			}
			Location = Marker->GetActorLocation() + Marker->GetActorRotation().RotateVector(Spawn.Offset);
			Rotation = FRotator(0.0, Marker->GetActorRotation().Yaw, 0.0);
		}
		else if (Start)
		{
			// Standing where the offset puts it, facing back to where players arrive.
			Location = Start->GetActorLocation() + Start->GetActorRotation().RotateVector(Spawn.Offset);
			Rotation = FRotator(0.0, (Start->GetActorLocation() - Location).Rotation().Yaw, 0.0);
		}
		else
		{
			continue;
		}

		FActorSpawnParameters Params;
		Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;

		// The players' own character class stands in for an NPC's until NPCs have a Blueprint of their own: it has a
		// body and a look, which the bare NPC class doesn't.
		AVaesenBaseCharacter* const Npc = Cast<AVaesenBaseCharacter>(World->SpawnActor(GameMode->DefaultPawnClass, &Location, &Rotation, Params));
		if (!Npc)
		{
			UE_LOG(LogVaesenNpc, Warning, TEXT("Could not spawn NPC '%s': the default pawn isn't a Vaesen character."), *Spawn.NpcId);
			continue;
		}

		Npc->SetNpcId(Spawn.NpcId);
		Npc->SpawnDefaultController();
		if (AVaesenPlayerCharacter* const Body = Cast<AVaesenPlayerCharacter>(Npc))
		{
			// The same look every time for the same NPC. The seed's lowest bit is the sex of the look.
			uint32 Seed = GetTypeHash(Spawn.NpcId);
			if (!Spawn.Sex.IsEmpty())
			{
				Seed = (Seed & ~1u) | (Spawn.Sex.Equals(TEXT("male"), ESearchCase::IgnoreCase) ? 1u : 0u);
			}
			Body->ApplyGeneratedAppearance(Seed);

			for (const FString& ItemPath : Spawn.Items)
			{
				UClass* const ItemClass = LoadClass<UVaesenItem>(nullptr, *ItemPath);
				if (!ItemClass || !Body->GetInventory() || Body->GetInventory()->TryAddItemOfClass(ItemClass, 1).AmountGiven < 1)
				{
					UE_LOG(LogVaesenNpc, Warning, TEXT("NPC '%s' couldn't be given '%s'."), *Spawn.NpcId, *ItemPath);
				}
			}
		}
		UE_LOG(LogVaesenNpc, Log, TEXT("NPC '%s' stands at %s"), *Spawn.NpcId, *Location.ToCompactString());
	}
}

void UVaesenNpcSubsystem::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	if (!IsServer())
	{
		return;
	}
	TurnNpcs(DeltaTime);
	if (DirectorUrl.IsEmpty())
	{
		return;
	}

	TimeUntilGazeSample -= DeltaTime;
	if (TimeUntilGazeSample <= 0.0f)
	{
		TimeUntilGazeSample = GazeSampleInterval;
		SampleGaze();
	}

	TimeUntilReport -= DeltaTime;
	if (TimeUntilReport <= 0.0f && !bReportInFlight)
	{
		TimeUntilReport = ReportInterval;
		SendReport();
	}
}

void UVaesenNpcSubsystem::SampleGaze()
{
	const UWorld* const World = GetWorld();
	const AGameStateBase* const GameState = World->GetGameState();
	if (!GameState)
	{
		return;
	}

	TArray<const AVaesenBaseCharacter*> Npcs;
	for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
	{
		if (It->IsNpc())
		{
			Npcs.Add(*It);
		}
	}

	const double Now = World->GetRealTimeSeconds();
	TSet<FString> Near;
	for (const APlayerState* PlayerState : GameState->PlayerArray)
	{
		const AVaesenPlayerState* const Player = Cast<AVaesenPlayerState>(PlayerState);
		const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		if (!Pawn || Player->GetVoiceIdentity().IsEmpty())
		{
			continue;
		}

		FVector ViewLocation;
		FVector ViewDirection;
		VaesenNpc::GetView(*Pawn, ViewLocation, ViewDirection);
		const FVector Ears = Pawn->GetActorLocation() + VaesenNpc::HeadOffset;

		FGazeSample Sample;
		Sample.Time = Now;
		bool bInEarshot = false;
		for (const AVaesenBaseCharacter* Npc : Npcs)
		{
			const FVector NpcHead = Npc->GetActorLocation() + VaesenNpc::HeadOffset;
			if (FVector::Dist(Ears, NpcHead) > Npc->GetHearingRadius())
			{
				continue;
			}
			bInEarshot = true;
			const float Angle = VaesenNpc::AngleOffCentre(ViewLocation, ViewDirection, NpcHead);
			if (Angle <= LookAngle)
			{
				Sample.Sees.Emplace(Npc->GetNpcId(), Angle);
			}
		}
		if (!bInEarshot)
		{
			continue;
		}

		Sample.Sees.Sort([](const TPair<FString, float>& A, const TPair<FString, float>& B) { return A.Value < B.Value; });
		Near.Add(Player->GetVoiceIdentity());
		TArray<FGazeSample>& History = Gaze.FindOrAdd(Player->GetVoiceIdentity());
		History.Add(MoveTemp(Sample));
		History.RemoveAll([this, Now](const FGazeSample& Old) { return Now - Old.Time > GazeHistory; });
	}

	// Out of every NPC's earshot (or gone): where they look is nobody's business.
	for (auto It = Gaze.CreateIterator(); It; ++It)
	{
		if (!Near.Contains(It.Key()))
		{
			It.RemoveCurrent();
		}
	}
}

FString UVaesenNpcSubsystem::GetGuildId() const
{
	FString Guild;
	if (FParse::Value(FCommandLine::Get(), TEXT("Guild="), Guild) && !Guild.IsEmpty())
	{
		return Guild;
	}

	const FString Room = GetVoiceRoom();
	const int32 At = Room.Find(TEXT("guild-"), ESearchCase::CaseSensitive);
	return At == INDEX_NONE ? FString() : Room.Mid(At);
}

void UVaesenNpcSubsystem::SendReport()
{
	const UWorld* const World = GetWorld();
	const AGameStateBase* const GameState = World->GetGameState();
	const FString Room = GetVoiceRoom();
	if (!GameState || Room.IsEmpty())
	{
		return;
	}

	TArray<TSharedPtr<FJsonValue>> Npcs;
	for (TActorIterator<AVaesenBaseCharacter> It(World); It; ++It)
	{
		const AVaesenBaseCharacter* const Npc = *It;
		if (!Npc->IsNpc())
		{
			continue;
		}

		const FVector NpcHead = Npc->GetActorLocation() + VaesenNpc::HeadOffset;
		TArray<TSharedPtr<FJsonValue>> Hears;
		for (const APlayerState* PlayerState : GameState->PlayerArray)
		{
			const AVaesenPlayerState* const Player = Cast<AVaesenPlayerState>(PlayerState);
			const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
			if (!Pawn || Player->GetVoiceIdentity().IsEmpty())
			{
				continue;
			}

			const FVector Eyes = Pawn->GetActorLocation() + VaesenNpc::HeadOffset;
			const float Distance = FVector::Dist(Eyes, NpcHead);
			if (Distance > Npc->GetHearingRadius())
			{
				continue;
			}

			// The centre of the player's view, against where the NPC is in it.
			FVector ViewLocation;
			FVector ViewDirection;
			VaesenNpc::GetView(*Pawn, ViewLocation, ViewDirection);
			const bool bLooking = VaesenNpc::AngleOffCentre(ViewLocation, ViewDirection, NpcHead) <= LookAngle;

			const TSharedRef<FJsonObject> Heard = MakeShared<FJsonObject>();
			Heard->SetStringField(TEXT("identity"), Player->GetVoiceIdentity());
			Heard->SetBoolField(TEXT("looking"), bLooking);
			Heard->SetNumberField(TEXT("distance"), FMath::RoundToInt(Distance));
			Hears.Add(MakeShared<FJsonValueObject>(Heard));
		}

		const TSharedRef<FJsonObject> Entry = MakeShared<FJsonObject>();
		Entry->SetStringField(TEXT("id"), Npc->GetNpcId());
		Entry->SetArrayField(TEXT("hears"), Hears);
		Entry->SetArrayField(TEXT("holds"), VaesenNpc::Holdings(*Npc));

		// What it is doing, for an NPC with a routine. What it did lately only while someone can hear it: that is
		// when the director may need it, and the report stays small otherwise.
		const UVaesenNpcRoutineSubsystem* const Routines = World->GetSubsystem<UVaesenNpcRoutineSubsystem>();
		if (const TSharedPtr<FJsonObject> Activity = Routines ? Routines->Activity(Npc->GetNpcId(), !Hears.IsEmpty()) : nullptr)
		{
			Entry->SetObjectField(TEXT("activity"), Activity);
		}

		// What became of what the NPC did since the last report.
		TArray<FActionResult> Done;
		if (Results.RemoveAndCopyValue(Npc->GetNpcId(), Done))
		{
			TArray<TSharedPtr<FJsonValue>> Told;
			for (const FActionResult& Result : Done)
			{
				const TSharedRef<FJsonObject> One = MakeShared<FJsonObject>();
				One->SetNumberField(TEXT("n"), Result.Number);
				One->SetBoolField(TEXT("done"), Result.bDone);
				One->SetStringField(TEXT("why"), Result.WhyNot);
				Told.Add(MakeShared<FJsonValueObject>(One));
			}
			Entry->SetArrayField(TEXT("results"), Told);
		}
		Npcs.Add(MakeShared<FJsonValueObject>(Entry));
	}

	if (Npcs.IsEmpty())
	{
		return;
	}

	// Where each player near an NPC has been looking. The director matches it to what they say, by time.
	TArray<TSharedPtr<FJsonValue>> Players;
	for (const TPair<FString, TArray<FGazeSample>>& Player : Gaze)
	{
		TArray<TSharedPtr<FJsonValue>> Samples;
		for (const FGazeSample& Sample : Player.Value)
		{
			TArray<TSharedPtr<FJsonValue>> Sees;
			for (const TPair<FString, float>& Seen : Sample.Sees)
			{
				TArray<TSharedPtr<FJsonValue>> Pair;
				Pair.Add(MakeShared<FJsonValueString>(Seen.Key));
				Pair.Add(MakeShared<FJsonValueNumber>(FMath::RoundToFloat(Seen.Value * 10.0f) / 10.0f));
				Sees.Add(MakeShared<FJsonValueArray>(Pair));
			}
			const TSharedRef<FJsonObject> Entry = MakeShared<FJsonObject>();
			Entry->SetNumberField(TEXT("t"), Sample.Time);
			Entry->SetArrayField(TEXT("sees"), Sees);
			Samples.Add(MakeShared<FJsonValueObject>(Entry));
		}
		const TSharedRef<FJsonObject> Entry = MakeShared<FJsonObject>();
		Entry->SetStringField(TEXT("identity"), Player.Key);
		Entry->SetArrayField(TEXT("gaze"), Samples);
		Players.Add(MakeShared<FJsonValueObject>(Entry));
	}

	const TSharedRef<FJsonObject> Body = MakeShared<FJsonObject>();
	Body->SetNumberField(TEXT("now"), World->GetRealTimeSeconds());
	Body->SetArrayField(TEXT("npcs"), Npcs);
	Body->SetArrayField(TEXT("players"), Players);
	FString Json;
	FJsonSerializer::Serialize(Body, TJsonWriterFactory<>::Create(&Json));

	const TSharedRef<IHttpRequest, ESPMode::ThreadSafe> Request = FHttpModule::Get().CreateRequest();
	Request->SetVerb(TEXT("POST"));
	Request->SetURL(FString::Printf(TEXT("%s/instances/%s/report"), *DirectorUrl, *FGenericPlatformHttp::UrlEncode(Room)));
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetHeader(TEXT("X-Director-Key"), DirectorKey);
	Request->SetTimeout(5.0f);
	Request->SetContentAsString(Json);
	Request->OnProcessRequestComplete().BindUObject(this, &UVaesenNpcSubsystem::HandleReportResponse);
	bReportInFlight = true;
	Request->ProcessRequest();
}

void UVaesenNpcSubsystem::HandleReportResponse(FHttpRequestPtr Request, FHttpResponsePtr Response, bool bConnected)
{
	bReportInFlight = false;
	if (!bConnected || !Response || Response->GetResponseCode() != 200)
	{
		if (!bWarnedUnreachable)
		{
			bWarnedUnreachable = true;
			UE_LOG(LogVaesenNpc, Warning, TEXT("The NPC director at %s isn't answering (%d); NPCs stay mute until it does."), *DirectorUrl,
				Response ? Response->GetResponseCode() : 0);
		}
		return;
	}
	if (bWarnedUnreachable)
	{
		bWarnedUnreachable = false;
		UE_LOG(LogVaesenNpc, Log, TEXT("The NPC director at %s is answering."), *DirectorUrl);
	}

	TSharedPtr<FJsonObject> Root;
	if (!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Response->GetContentAsString()), Root) || !Root)
	{
		return;
	}

	Attending.Reset();
	const TArray<TSharedPtr<FJsonValue>>* Npcs = nullptr;
	if (Root->TryGetArrayField(TEXT("npcs"), Npcs))
	{
		for (const TSharedPtr<FJsonValue>& Value : *Npcs)
		{
			const TSharedPtr<FJsonObject>* Npc = nullptr;
			FString NpcId;
			FString Identity;
			if (!Value->TryGetObject(Npc) || !(*Npc)->TryGetStringField(TEXT("id"), NpcId))
			{
				continue;
			}
			if ((*Npc)->TryGetStringField(TEXT("attending"), Identity) && !Identity.IsEmpty())
			{
				Attending.Add(NpcId, Identity);
			}
			TakeAnswer(NpcId, **Npc);
		}
	}
}

void UVaesenNpcSubsystem::TakeAnswer(const FString& NpcId, const FJsonObject& Npc)
{
	// The director repeats an NPC's latest sentences, deeds and tells in every answer, numbered upwards from one
	// counter. What is new since the last answer is acted on.
	static const TCHAR* const Kinds[] = { TEXT("lines"), TEXT("actions"), TEXT("notices") };

	double Latest = 0.0;
	for (const TCHAR* Kind : Kinds)
	{
		const TArray<TSharedPtr<FJsonValue>>* Entries = nullptr;
		if (!Npc.TryGetArrayField(Kind, Entries))
		{
			continue;
		}
		for (const TSharedPtr<FJsonValue>& Value : *Entries)
		{
			const TSharedPtr<FJsonObject>* Entry = nullptr;
			double Number = 0.0;
			if (Value->TryGetObject(Entry) && (*Entry)->TryGetNumberField(TEXT("n"), Number))
			{
				Latest = FMath::Max(Latest, Number);
			}
		}
	}

	double* const Known = LastLine.Find(NpcId);
	if (!Known)
	{
		// First word of this NPC: what it said and did before this server was listening isn't acted on now.
		LastLine.Add(NpcId, Latest);
		return;
	}
	const double Last = *Known;
	if (Latest <= Last)
	{
		return;
	}
	*Known = Latest;

	AVaesenBaseCharacter* const Speaker = FindNpcByVoiceIdentity(GetWorld(), GetVoiceIdentity(NpcId));
	if (!Speaker)
	{
		return;
	}

	const auto ForEachNew = [&Npc, Last](const TCHAR* Kind, TFunctionRef<void(double, const FJsonObject&)> Do)
	{
		const TArray<TSharedPtr<FJsonValue>>* Entries = nullptr;
		if (!Npc.TryGetArrayField(Kind, Entries))
		{
			return;
		}
		for (const TSharedPtr<FJsonValue>& Value : *Entries)
		{
			const TSharedPtr<FJsonObject>* Entry = nullptr;
			double Number = 0.0;
			if (Value->TryGetObject(Entry) && (*Entry)->TryGetNumberField(TEXT("n"), Number) && Number > Last)
			{
				Do(Number, **Entry);
			}
		}
	};

	// What it says, for subtitles.
	FString Name;
	Npc.TryGetStringField(TEXT("name"), Name);
	ForEachNew(TEXT("lines"), [Speaker, &Name](double, const FJsonObject& Line)
	{
		FString Text;
		Line.TryGetStringField(TEXT("text"), Text);
		Speaker->MulticastSay(Name, Text);
	});

	// What it does. The director proposes; the world decides. What couldn't be done goes back to the director,
	// which lets the NPC cover for it, and is never shown to players.
	ForEachNew(TEXT("actions"), [this, Speaker, &NpcId](double Number, const FJsonObject& Action)
	{
		FString What;
		FString Item;
		FString To;
		Action.TryGetStringField(TEXT("do"), What);
		Action.TryGetStringField(TEXT("item"), Item);
		Action.TryGetStringField(TEXT("to"), To);

		FActionResult Result;
		Result.Number = Number;
		if (What == TEXT("give"))
		{
			Result.bDone = Give(*Speaker, Item, To, Result.WhyNot);
		}
		else
		{
			// Not something this server knows how to do: ignored, and said so.
			Result.WhyNot = TEXT("it isn't something you can do here");
		}
		UE_LOG(LogVaesenNpc, Log, TEXT("NPC '%s' %s %s to %s: %s"), *NpcId, *What, *Item, *To, Result.bDone ? TEXT("done") : *Result.WhyNot);
		Results.FindOrAdd(NpcId).Add(MoveTemp(Result));
	});

	// What one player noticed about it and the others didn't.
	const AGameStateBase* const GameState = GetWorld()->GetGameState();
	ForEachNew(TEXT("notices"), [GameState](double, const FJsonObject& Notice)
	{
		FString To;
		FString Text;
		if (!GameState || !Notice.TryGetStringField(TEXT("to"), To) || !Notice.TryGetStringField(TEXT("text"), Text) || Text.IsEmpty())
		{
			return;
		}
		for (const APlayerState* PlayerState : GameState->PlayerArray)
		{
			const AVaesenPlayerState* const Player = Cast<AVaesenPlayerState>(PlayerState);
			if (Player && Player->GetVoiceIdentity() == To)
			{
				if (AVaesenPlayerController* const Controller = Cast<AVaesenPlayerController>(Player->GetOwningController()))
				{
					Controller->ClientNotice(Text);
				}
				break;
			}
		}
	});
}

bool UVaesenNpcSubsystem::Give(AVaesenBaseCharacter& Npc, const FString& ItemId, const FString& Identity, FString& OutWhyNot) const
{
	const AVaesenPlayerCharacter* const Body = Cast<AVaesenPlayerCharacter>(&Npc);
	UVaesenInventoryComponent* const From = Body ? Body->GetInventory() : nullptr;
	UVaesenItem* Item = nullptr;
	if (From)
	{
		for (UVaesenItem* Held : From->GetSlots())
		{
			if (Held && VaesenNpc::ItemId(*Held) == ItemId)
			{
				Item = Held;
				break;
			}
		}
	}
	if (!Item)
	{
		OutWhyNot = TEXT("you no longer have it");
		return false;
	}
	if (Item->bQuestItem)
	{
		OutWhyNot = TEXT("it isn't yours to give away");
		return false;
	}

	const AGameStateBase* const GameState = GetWorld()->GetGameState();
	const AVaesenPlayerCharacter* Receiver = nullptr;
	if (GameState)
	{
		for (const APlayerState* PlayerState : GameState->PlayerArray)
		{
			const AVaesenPlayerState* const Player = Cast<AVaesenPlayerState>(PlayerState);
			if (Player && Player->GetVoiceIdentity() == Identity)
			{
				Receiver = Cast<AVaesenPlayerCharacter>(Player->GetPawn());
				break;
			}
		}
	}
	UVaesenInventoryComponent* const To = Receiver ? Receiver->GetInventory() : nullptr;
	if (!To)
	{
		OutWhyNot = TEXT("they are gone");
		return false;
	}
	if (FVector::Dist(Receiver->GetActorLocation(), Npc.GetActorLocation()) > GiveReach)
	{
		OutWhyNot = TEXT("they are standing too far away");
		return false;
	}

	// A new instance in the receiver's inventory, and one fewer here: an item belongs to the actor that holds it.
	if (To->TryAddItem(Item, 1).AmountGiven < 1)
	{
		OutWhyNot = TEXT("they have no room for it");
		return false;
	}
	From->RemoveItem(Item, 1);
	return true;
}

AActor* UVaesenNpcSubsystem::FindAttended(const FString& NpcId) const
{
	const AGameStateBase* const GameState = GetWorld()->GetGameState();
	const FString* const Identity = Attending.Find(NpcId);
	if (!GameState || !Identity || Identity->IsEmpty())
	{
		return nullptr;
	}
	for (const APlayerState* PlayerState : GameState->PlayerArray)
	{
		const AVaesenPlayerState* const Player = Cast<AVaesenPlayerState>(PlayerState);
		if (Player && Player->GetVoiceIdentity() == *Identity)
		{
			return Player->GetPawn();
		}
	}
	return nullptr;
}

void UVaesenNpcSubsystem::AttendTo(const FString& NpcId, AActor* Target)
{
	if (Target)
	{
		ToldToAttend.Add(NpcId, Target);
	}
	else
	{
		ToldToAttend.Remove(NpcId);
	}
}

void UVaesenNpcSubsystem::TurnNpcs(float DeltaTime)
{
	for (TActorIterator<AVaesenBaseCharacter> It(GetWorld()); It; ++It)
	{
		AVaesenBaseCharacter* const Npc = *It;
		if (!Npc->IsNpc())
		{
			continue;
		}

		const TWeakObjectPtr<AActor>* const ToldTo = ToldToAttend.Find(Npc->GetNpcId());
		AActor* const Target = ToldTo && ToldTo->IsValid() ? ToldTo->Get() : FindAttended(Npc->GetNpcId());
		// Looking at someone the moment they speak hides most of the wait for the answer.
		Npc->SetLookTarget(Target);
		if (!Target || Npc->GetVelocity().Size2D() > 5.0)
		{
			TurnedAwayFor.Remove(Npc->GetNpcId());
			continue;
		}

		// The eyes and head do it (UVaesenNpcAnimInstance). The body comes round when that is too far for them, and
		// after a while when it is merely uncomfortable. It is turned at once; what is seen of it steps round.
		const float Yaw = (float)(Target->GetActorLocation() - Npc->GetActorLocation()).Rotation().Yaw;
		const float Off = FMath::Abs(FMath::FindDeltaAngleDegrees((float)Npc->GetActorRotation().Yaw, Yaw));
		float& For = TurnedAwayFor.FindOrAdd(Npc->GetNpcId());
		For = Off > TurnBodyLaterAngle ? For + DeltaTime : 0.0f;
		if (Off > TurnBodyAngle || For > TurnBodyLaterSeconds)
		{
			For = 0.0f;
			Npc->SetActorRotation(FRotator(0.0, Yaw, 0.0));
		}
	}
}
