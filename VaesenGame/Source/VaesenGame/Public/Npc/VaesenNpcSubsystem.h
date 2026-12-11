#pragma once

#include "CoreMinimal.h"
#include "Interfaces/IHttpRequest.h"
#include "Subsystems/WorldSubsystem.h"
#include "VaesenNpcSubsystem.generated.h"

class AVaesenBaseCharacter;
class FJsonObject;

/** An NPC the server puts in the world when it starts, until NPCs are placed in maps. */
USTRUCT()
struct FVaesenNpcSpawn
{
	GENERATED_BODY()

	/** Which NPC: the name of its file in NpcDirector/npcs, e.g. "caretaker". */
	UPROPERTY(Config)
	FString NpcId;

	/** Only in maps whose name contains this (e.g. "L_Gyllencreutz"); empty for every map. */
	UPROPERTY(Config)
	FString Map;

	/** Where, from the map's first player start, in that start's own directions (cm): X forward, Y right. */
	UPROPERTY(Config)
	FVector Offset = FVector(400.0, 0.0, 0.0);

	/**
	 * Stands at the actor in the map with this tag, e.g. "place:inn", facing the way that actor faces. Offset is then
	 * from that actor. Empty: from the map's first player start, facing it.
	 */
	UPROPERTY(Config)
	FString Place;

	/** "male" or "female", for the look it is given. Empty: whichever its id happens to give. */
	UPROPERTY(Config)
	FString Sex;

	/** What it has with it: item classes, e.g. "/Game/Vaesen/Blueprints/Items/BP_Item_LampOil.BP_Item_LampOil_C". */
	UPROPERTY(Config)
	TArray<FString> Items;
};

/**
 * The server's side of talking NPCs (Docs/NPC-Dialogue.md). On the server only:
 *
 * - Tells the NPC director which players are within each NPC's earshot, and where those players have been looking
 *   over the last few seconds. The director listens only to those players (the server decides who is heard, not the
 *   clients), and works out from the gaze whom each thing they say is meant for.
 * - Learns back whom each NPC is attending to, and turns the NPC to face them.
 * - Learns back what each NPC is saying, and passes it to the clients for subtitles.
 * - Tells the director what each NPC has with it, and carries out what the NPC does (handing something over) after
 *   checking it against the world. The director only proposes; a refusal goes back to it and is never shown.
 * - Passes on what a single player noticed about an NPC, to that player alone.
 * - Spawns the NPCs listed in DevNpcs.
 *
 * An NPC is any character with an NpcId (AVaesenBaseCharacter). Its voice reaches players like another player's:
 * the director joins the instance's voice room as "npc-{NpcId}", and clients play that voice from the character.
 * Does nothing until DirectorUrl is set, and nothing without a voice room (no GameLift session and no -VoiceRoom=).
 */
UCLASS(Config = Game)
class VAESENGAME_API UVaesenNpcSubsystem : public UTickableWorldSubsystem
{
	GENERATED_BODY()

public:
	/**
	 * The instance's voice room: its GameLift game session name, as the API names it for players, or -VoiceRoom= on
	 * the command line when testing without GameLift.
	 */
	FString GetVoiceRoom() const;

	/**
	 * The guild whose instance this is ("guild-{guid}"), or empty where it is nobody's. A guild's own instance is
	 * named "{world}-{guild id}" (its hub, the level of a case it plays), so the guild is read from that name;
	 * -Guild= on the command line says it outright when testing.
	 */
	FString GetGuildId() const;

	/** What an NPC is called in the voice room: "npc-{NpcId}". */
	static FString GetVoiceIdentity(const FString& NpcId);

	/** The NPC a voice identity belongs to in this world, or null. For clients, to play the voice from it. */
	static AVaesenBaseCharacter* FindNpcByVoiceIdentity(const UWorld* World, const FString& Identity);

	/** Whether the director last said this NPC is attending to someone: it is in a conversation. Server only. */
	bool IsInConversation(const FString& NpcId) const { const FString* const Identity = Attending.Find(NpcId); return Identity && !Identity->IsEmpty(); }

	/** Has the NPC attend to Target whatever the director says, as if they talked; null: as the director says. Server only. */
	void AttendTo(const FString& NpcId, AActor* Target);

	virtual bool DoesSupportWorldType(const EWorldType::Type WorldType) const override;
	virtual void OnWorldBeginPlay(UWorld& InWorld) override;
	virtual void Tick(float DeltaTime) override;
	virtual TStatId GetStatId() const override { RETURN_QUICK_DECLARE_CYCLE_STAT(UVaesenNpcSubsystem, STATGROUP_Tickables); }

protected:
	/** The NPC director, e.g. "http://127.0.0.1:8765". Empty: NPCs don't talk. */
	UPROPERTY(Config)
	FString DirectorUrl;

	/** Sent in X-Director-Key; the director's DIRECTOR_KEY. */
	UPROPERTY(Config)
	FString DirectorKey;

	/** How often the director is told who is near (seconds). */
	UPROPERTY(Config)
	float ReportInterval = 0.5f;

	/** A player looks at an NPC when it's within this angle of the centre of their view (degrees). */
	UPROPERTY(Config)
	float LookAngle = 30.0f;

	/** How often each player's gaze is sampled (seconds). */
	UPROPERTY(Config)
	float GazeSampleInterval = 0.1f;

	/** How much of each player's gaze every report carries (seconds). Reports overlap, so a lost one loses nothing. */
	UPROPERTY(Config)
	float GazeHistory = 3.0f;

	/** How near someone must stand for an NPC to hand them something (cm). */
	UPROPERTY(Config)
	float GiveReach = 300.0f;

	/** An NPC turns its body to whoever it attends to when they are further than this from its front (degrees). */
	UPROPERTY(Config)
	float TurnBodyAngle = 50.0f;

	/** When they are only this far from it, it turns after TurnBodyLaterSeconds. */
	UPROPERTY(Config)
	float TurnBodyLaterAngle = 20.0f;

	UPROPERTY(Config)
	float TurnBodyLaterSeconds = 2.0f;

	UPROPERTY(Config)
	TArray<FVaesenNpcSpawn> DevNpcs;

private:
	/** Where a player's view centre was at one moment: the NPCs near it, nearest first, with the angle off it. */
	struct FGazeSample
	{
		double Time = 0.0;
		TArray<TPair<FString, float>> Sees;
	};

	bool IsServer() const;
	void SampleGaze();
	void SpawnDevNpcs();
	void SendReport();
	void HandleReportResponse(FHttpRequestPtr Request, FHttpResponsePtr Response, bool bConnected);
	void TurnNpcs(float DeltaTime);
	/** The body of the player the director last said this NPC attends to. */
	AActor* FindAttended(const FString& NpcId) const;
	void TakeAnswer(const FString& NpcId, const FJsonObject& Npc);

	/** Hands one of ItemId from the NPC to the player with that voice identity, if the world allows it. */
	bool Give(AVaesenBaseCharacter& Npc, const FString& ItemId, const FString& Identity, FString& OutWhyNot) const;

	float TimeUntilReport = 0.0f;
	float TimeUntilGazeSample = 0.0f;

	/** Voice identity to that player's recent gaze, oldest first. Only players within some NPC's earshot. */
	TMap<FString, TArray<FGazeSample>> Gaze;
	bool bReportInFlight = false;
	bool bWarnedUnreachable = false;

	/** NpcId to the voice identity of the player it's attending to, as the director last said. */
	TMap<FString, FString> Attending;

	/** NpcId to whom it was told to attend to (AttendTo). */
	TMap<FString, TWeakObjectPtr<AActor>> ToldToAttend;

	/** NpcId to how long whoever it attends to has been well to the side of it (seconds). */
	TMap<FString, float> TurnedAwayFor;

	/**
	 * NpcId to the highest number seen on anything the director said of it (a sentence, something it did, something
	 * noticed), so each is acted on once.
	 */
	TMap<FString, double> LastLine;

	/** What became of something an NPC did, for the next report. */
	struct FActionResult
	{
		double Number = 0.0;
		bool bDone = false;
		FString WhyNot;
	};

	/** NpcId to results the director hasn't been told yet. */
	TMap<FString, TArray<FActionResult>> Results;
};
