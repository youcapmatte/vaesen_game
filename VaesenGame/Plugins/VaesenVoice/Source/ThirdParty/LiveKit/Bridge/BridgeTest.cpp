// Proves VaesenLiveKitBridge.dll end to end, without Unreal: two connections to one room, a tone goes in at one and
// must come out at the other.
//
//   VaesenLiveKitBridgeTest <url> <speaker token> <listener token> <speaker identity>
//
// Run it through Scripts/TestVoiceBridge.bat, which makes the tokens for the local server.

#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <thread>
#include <vector>

#include "VaesenLiveKitBridge.h"

namespace
{
	void PrintError(const char* What, VlkRoom* Room)
	{
		char Error[512];
		vlk_room_last_error(Room, Error, sizeof(Error));
		std::printf("FAILED: %s (%s)\n", What, Error);
	}
}

int main(int argc, char** argv)
{
	if (argc < 5)
	{
		std::printf("Usage: VaesenLiveKitBridgeTest <url> <speaker token> <listener token> <speaker identity>\n");
		return 2;
	}
	const char* Url = argv[1];
	const char* SpeakerIdentity = argv[4];

	if (!vlk_initialize())
	{
		std::printf("FAILED: vlk_initialize\n");
		return 1;
	}
	std::printf("LiveKit C++ SDK %s\n", vlk_sdk_version());

	VlkRoom* Speaker = vlk_room_create();
	VlkRoom* Listener = vlk_room_create();

	if (!vlk_room_connect(Listener, Url, argv[3]))
	{
		PrintError("listener could not connect", Listener);
		return 1;
	}
	if (!vlk_room_connect(Speaker, Url, argv[2]))
	{
		PrintError("speaker could not connect", Speaker);
		return 1;
	}
	std::printf("Both connected.\n");

	const int SampleRate = 48000;
	if (!vlk_room_start_microphone(Speaker, SampleRate))
	{
		PrintError("speaker could not publish its microphone", Speaker);
		return 1;
	}

	// Four seconds of a 440 Hz tone in real time, 10 ms at a time, while the listener reads what arrives.
	const int FrameSamples = SampleRate / 100;
	std::vector<int16_t> Tone(FrameSamples);
	std::vector<int16_t> Heard(FrameSamples * 4);
	double Phase = 0.0;
	bool bVoiceStarted = false;
	long long HeardSamples = 0;
	double SumSquares = 0.0;

	const auto Start = std::chrono::steady_clock::now();
	for (int Frame = 0; Frame < 400; ++Frame)
	{
		for (int Index = 0; Index < FrameSamples; ++Index)
		{
			Tone[Index] = static_cast<int16_t>(std::sin(Phase) * 12000.0);
			Phase += 2.0 * 3.14159265358979 * 440.0 / SampleRate;
		}
		vlk_room_push_microphone(Speaker, Tone.data(), FrameSamples);

		VlkEvent Event;
		while (vlk_room_poll_event(Listener, &Event))
		{
			std::printf("listener event %d %s\n", Event.type, Event.identity);
			if (Event.type == VLK_EVENT_VOICE_STARTED && std::strcmp(Event.identity, SpeakerIdentity) == 0)
			{
				bVoiceStarted = true;
			}
		}

		const int Read = vlk_room_read_voice(Listener, SpeakerIdentity, Heard.data(), static_cast<int32_t>(Heard.size()));
		for (int Index = 0; Index < Read; ++Index)
		{
			SumSquares += static_cast<double>(Heard[Index]) * Heard[Index];
		}
		HeardSamples += Read;

		std::this_thread::sleep_until(Start + std::chrono::milliseconds(10 * (Frame + 1)));
	}

	vlk_room_destroy(Speaker);
	vlk_room_destroy(Listener);

	const double Rms = HeardSamples > 0 ? std::sqrt(SumSquares / HeardSamples) : 0.0;
	std::printf("Voice started: %s. Heard %.2f s of sound, level %.0f (a full-scale tone here is about 8500).\n",
		bVoiceStarted ? "yes" : "no", static_cast<double>(HeardSamples) / VLK_VOICE_SAMPLE_RATE, Rms);

	// Most of four seconds must arrive, and it must be the tone, not silence.
	const bool bPassed = bVoiceStarted && HeardSamples > VLK_VOICE_SAMPLE_RATE * 2 && Rms > 1000.0;
	std::printf(bPassed ? "PASSED\n" : "FAILED\n");
	return bPassed ? 0 : 1;
}
