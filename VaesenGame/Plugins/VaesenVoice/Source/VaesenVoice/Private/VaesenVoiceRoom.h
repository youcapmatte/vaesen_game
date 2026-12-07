#pragma once

#include "CoreMinimal.h"

#include <atomic>

struct VlkRoom;

/** What happened in the room since the last look. The numbers are the bridge's (VlkEventType). */
enum class EVaesenVoiceRoomEvent : int32
{
	Disconnected = 1,
	Reconnecting = 2,
	Reconnected = 3,
	ParticipantJoined = 4,
	ParticipantLeft = 5,
	VoiceStarted = 6,
	VoiceStopped = 7,
};

/**
 * One LiveKit room, through the bridge DLL (Source/ThirdParty/LiveKit/Bridge). Shared between the game thread, the
 * audio thread that plays voices and the thread that captures the microphone: whoever lets go last closes it.
 * Every function is safe from any thread; Connect and Disconnect block and belong on a background thread.
 */
class FVaesenVoiceRoom
{
public:
	FVaesenVoiceRoom();
	~FVaesenVoiceRoom();

	FVaesenVoiceRoom(const FVaesenVoiceRoom&) = delete;
	FVaesenVoiceRoom& operator=(const FVaesenVoiceRoom&) = delete;

	bool Connect(const FString& Url, const FString& Token, FString& OutError);
	void Disconnect();

	/** Publishes the microphone track that PushMicrophone feeds (mono, at SampleRate). The room must be connected. */
	bool StartMicrophone(int32 SampleRate, FString& OutError);
	void StopMicrophone();
	void PushMicrophone(const int16* Samples, int32 NumSamples);

	/** While muted, what the microphone captures is dropped here; the track stays published. */
	void SetMicrophoneMuted(bool bMuted) { bMicrophoneMuted = bMuted; }

	/** Reads up to MaxSamples of a participant's voice: mono, 16-bit, 48 kHz. Returns how many; the rest is silence. */
	int32 ReadVoice(const ANSICHAR* Identity, int16* OutSamples, int32 MaxSamples);

	bool PollEvent(EVaesenVoiceRoomEvent& OutEvent, FString& OutIdentity);

	static constexpr int32 VoiceSampleRate = 48000;

private:
	FString GetLastError() const;

	VlkRoom* Handle = nullptr;
	std::atomic<bool> bMicrophoneMuted{ false };
};
