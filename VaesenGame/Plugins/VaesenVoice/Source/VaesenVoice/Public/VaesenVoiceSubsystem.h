#pragma once

#include "CoreMinimal.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "Tickable.h"
#include "VaesenVoiceSubsystem.generated.h"

class FVaesenVoiceRoom;
class UVaesenVoiceSynthComponent;

namespace Audio
{
	class FAudioCapture;
}

UENUM()
enum class EVaesenVoiceState : uint8
{
	Off,
	Connecting,
	Connected,
};

/**
 * In-game voice on a game client: joins a LiveKit room, sends the microphone, and plays every other participant's
 * voice from that participant's actor, so voices fade with distance. Not created on dedicated servers, nor when the
 * build has no LiveKit (see VaesenVoice.Build.cs); callers check for null.
 *
 * The subsystem knows nothing about the game. The game gives it a room to join (Join) and tells it which actor a
 * participant is (FindSpeaker). Design: Docs/NPC-Dialogue.md.
 */
UCLASS(Config = Game)
class VAESENVOICE_API UVaesenVoiceSubsystem : public UGameInstanceSubsystem, public FTickableGameObject
{
	GENERATED_BODY()

public:
	/** The actor a participant's voice comes from, or null if it isn't in the world (yet). */
	DECLARE_DELEGATE_RetVal_OneParam(AActor*, FFindSpeaker, const FString& /*Identity*/);

	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;
	virtual void Deinitialize() override;

	/**
	 * Joins Room on the LiveKit server at Url with Token (from the API), leaving any other room first. Does nothing if
	 * already in (or joining) Room. Connecting happens in the background; a failure is logged and leaves voice off.
	 */
	void Join(const FString& Url, const FString& Token, const FString& Room);

	void Leave();

	EVaesenVoiceState GetState() const { return State; }
	const FString& GetRoom() const { return RoomName; }

	void SetMicrophoneMuted(bool bMuted);
	bool IsMicrophoneMuted() const { return bMicrophoneMuted; }

	/** Beyond this distance (cm), a voice can't be heard. */
	float GetHearingDistance() const { return HearingDistance; }

	/** Participants whose voice is arriving, whether or not their actor was found. */
	TArray<FString> GetSpeakers() const;

	/** Set by the game. Asked again every so often for a participant whose actor wasn't found, or is gone. */
	FFindSpeaker FindSpeaker;

	// FTickableGameObject
	virtual void Tick(float DeltaTime) override;
	virtual TStatId GetStatId() const override { RETURN_QUICK_DECLARE_CYCLE_STAT(UVaesenVoiceSubsystem, STATGROUP_Tickables); }
	virtual ETickableTickType GetTickableTickType() const override { return IsTemplate() ? ETickableTickType::Never : ETickableTickType::Conditional; }
	virtual bool IsTickable() const override { return State != EVaesenVoiceState::Off; }
	virtual bool IsTickableWhenPaused() const override { return true; }
	virtual UWorld* GetTickableGameObjectWorld() const override { return GetWorld(); }

protected:
	/** Within this distance of a speaker (cm), their voice is at full volume. */
	UPROPERTY(Config)
	float FullVolumeDistance = 300.0f;

	/** Beyond this distance (cm), a voice can't be heard. */
	UPROPERTY(Config)
	float HearingDistance = 2000.0f;

	/** How far above the speaker's root (cm) the voice comes from: about the mouth of a standing character. */
	UPROPERTY(Config)
	float SpeakerHeight = 60.0f;

private:
	void OnConnectFinished(int32 Serial, bool bSuccess, const FString& Error);
	void StartMicrophone();
	void StopMicrophone();
	void AttachSpeakers();
	void RemoveSpeaker(const FString& Identity);

	TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe> Room;
	TSharedPtr<Audio::FAudioCapture> Microphone;

	/** Linux: the microphone, opened through SDL. */
	TSharedPtr<struct FVaesenSdlMicrophone> SdlMicrophone;

	EVaesenVoiceState State = EVaesenVoiceState::Off;
	FString RoomName;
	bool bMicrophoneMuted = false;

	/** Counts Join calls, so a connection that finishes after the game moved on is recognized and dropped. */
	int32 JoinSerial = 0;

	/** Everyone whose voice is arriving, with the component playing it once their actor is found. */
	UPROPERTY(Transient)
	TMap<FString, TObjectPtr<UVaesenVoiceSynthComponent>> Speakers;

	float TimeUntilAttach = 0.0f;

	/** Speakers whose first sound has been played, so that's logged once each. */
	TSet<FString> HeardSpeakers;
};
