#include "Npc/VaesenNpcRoutineSubsystem.h"

#include "Characters/VaesenBaseCharacter.h"
#include "Dom/JsonObject.h"
#include "Dom/JsonValue.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "HAL/IConsoleManager.h"
#include "Npc/VaesenAffordanceComponent.h"
#include "Npc/VaesenNpcBehaviourSubsystem.h"
#include "Npc/VaesenNpcSubsystem.h"
#include "UObject/Package.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenNpcRoutine, Log, All);

// "Vaesen.Npc.Routine" in the server's console: what everyone with a routine is doing.
static FAutoConsoleCommandWithWorld GVaesenNpcRoutineCommand(
	TEXT("Vaesen.Npc.Routine"),
	TEXT("Logs what each NPC with a routine is doing and what comes next (server)."),
	FConsoleCommandWithWorldDelegate::CreateLambda([](UWorld* World)
	{
		if (const UVaesenNpcRoutineSubsystem* const Routines = World ? World->GetSubsystem<UVaesenNpcRoutineSubsystem>() : nullptr)
		{
			for (const FString& Line : Routines->Describe())
			{
				UE_LOG(LogVaesenNpcRoutine, Display, TEXT("%s"), *Line);
			}
		}
	}));

bool UVaesenNpcRoutineSubsystem::DoesSupportWorldType(const EWorldType::Type WorldType) const
{
	return WorldType == EWorldType::Game || WorldType == EWorldType::PIE;
}

bool UVaesenNpcRoutineSubsystem::IsServer() const
{
	// As UVaesenNpcSubsystem, which puts the NPCs in the world: there are none when playing standalone.
	const UWorld* const World = GetWorld();
	return World && (World->GetNetMode() == NM_DedicatedServer || World->GetNetMode() == NM_ListenServer);
}

void UVaesenNpcRoutineSubsystem::OnWorldBeginPlay(UWorld& InWorld)
{
	Super::OnWorldBeginPlay(InWorld);
	if (IsServer())
	{
		Paths.Read(InWorld);
		SpawnPiles();
		FindWorkers();
	}
}

void UVaesenNpcRoutineSubsystem::SpawnPiles()
{
	const FString MapName = GetWorld()->GetOutermost()->GetName();
	for (const FVaesenItemPileSpawn& Spawn : Piles)
	{
		if (Spawn.Map.IsEmpty() || !MapName.Contains(Spawn.Map))
		{
			continue;
		}
		const FVaesenNpcMarker* const Marker = Paths.FindMarker(Spawn.Place);
		if (!Marker)
		{
			UE_LOG(LogVaesenNpcRoutine, Warning, TEXT("'%s' has no place: nothing in the map is tagged '%s'."), *Spawn.Pile.Name, *Spawn.Place.ToString());
			continue;
		}

		const FTransform Where(FRotator(0.0, Marker->Yaw + Spawn.Yaw, 0.0), Marker->Location + FRotator(0.0, Marker->Yaw, 0.0).RotateVector(Spawn.Offset));
		if (AVaesenItemPile* const Pile = GetWorld()->SpawnActorDeferred<AVaesenItemPile>(AVaesenItemPile::StaticClass(), Where, nullptr, nullptr,
			ESpawnActorCollisionHandlingMethod::AlwaysSpawn))
		{
			Pile->SetUp(Spawn.Pile);
			Pile->FinishSpawning(Where);
			UE_LOG(LogVaesenNpcRoutine, Log, TEXT("'%s' (%d) is at %s."), *Spawn.Pile.Name, Spawn.Pile.Count, *Where.GetLocation().ToCompactString());
		}
	}
}

void UVaesenNpcRoutineSubsystem::FindWorkers()
{
	const UVaesenNpcBehaviourSubsystem* const Behaviour = GetWorld()->GetSubsystem<UVaesenNpcBehaviourSubsystem>();
	if (Behaviour && Behaviour->HasCase())
	{
		return;
	}

	const FString MapName = GetWorld()->GetOutermost()->GetName();
	for (const FVaesenNpcWorker& Worker : Workers)
	{
		if (Worker.Map.IsEmpty() || !MapName.Contains(Worker.Map))
		{
			continue;
		}
		const FVaesenNpcRoutine* const Routine = Routines.FindByPredicate([&Worker](const FVaesenNpcRoutine& Known) { return Known.Id == Worker.Routine; });
		const FVaesenNpcMarker* const Home = Paths.FindMarker(Worker.Home);
		if (!Routine || Routine->Steps.IsEmpty() || !Home)
		{
			UE_LOG(LogVaesenNpcRoutine, Warning, TEXT("'%s' has no work: no routine '%s', or nothing in the map is tagged '%s'."), *Worker.NpcId,
				*Worker.Routine.ToString(), *Worker.Home.ToString());
			continue;
		}

		FWork& Work = Works.AddDefaulted_GetRef();
		Work.Worker = Worker;
		Work.Routine = Routine;
		Work.Home = Home->Location;
		Work.HomeYaw = Home->Yaw;
		Work.Random.Initialize(GetTypeHash(Worker.NpcId));
	}
}

void UVaesenNpcRoutineSubsystem::Tick(float DeltaTime)
{
	Super::Tick(DeltaTime);
	for (FWork& Each : Works)
	{
		Work(Each, DeltaTime);
	}
}

void UVaesenNpcRoutineSubsystem::Work(FWork& Work, float DeltaTime)
{
	AVaesenBaseCharacter* Npc = Work.Npc.Get();
	if (!Npc)
	{
		// Not put in the world yet, or a new one in place of one that is gone: it begins again.
		Npc = UVaesenNpcSubsystem::FindNpcByVoiceIdentity(GetWorld(), UVaesenNpcSubsystem::GetVoiceIdentity(Work.Worker.NpcId));
		if (!Npc)
		{
			return;
		}
		Work.Npc = Npc;
		Work.Phase = EPhase::Choosing;
		Work.Using.Reset();
		Work.Left = 0.0f;
		if (UCharacterMovementComponent* const Movement = Npc->GetCharacterMovement())
		{
			Movement->MaxWalkSpeed = WalkSpeed;
		}
	}

	// A conversation comes first: stop, and let the talking side turn it to the speaker (BH-080).
	const UVaesenNpcSubsystem* const Talk = GetWorld()->GetSubsystem<UVaesenNpcSubsystem>();
	if (Talk && Talk->IsInConversation(Work.Worker.NpcId))
	{
		if (Work.Linger <= 0.0f)
		{
			UE_LOG(LogVaesenNpcRoutine, Log, TEXT("'%s' stops for a conversation: %s."), *Work.Worker.NpcId, Work.Doing.IsEmpty() ? TEXT("nothing to do") : *Work.Doing);
		}
		// Talk again within the linger, and it is still the same pause.
		Work.Linger = LingerSeconds;
		return;
	}
	if (Work.Linger > 0.0f)
	{
		Work.Linger -= DeltaTime;
		if (Work.Linger <= 0.0f)
		{
			UE_LOG(LogVaesenNpcRoutine, Log, TEXT("'%s' goes back to: %s."), *Work.Worker.NpcId, Work.Doing.IsEmpty() ? TEXT("nothing to do") : *Work.Doing);
			if (Work.Phase == EPhase::Doing)
			{
				// Back to what it was at: the conversation turned it away.
				Npc->SetActorRotation(FRotator(0.0, Work.Yaw, 0.0));
			}
		}
		return;
	}

	switch (Work.Phase)
	{
	case EPhase::Choosing:
		Work.Left -= DeltaTime;
		if (Work.Left <= 0.0f)
		{
			Choose(Work);
		}
		break;

	case EPhase::Walking:
	{
		FVaesenNpcPaths::Follow(*Npc, Work.Route);
		if (Work.Route.IsEmpty())
		{
			Arrive(Work);
			break;
		}

		// Headway is measured to the next point on the way, so a long walk is not taken for being stuck.
		const double Distance = FVector::Dist2D(Npc->GetActorLocation(), Work.Route[0]) + 100000.0 * Work.Route.Num();
		Work.NoHeadway += DeltaTime;
		if (Distance < Work.Nearest - 20.0)
		{
			Work.Nearest = Distance;
			Work.NoHeadway = 0.0f;
		}
		else if (Work.NoHeadway > StuckSeconds)
		{
			UE_LOG(LogVaesenNpcRoutine, Warning, TEXT("'%s' could not walk to %s (%.1f m from it); put there."), *Work.Worker.NpcId, *Work.Spot.ToCompactString(),
				FVector::Dist2D(Npc->GetActorLocation(), Work.Spot) / 100.0);
			Npc->TeleportTo(FVector(Work.Spot.X, Work.Spot.Y, Npc->GetActorLocation().Z), FRotator(0.0, Work.Yaw, 0.0), false, true);
			Work.Route.Reset();
			Arrive(Work);
		}
		break;
	}

	case EPhase::Doing:
		Work.Left -= DeltaTime;
		if (Work.Left <= 0.0f)
		{
			Finish(Work);
		}
		break;
	}
}

UVaesenAffordanceComponent* UVaesenNpcRoutineSubsystem::FindAffordance(const FWork& Work, FName Kind, bool bAny) const
{
	const AVaesenBaseCharacter* const Npc = Work.Npc.Get();
	UVaesenAffordanceComponent* Best = nullptr;
	double BestDistance = TNumericLimits<double>::Max();
	if (!Npc || Kind.IsNone())
	{
		return Best;
	}

	for (TObjectIterator<UVaesenAffordanceComponent> It; It; ++It)
	{
		if (It->GetWorld() != GetWorld() || !It->IsRegistered() || It->Kind != Kind)
		{
			continue;
		}
		const FVector At = It->GetComponentLocation();
		if (!IsAround(Work, At) || !(bAny || It->CanPerform(*Npc)))
		{
			continue;
		}
		const double Distance = FVector::DistSquared2D(At, Npc->GetActorLocation());
		if (Distance < BestDistance)
		{
			BestDistance = Distance;
			Best = *It;
		}
	}
	return Best;
}

bool UVaesenNpcRoutineSubsystem::IsAround(const FWork& Work, const FVector& At) const
{
	// In the same room: not what is on the floor above or below.
	return FVector::Dist2D(At, Work.Home) <= Work.Worker.Radius && FMath::Abs(At.Z - Work.Home.Z) <= 250.0;
}

void UVaesenNpcRoutineSubsystem::Choose(FWork& Work)
{
	AVaesenBaseCharacter& Npc = *Work.Npc;
	const TArray<FVaesenNpcRoutineStep>& Steps = Work.Routine->Steps;
	for (int32 Ahead = 1; Ahead <= Steps.Num(); ++Ahead)
	{
		const int32 Index = (FMath::Max(Work.Step, -1) + Ahead) % Steps.Num();
		const FVaesenNpcRoutineStep& Step = Steps[Index];
		if (Step.Affordance.IsNone())
		{
			Work.Using.Reset();
			Work.Doing = Step.Doing;
			Work.Spot = Work.Home;
			Work.Yaw = Work.HomeYaw;
			Work.Left = Step.Seconds;
		}
		else
		{
			UVaesenAffordanceComponent* const Affordance = FindAffordance(Work, Step.Affordance, false);
			if (!Affordance || !Affordance->Reserve(Npc))
			{
				continue;
			}
			Work.Using = Affordance;
			Work.Doing = Affordance->Doing;
			Work.Spot = Affordance->GetComponentLocation();
			Work.Yaw = (float)Affordance->GetComponentRotation().Yaw;
			Work.Left = Affordance->Seconds;
		}

		Work.Left *= Work.Random.FRandRange(0.75f, 1.25f);
		Work.Step = Index;
		Work.Phase = EPhase::Walking;
		Work.Route = Paths.FindRoute(Npc.GetActorLocation(), Work.Spot);
		Work.NoHeadway = 0.0f;
		Work.Nearest = TNumericLimits<double>::Max();
		UE_LOG(LogVaesenNpcRoutine, Verbose, TEXT("'%s' goes for: %s."), *Work.Worker.NpcId, *Work.Doing);
		return;
	}

	// Nothing to be done now: it stays where it is and looks again in a while.
	Work.Doing.Reset();
	Work.Left = 5.0f;
}

void UVaesenNpcRoutineSubsystem::Arrive(FWork& Work)
{
	// What it came for may be gone by now: a player can have taken the last one.
	const bool bUses = !Work.Routine->Steps[Work.Step].Affordance.IsNone();
	if (bUses && !(Work.Using.IsValid() && Work.Using->CanPerform(*Work.Npc)))
	{
		Finish(Work);
		return;
	}
	Work.Phase = EPhase::Doing;
	Work.Npc->SetActorRotation(FRotator(0.0, Work.Yaw, 0.0));
}

void UVaesenNpcRoutineSubsystem::Finish(FWork& Work)
{
	if (!Work.Routine->Steps[Work.Step].Affordance.IsNone())
	{
		UVaesenAffordanceComponent* const Affordance = Work.Using.Get();
		const bool bDone = Affordance && Work.Phase == EPhase::Doing && Affordance->Perform(*Work.Npc);
		if (Affordance)
		{
			Affordance->Release(*Work.Npc);
		}
		UE_LOG(LogVaesenNpcRoutine, Log, TEXT("'%s' %s: %s."), *Work.Worker.NpcId, bDone ? TEXT("has finished") : TEXT("could not go on with"), *Work.Doing);
		if (bDone && !Affordance->Done.IsEmpty())
		{
			// On the clock the report to the director uses, so it can tell what happened while someone was away.
			Work.Record.Emplace(GetWorld()->GetRealTimeSeconds(), Affordance->Done);
			if (Work.Record.Num() > RecordKept)
			{
				Work.Record.RemoveAt(0, Work.Record.Num() - RecordKept);
			}
		}
	}
	Work.Using.Reset();
	Work.Phase = EPhase::Choosing;
	Work.Left = Work.Random.FRandRange(0.3f, 1.2f);
}

FString UVaesenNpcRoutineSubsystem::NextDoing(const FWork& Work) const
{
	const FVaesenNpcRoutineStep& Next = Work.Routine->Steps[(FMath::Max(Work.Step, -1) + 1) % Work.Routine->Steps.Num()];
	const UVaesenAffordanceComponent* const Affordance = FindAffordance(Work, Next.Affordance, true);
	return Affordance ? Affordance->Doing : Next.Doing;
}

TArray<FString> UVaesenNpcRoutineSubsystem::Describe() const
{
	TArray<FString> Lines;
	for (const FWork& Work : Works)
	{
		if (!Work.Npc.IsValid() || Work.Step == INDEX_NONE)
		{
			Lines.Add(FString::Printf(TEXT("%s: not at work"), *Work.Worker.NpcId));
			continue;
		}
		Lines.Add(FString::Printf(TEXT("%s: %s%s; next: %s; %d done kept"), *Work.Worker.NpcId, Work.Doing.IsEmpty() ? TEXT("nothing to do") : *Work.Doing,
			Work.Phase == EPhase::Walking ? TEXT(" (on the way)") : TEXT(""), *NextDoing(Work), Work.Record.Num()));
	}
	return Lines;
}

TSharedPtr<FJsonObject> UVaesenNpcRoutineSubsystem::Activity(const FString& NpcId, bool bWithRecord) const
{
	const FWork* const Work = Works.FindByPredicate([&NpcId](const FWork& Each) { return Each.Worker.NpcId == NpcId; });
	if (!Work || !Work->Npc.IsValid())
	{
		return nullptr;
	}

	const TSharedRef<FJsonObject> Activity = MakeShared<FJsonObject>();
	// Empty: between two things, or nothing can be done just now.
	Activity->SetStringField(TEXT("now"), Work->Doing);
	Activity->SetBoolField(TEXT("walking"), Work->Phase == EPhase::Walking);
	// Put down for a conversation, or just after one.
	Activity->SetBoolField(TEXT("paused"), Work->Linger > 0.0f);
	Activity->SetStringField(TEXT("next"), NextDoing(*Work));

	// What the room looks like, which is the truth whatever anyone says: the AI must not claim the pile is full.
	TArray<TSharedPtr<FJsonValue>> Around;
	for (TActorIterator<AVaesenItemPile> It(GetWorld()); It; ++It)
	{
		if (IsAround(*Work, It->GetActorLocation()) && !It->GetPileName().IsEmpty())
		{
			const TSharedRef<FJsonObject> Pile = MakeShared<FJsonObject>();
			Pile->SetStringField(TEXT("name"), It->GetPileName());
			Pile->SetNumberField(TEXT("count"), It->GetCount());
			Pile->SetNumberField(TEXT("capacity"), It->GetCapacity());
			Around.Add(MakeShared<FJsonValueObject>(Pile));
		}
	}
	Activity->SetArrayField(TEXT("around"), Around);

	if (bWithRecord)
	{
		TArray<TSharedPtr<FJsonValue>> Record;
		for (const TPair<double, FString>& Done : Work->Record)
		{
			const TSharedRef<FJsonObject> Entry = MakeShared<FJsonObject>();
			Entry->SetNumberField(TEXT("t"), FMath::RoundToDouble(Done.Key * 10.0) / 10.0);
			Entry->SetStringField(TEXT("done"), Done.Value);
			Record.Add(MakeShared<FJsonValueObject>(Entry));
		}
		Activity->SetArrayField(TEXT("record"), Record);
	}
	return Activity;
}
