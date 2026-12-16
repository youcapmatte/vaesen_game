#pragma once

#include "CoreMinimal.h"
#include "Math/RandomStream.h"
#include "Npc/VaesenNpcPaths.h"
#include "Subsystems/WorldSubsystem.h"
#include "World/VaesenItemPile.h"
#include "VaesenNpcRoutineSubsystem.generated.h"

class AVaesenBaseCharacter;
class FJsonObject;
class UVaesenAffordanceComponent;

/** One thing to do in a routine: use an object that offers it, or just be at home doing something. */
USTRUCT()
struct FVaesenNpcRoutineStep
{
	GENERATED_BODY()

	/** The kind of affordance to use, e.g. "take-book": the nearest one that can be used now. None: stay at home. */
	UPROPERTY(Config)
	FName Affordance;

	/** Without an affordance: what they are doing, "looking over the shelves". Goes to the AI, so nothing secret. */
	UPROPERTY(Config)
	FString Doing;

	/** Without an affordance: for how long (seconds), give or take a quarter. */
	UPROPERTY(Config)
	float Seconds = 8.0f;
};

/** What someone of an occupation does, over and over. A step that can't be done now is passed over. */
USTRUCT()
struct FVaesenNpcRoutine
{
	GENERATED_BODY()

	UPROPERTY(Config)
	FName Id;

	UPROPERTY(Config)
	TArray<FVaesenNpcRoutineStep> Steps;
};

/** An NPC with a routine, and where. */
USTRUCT()
struct FVaesenNpcWorker
{
	GENERATED_BODY()

	UPROPERTY(Config)
	FString NpcId;

	/** Only in maps whose name contains this. */
	UPROPERTY(Config)
	FString Map;

	UPROPERTY(Config)
	FName Routine;

	/** The marker they work around, "place:hub-library". */
	UPROPERTY(Config)
	FName Home;

	/** How far from it they look for things to use (cm). */
	UPROPERTY(Config)
	float Radius = 900.0f;
};

/** A pile the server puts in the world when it starts, until piles are placed in maps. */
USTRUCT()
struct FVaesenItemPileSpawn
{
	GENERATED_BODY()

	/** Only in maps whose name contains this. */
	UPROPERTY(Config)
	FString Map;

	/** The marker it is put by. */
	UPROPERTY(Config)
	FName Place;

	/** From that marker, in its own directions (cm). */
	UPROPERTY(Config)
	FVector Offset = FVector::ZeroVector;

	/** Which way its user's side faces, from the way the marker faces (degrees). */
	UPROPERTY(Config)
	float Yaw = 0.0f;

	UPROPERTY(Config)
	FVaesenItemPileSetup Pile;
};

/**
 * What NPCs do with the objects around them (Docs/NPC-Affordances.md). On the server only.
 *
 * Each worker goes through the steps of its routine: walks to an object that offers what the step asks for, does it,
 * and goes on. Nothing here knows what a librarian is: the routine is data, and the objects say what can be done with
 * them (UVaesenAffordanceComponent). It stops for a conversation and takes the work up again after it.
 *
 * Not in maps with a case: there UVaesenNpcBehaviourSubsystem moves people by their schedules, and only one of the two
 * may move an NPC. No model is asked anything: what happens here costs nothing in AI.
 */
UCLASS(Config = Game)
class VAESENGAME_API UVaesenNpcRoutineSubsystem : public UTickableWorldSubsystem
{
	GENERATED_BODY()

public:
	virtual bool DoesSupportWorldType(const EWorldType::Type WorldType) const override;
	virtual void OnWorldBeginPlay(UWorld& InWorld) override;
	virtual void Tick(float DeltaTime) override;
	virtual TStatId GetStatId() const override { RETURN_QUICK_DECLARE_CYCLE_STAT(UVaesenNpcRoutineSubsystem, STATGROUP_Tickables); }

	/** One line per worker: what it is doing and what comes next, for the log ("Vaesen.Npc.Routine"). */
	TArray<FString> Describe() const;

	/**
	 * What this NPC is doing, for the report to the NPC director (Docs/NPC-Affordances.md, sections 3 and 4): "now",
	 * "next", the piles around it ("around"), and with bWithRecord what it has done lately ("record", each with the
	 * time on the report's clock). Null for an NPC without a routine here.
	 */
	TSharedPtr<FJsonObject> Activity(const FString& NpcId, bool bWithRecord) const;

	/** How many things done each NPC keeps, newest last. */
	static constexpr int32 RecordKept = 40;

protected:
	UPROPERTY(Config)
	TArray<FVaesenNpcRoutine> Routines;

	UPROPERTY(Config)
	TArray<FVaesenNpcWorker> Workers;

	UPROPERTY(Config)
	TArray<FVaesenItemPileSpawn> Piles;

	/** How fast they walk at their work (cm/s). */
	UPROPERTY(Config)
	float WalkSpeed = 150.0f;

	/** Someone who has made no headway for this long (seconds) is put where they were going. */
	UPROPERTY(Config)
	float StuckSeconds = 15.0f;

	/** How long after a conversation they go on with their work (seconds). */
	UPROPERTY(Config)
	float LingerSeconds = 5.0f;

private:
	enum class EPhase : uint8
	{
		/** Between two steps. */
		Choosing,
		Walking,
		Doing
	};

	struct FWork
	{
		FVaesenNpcWorker Worker;
		const FVaesenNpcRoutine* Routine = nullptr;
		FVector Home = FVector::ZeroVector;
		float HomeYaw = 0.0f;
		TWeakObjectPtr<AVaesenBaseCharacter> Npc;
		EPhase Phase = EPhase::Choosing;
		int32 Step = INDEX_NONE;
		/** What the step uses; null for a step at home. */
		TWeakObjectPtr<UVaesenAffordanceComponent> Using;
		FString Doing;
		TArray<FVector> Route;
		FVector Spot = FVector::ZeroVector;
		float Yaw = 0.0f;
		/** How long the step still takes once there, or until something is chosen again (seconds). */
		float Left = 0.0f;
		/** How long they still stand by after a conversation (seconds). */
		float Linger = 0.0f;
		/** How long they have come no nearer, and the nearest they were (seconds, cm). */
		float NoHeadway = 0.0f;
		double Nearest = 0.0;
		/** The same NPC varies its times the same way every run (BH-015). */
		FRandomStream Random;
		/** What it has done lately, newest last: when (the report's clock, seconds) and what. */
		TArray<TPair<double, FString>> Record;
	};

	bool IsServer() const;
	void SpawnPiles();
	void FindWorkers();
	void Work(FWork& Work, float DeltaTime);
	void Choose(FWork& Work);
	void Arrive(FWork& Work);
	void Finish(FWork& Work);
	/** The nearest object around the worker's home that offers Kind; only one it can use now, unless bAny. */
	UVaesenAffordanceComponent* FindAffordance(const FWork& Work, FName Kind, bool bAny) const;
	/** Whether a place is in the worker's room: near its home, on the same floor. */
	bool IsAround(const FWork& Work, const FVector& At) const;
	/** What the next step will be, in words. */
	FString NextDoing(const FWork& Work) const;

	FVaesenNpcPaths Paths;
	TArray<FWork> Works;
};
