#include "VaesenVoiceSynthComponent.h"

#include "Sound/SoundGenerator.h"
#include "VaesenVoiceRoom.h"

namespace
{
	/** Runs on the audio render thread. Holds the room itself, so the game leaving voice can't pull it away mid-read. */
	class FVaesenVoiceGenerator final : public ISoundGenerator
	{
	public:
		FVaesenVoiceGenerator(const TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe>& InRoom, const FString& InIdentity,
			const TSharedPtr<std::atomic<int64>, ESPMode::ThreadSafe>& InSamplesPlayed)
			: Room(InRoom)
			, SamplesPlayed(InSamplesPlayed)
		{
			const FTCHARToUTF8 Utf8(*InIdentity);
			Identity.Append(Utf8.Get(), Utf8.Length());
			Identity.Add('\0');
		}

		virtual int32 OnGenerateAudio(float* OutAudio, int32 NumSamples) override
		{
			Samples.SetNumUninitialized(NumSamples, EAllowShrinking::No);
			const int32 NumRead = Room ? Room->ReadVoice(Identity.GetData(), Samples.GetData(), NumSamples) : 0;
			for (int32 Index = 0; Index < NumRead; ++Index)
			{
				OutAudio[Index] = Samples[Index] / 32768.0f;
			}
			if (SamplesPlayed && NumRead > 0)
			{
				SamplesPlayed->fetch_add(NumRead, std::memory_order_relaxed);
			}
			// Nothing more has arrived (they're quiet, or the network is late): silence, and keep the source alive.
			FMemory::Memzero(OutAudio + NumRead, (NumSamples - NumRead) * sizeof(float));
			return NumSamples;
		}

		// 10 ms at a time: a voice shouldn't wait in buffers longer than it has to.
		virtual int32 GetDesiredNumSamplesToRenderPerCallback() const override { return FVaesenVoiceRoom::VoiceSampleRate / 100; }
		virtual int32 GetNumChannels() const override { return 1; }

	private:
		TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe> Room;
		TSharedPtr<std::atomic<int64>, ESPMode::ThreadSafe> SamplesPlayed;
		TArray<ANSICHAR> Identity;
		TArray<int16> Samples;
	};
}

UVaesenVoiceSynthComponent::UVaesenVoiceSynthComponent(const FObjectInitializer& ObjectInitializer)
	: Super(ObjectInitializer)
{
	NumChannels = 1;
	bAutoDestroy = false;
	bStopWhenOwnerDestroyed = true;
	bAllowSpatialization = true;
	// A voice nobody is near must come back when they walk up, not be dropped for good.
	bAlwaysPlay = true;
	SamplesPlayed = MakeShared<std::atomic<int64>, ESPMode::ThreadSafe>(0);
}

float UVaesenVoiceSynthComponent::GetSecondsPlayed() const
{
	return SamplesPlayed ? static_cast<float>(SamplesPlayed->load(std::memory_order_relaxed)) / FVaesenVoiceRoom::VoiceSampleRate : 0.0f;
}

void UVaesenVoiceSynthComponent::SetVoice(const TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe>& InRoom, const FString& InIdentity)
{
	Room = InRoom;
	Identity = InIdentity;
}

bool UVaesenVoiceSynthComponent::Init(int32& SampleRate)
{
	// The rate voices arrive at; the audio engine converts to the output device's.
	SampleRate = FVaesenVoiceRoom::VoiceSampleRate;
	NumChannels = 1;
	return true;
}

ISoundGeneratorPtr UVaesenVoiceSynthComponent::CreateSoundGenerator(const FSoundGeneratorInitParams& InParams)
{
	return MakeShared<FVaesenVoiceGenerator, ESPMode::ThreadSafe>(Room, Identity, SamplesPlayed);
}
