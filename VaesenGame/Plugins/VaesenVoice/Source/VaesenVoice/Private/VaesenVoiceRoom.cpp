#include "VaesenVoiceRoom.h"

#if VAESEN_WITH_LIVEKIT

#include "VaesenLiveKitBridge.h"

static_assert(FVaesenVoiceRoom::VoiceSampleRate == VLK_VOICE_SAMPLE_RATE, "The bridge delivers voices at another rate.");

FVaesenVoiceRoom::FVaesenVoiceRoom()
	: Handle(vlk_room_create())
{
}

FVaesenVoiceRoom::~FVaesenVoiceRoom()
{
	vlk_room_destroy(Handle);
}

bool FVaesenVoiceRoom::Connect(const FString& Url, const FString& Token, FString& OutError)
{
	if (Handle && vlk_room_connect(Handle, TCHAR_TO_UTF8(*Url), TCHAR_TO_UTF8(*Token)))
	{
		return true;
	}
	OutError = GetLastError();
	return false;
}

void FVaesenVoiceRoom::Disconnect()
{
	vlk_room_disconnect(Handle);
}

bool FVaesenVoiceRoom::StartMicrophone(int32 SampleRate, FString& OutError)
{
	if (Handle && vlk_room_start_microphone(Handle, SampleRate))
	{
		return true;
	}
	OutError = GetLastError();
	return false;
}

void FVaesenVoiceRoom::StopMicrophone()
{
	vlk_room_stop_microphone(Handle);
}

void FVaesenVoiceRoom::PushMicrophone(const int16* Samples, int32 NumSamples)
{
	if (!bMicrophoneMuted)
	{
		vlk_room_push_microphone(Handle, Samples, NumSamples);
	}
}

int32 FVaesenVoiceRoom::ReadVoice(const ANSICHAR* Identity, int16* OutSamples, int32 MaxSamples)
{
	return vlk_room_read_voice(Handle, Identity, OutSamples, MaxSamples);
}

bool FVaesenVoiceRoom::PollEvent(EVaesenVoiceRoomEvent& OutEvent, FString& OutIdentity)
{
	VlkEvent Event;
	if (!vlk_room_poll_event(Handle, &Event))
	{
		return false;
	}
	OutEvent = static_cast<EVaesenVoiceRoomEvent>(Event.type);
	OutIdentity = UTF8_TO_TCHAR(Event.identity);
	return true;
}

FString FVaesenVoiceRoom::GetLastError() const
{
	ANSICHAR Buffer[512] = { 0 };
	vlk_room_last_error(Handle, Buffer, UE_ARRAY_COUNT(Buffer));
	return Buffer[0] ? FString(UTF8_TO_TCHAR(Buffer)) : FString(TEXT("Voice isn't available."));
}

#else

// Built without LiveKit (a dedicated server, or Scripts/SetupVoice.bat wasn't run): a room nobody can join.

FVaesenVoiceRoom::FVaesenVoiceRoom() = default;
FVaesenVoiceRoom::~FVaesenVoiceRoom() = default;

bool FVaesenVoiceRoom::Connect(const FString&, const FString&, FString& OutError)
{
	OutError = GetLastError();
	return false;
}

void FVaesenVoiceRoom::Disconnect() {}

bool FVaesenVoiceRoom::StartMicrophone(int32, FString& OutError)
{
	OutError = GetLastError();
	return false;
}

void FVaesenVoiceRoom::StopMicrophone() {}
void FVaesenVoiceRoom::PushMicrophone(const int16*, int32) {}
int32 FVaesenVoiceRoom::ReadVoice(const ANSICHAR*, int16*, int32) { return 0; }
bool FVaesenVoiceRoom::PollEvent(EVaesenVoiceRoomEvent&, FString&) { return false; }
FString FVaesenVoiceRoom::GetLastError() const { return TEXT("This build has no voice."); }

#endif
