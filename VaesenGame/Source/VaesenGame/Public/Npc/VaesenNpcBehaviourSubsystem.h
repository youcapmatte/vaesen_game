#pragma once

#include "CoreMinimal.h"
#include "Interfaces/IHttpRequest.h"
#include "Subsystems/WorldSubsystem.h"
#include "VaesenNpcBehaviourSubsystem.generated.h"

class AVaesenBaseCharacter;
class AVaesenPlayerController;

/** The case whose people live in a map, until the game server is told which case a session plays. */
USTRUCT()
struct FVaesenNpcCase
{
	GENERATED_BODY()

	/** Only in maps whose name contains this (e.g. "L_Gruvbo"). */
	UPROPERTY(Config)
	FString Map;

	/** Whose run of the case it is when the instance is no guild's (testing): a guild's instance plays the guild's run. */
	UPROPERTY(Config)
	FString SocietyId;

	UPROPERTY(Config)
	FString MysteryId;
};

/**
 * What NPCs do between conversations (Docs/NPC-Behaviour-Requirements.md, v1). On the server only:
 *
 * - Reads the world's clock and the week of everyone in the map's case from the API. The engine owns both: this
 *   never runs a clock of its own and never decides where the case needs someone.
 * - Walks each NPC to the place its schedule gives for the time of day, and keeps it there, moving about a little.
 *   A place is an actor in the map tagged "place:<affordance or place id>" (Scripts/Editor/CreateGruvboGreybox.py).
 *   They walk by the map's waypoints: actors tagged "way:<id>" with a "to:<id>" tag for each waypoint they lead to.
 *   A place's "at:<id>" tag names the waypoint it is entered from. No navigation mesh is used.
 * - Stops an NPC while it is in a conversation, and sends it on its way after.
 * - After a skip of the clock, puts everyone where they would be and does not walk them there.
 * - Lets players find the clues of the case that no person tells (a trace, a document). A player who stays at a
 *   clue's place for a few seconds has looked: the server asks the API whether it can be found now, and if so shows
 *   that player what they see (as a notice, like a subtitle) and the engine records it. There are no dice yet:
 *   where a clue takes a roll to find, searching the spot for longer stands in for the roll succeeding.
 *
 * - Lets the case's beats happen: every BeatInterval it tells the engine which places have a player at them. The
 *   engine decides what happens (the run's tension and the time of day) and records it; a beat that happens where
 *   players are is shown to those players as a notice.
 *
 * - Lets the players end the case. The engine says which deeds of the case's ways to end it the players know enough
 *   to see; they are listed in the notes, and a player who chooses one carries it out where they stand. The engine
 *   decides whether it is done (the place, the time of day, the order). The people a deed is done by or before are
 *   put at its place for it: getting them to come is not played yet. The last deed of one way ends the case, and
 *   every player is shown how.
 *
 * - Frightens. When players have seen a beat happen or one of them has found a clue, the engine is told who saw it.
 *   Where that is one of the case's Fear moments it rolls for each of them against their Willpower (once per moment),
 *   and says who held and who broke. Each is told their roll; who broke runs from the place for some seconds, and the
 *   player cannot steer them meanwhile (AVaesenPlayerController::ClientFlee).
 *
 * The run of the case is the guild's whose instance this is (UVaesenNpcSubsystem::GetGuildId).
 *
 * An NPC that cannot reach its place by walking (no path, or stuck) is put there: the case depends on where people
 * are, so being there comes before how they got there. That is logged.
 *
 * This is plain C++ and not a State Tree, which the specification names (BH-001): the tasks are the same three
 * (walk to, stay, next block), and they can move into a State Tree when one is authored in the editor.
 */
UCLASS(Config = Game)
class VAESENGAME_API UVaesenNpcBehaviourSubsystem : public UTickableWorldSubsystem
{
	GENERATED_BODY()

public:
	virtual bool DoesSupportWorldType(const EWorldType::Type WorldType) const override;
	virtual void OnWorldBeginPlay(UWorld& InWorld) override;
	virtual void Tick(float DeltaTime) override;
	virtual TStatId GetStatId() const override { RETURN_QUICK_DECLARE_CYCLE_STAT(UVaesenNpcBehaviourSubsystem, STATGROUP_Tickables); }

	/** The in-world time as the server last worked it out: minutes since midnight, and the weekday. */
	bool GetClock(double& OutMinute, FString& OutWeekday) const;

	/**
	 * Server: the players' notes for this map's case, from the engine. False when the map has no case; otherwise
	 * OnDone is called once with the case's title and one line per thing learned (or with what went wrong).
	 */
	bool FetchNotes(TFunction<void(const FString& Title, const TArray<FString>& Lines, const TArray<FString>& DeedIds, const TArray<FString>& DeedLabels)> OnDone);

	/**
	 * Server: Player carries out a deed towards ending the case, where they stand. The engine decides; the player is
	 * told why not, or everyone is told it is done, and how the case ended if that was the last of it.
	 */
	void DoDeed(AVaesenPlayerController& Player, const FString& DeedId);

	/** One line per NPC: where it is going and why, for the log and the debug overlay. */
	TArray<FString> Describe() const;

protected:
	UPROPERTY(Config)
	TArray<FVaesenNpcCase> Cases;

	/** How often the clock is read from the API (seconds). Between reads it is carried forward at its own rate. */
	UPROPERTY(Config)
	float ClockInterval = 5.0f;

	/** How often each NPC's task is looked at (seconds). */
	UPROPERTY(Config)
	float ThinkInterval = 1.0f;

	/** How fast NPCs walk (cm/s). */
	UPROPERTY(Config)
	float WalkSpeed = 190.0f;

	/** How near its place an NPC counts as there (cm). */
	UPROPERTY(Config)
	float ArriveDistance = 130.0f;

	/** An NPC that has made no headway for this long (real seconds) is put at its place. */
	UPROPERTY(Config)
	float StuckSeconds = 25.0f;

	/** How long after a conversation an NPC waits before it walks on (seconds). */
	UPROPERTY(Config)
	float LingerSeconds = 5.0f;

	/** How often the engine is asked whether a beat of the case happens now (seconds). */
	UPROPERTY(Config)
	float BeatInterval = 10.0f;

	/** How near a place's marker a player counts as being at that place (cm). */
	UPROPERTY(Config)
	float PlaceRadius = 3000.0f;

	/** How near a clue's place a player must be to look for it (cm). */
	UPROPERTY(Config)
	float ClueRadius = 350.0f;

	/** How long they must stay there to see what is plainly there (seconds). */
	UPROPERTY(Config)
	float ClueSeconds = 3.0f;

	/** Other players within this of someone who is frightened steady them: each makes the Fear check a little easier (cm). */
	UPROPERTY(Config)
	float CompanionRadius = 1000.0f;

	/** How long people brought to a place for a deed stay there before they go about their day again (seconds). */
	UPROPERTY(Config)
	float CalledSeconds = 120.0f;

	/** How long they must stay to find what takes a roll: searching stands in for the roll until there are dice. */
	UPROPERTY(Config)
	float SearchSeconds = 10.0f;

private:
	struct FStretch
	{
		int32 From = 0;
		int32 To = 0;
		FString Activity;
		FString PlaceId;
		FString AffordanceId;
		bool bCommitment = false;
	};

	struct FPerson
	{
		/** By weekday. */
		TMap<FString, TArray<FStretch>> Days;
	};

	struct FTask
	{
		/** The tag of the marker it is bound for, "place:farm-kitchen". */
		FName Target;
		FVector Spot = FVector::ZeroVector;
		float Yaw = 0.0f;
		bool bThere = false;
		bool bCommitment = false;
		FString Activity;
		/** When it last got nearer (world seconds), and how far it then had to go. */
		double ProgressAt = 0.0;
		double ProgressDistance = 0.0;
		/** Not to move before this (world seconds): a conversation just ended. */
		double HoldUntil = 0.0;
		/** When it next moves about at its place (world seconds). */
		double WanderAt = 0.0;
		bool bInConversation = false;
		/** Not to go about its day before this (world seconds): it was brought somewhere for a deed. */
		double CalledUntil = 0.0;
		/** The points still to pass on the way, in order; the last is the spot itself. */
		TArray<FVector> Route;
		/** The waypoint the place it is at, or last left, is entered from. */
		FName Node;
		TWeakObjectPtr<AVaesenBaseCharacter> Npc;
	};

	/** A clue of the case that no person tells. */
	struct FClue
	{
		FString ChannelId;
		FString PlaceId;
		FString AffordanceId;
		TArray<FString> Rolls;
	};

	/** One player's looking at one clue. */
	struct FLook
	{
		float Stayed = 0.0f;
		double AskAgainAt = 0.0;
		bool bAsking = false;
		bool bSeen = false;
	};

	/** A marker in the map: where it is, which way it faces, and the waypoint it is entered from. */
	struct FMarker
	{
		FVector Location = FVector::ZeroVector;
		float Yaw = 0.0f;
		FName Node;
	};

	bool IsServer() const;
	const FVaesenNpcCase* FindCase() const;
	/** Whose run of the case this instance plays: its guild's, or the case's own SocietyId where it is nobody's. */
	FString SocietyOf(const FVaesenNpcCase& Case) const;
	/** "<api>/api/behaviour/<society>/cases/<mystery>/<What>" for this map's case. */
	FString CaseUrl(const FVaesenNpcCase& Case, const TCHAR* What) const;
	/** Puts these cast members at a place of the map for a deed, and keeps them there a while. */
	void BringTo(const TArray<FString>& CastIds, const FString& PlaceId, const FString& AffordanceId);
	void FetchCase();
	void FetchClock();
	void TakeClock(const TSharedPtr<class FJsonObject>& Clock);
	void Think();
	const FStretch* FindStretch(const FString& NpcId, double Minute, const FString& Weekday) const;
	bool FindPlace(const FStretch& Stretch, const FString& NpcId, FName& OutTag, FVector& OutSpot, float& OutYaw, FName& OutNode);
	void ReadMap();
	/** The waypoints to pass from one to another, both included; empty when there is no way. */
	TArray<FVector> FindWay(FName From, FName To) const;
	FName NearestNode(const FVector& Location) const;
	void Walk(float DeltaTime);
	void LookForClues();
	/** The place of the level a point is at, or an empty string where it is at none. */
	FString PlaceAt(const FVector& Location) const;
	void AskForBeats();
	void AskForClue(class AVaesenPlayerController& Player, const FClue& Clue, const FString& Key);
	/**
	 * Those who saw a beat happen or found a clue (TriggerId is its id) face it: the engine rolls their Fear checks,
	 * if it is something to fear, and who breaks runs from From.
	 */
	void AskForFear(const FString& TriggerId, const TArray<TWeakObjectPtr<AVaesenPlayerController>>& Witnesses, const FVector& From);
	void Place(AVaesenBaseCharacter& Npc, FTask& Task) const;

	TMap<FString, FPerson> People;
	TArray<FClue> Clues;
	/** The ids of the level's places that the case uses (as against the spots at them). */
	TSet<FString> PlaceIds;
	double Tension = 0.0;
	float TimeUntilBeats = 0.0f;
	bool bBeatsInFlight = false;
	/** "<player>/<channel>" to how that player's looking for that clue stands. */
	TMap<FString, FLook> Looks;
	bool bMapRead = false;
	TMap<FName, FMarker> Markers;
	TMap<FName, FVector> Nodes;
	TMap<FName, TArray<FName>> Links;
	TMap<FString, FTask> Tasks;

	bool bHaveClock = false;
	bool bRunning = true;
	double ClockMinute = 0.0;
	double ClockRate = 0.0;
	int32 ClockWeekday = 0;
	int32 ClockSkips = -1;
	double ClockTakenAt = 0.0;
	/** Set when a skip was seen or the schedules first arrived: everyone is put where they belong, not walked. */
	bool bPlaceEveryone = false;

	float TimeUntilClock = 0.0f;
	float TimeUntilThink = 0.0f;
	float TimeUntilCase = 0.0f;
	bool bCaseInFlight = false;
	bool bClockInFlight = false;
	double LastLoggedAt = 0.0;
};
