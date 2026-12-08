#include "VaesenVoiceSubsystem.h"

#include "Async/Async.h"
#include "AudioCaptureCore.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "GameFramework/Actor.h"
#include "HAL/IConsoleManager.h"
#include "Sound/SoundAttenuation.h"
#include "VaesenVoiceModule.h"
#include "VaesenVoiceRoom.h"
#include "VaesenVoiceSynthComponent.h"

#if PLATFORM_LINUX && VAESEN_WITH_LIVEKIT
#include <SDL3/SDL.h>
#include <SDL3/SDL_audio.h>

/** The default recording device, giving mono 16-bit sound at the rate voice is sent at, whatever the device records. */
struct FVaesenSdlMicrophone
{
	static constexpr int32 SampleRate = 48000;

	TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe> Room;
	SDL_AudioStream* Stream = nullptr;
	bool bInitialized = false;

	bool Open(FString& OutError)
	{
		if (!SDL_InitSubSystem(SDL_INIT_AUDIO))
		{
			OutError = UTF8_TO_TCHAR(SDL_GetError());
			return false;
		}
		bInitialized = true;

		SDL_AudioSpec Spec;
		Spec.format = SDL_AUDIO_S16;
		Spec.channels = 1;
		Spec.freq = SampleRate;
		Stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_RECORDING, &Spec, &FVaesenSdlMicrophone::OnAudio, this);
		if (!Stream || !SDL_ResumeAudioStreamDevice(Stream))
		{
			OutError = UTF8_TO_TCHAR(SDL_GetError());
			return false;
		}
		return true;
	}

	~FVaesenSdlMicrophone()
	{
		if (Stream)
		{
			// After this the callback isn't called again.
			SDL_DestroyAudioStream(Stream);
		}
		if (bInitialized)
		{
			SDL_QuitSubSystem(SDL_INIT_AUDIO);
		}
	}

	/** On SDL's audio thread, when more has been recorded. */
	static void SDLCALL OnAudio(void* UserData, SDL_AudioStream* InStream, int AdditionalAmount, int TotalAmount)
	{
		const FVaesenSdlMicrophone* const This = static_cast<const FVaesenSdlMicrophone*>(UserData);
		int16 Samples[SampleRate / 100];
		for (;;)
		{
			const int Bytes = SDL_GetAudioStreamData(InStream, Samples, sizeof(Samples));
			if (Bytes <= 0)
			{
				break;
			}
			This->Room->PushMicrophone(Samples, Bytes / sizeof(int16));
		}
	}
};
#else
struct FVaesenSdlMicrophone {};
#endif

namespace
{
	// How often a speaker without an actor is looked for again: they may still be loading in, or have respawned.
	constexpr float AttachInterval = 0.5f;

	UVaesenVoiceSubsystem* GetVoice(const UWorld* World)
	{
		const UGameInstance* GameInstance = World ? World->GetGameInstance() : nullptr;
		return GameInstance ? GameInstance->GetSubsystem<UVaesenVoiceSubsystem>() : nullptr;
	}

	FAutoConsoleCommandWithWorldAndArgs MuteCommand(
		TEXT("Vaesen.Voice.Mute"),
		TEXT("Vaesen.Voice.Mute [0|1]: mutes or unmutes the microphone; without an argument, toggles it."),
		FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>& Args, UWorld* World)
		{
			if (UVaesenVoiceSubsystem* Voice = GetVoice(World))
			{
				Voice->SetMicrophoneMuted(Args.Num() > 0 ? Args[0].ToBool() : !Voice->IsMicrophoneMuted());
				UE_LOG(LogVaesenVoice, Display, TEXT("Microphone %s."), Voice->IsMicrophoneMuted() ? TEXT("muted") : TEXT("on"));
			}
		}));

	FAutoConsoleCommandWithWorldAndArgs StatusCommand(
		TEXT("Vaesen.Voice.Status"),
		TEXT("Logs the voice room, its state and whose voice is arriving."),
		FConsoleCommandWithWorldAndArgsDelegate::CreateLambda([](const TArray<FString>&, UWorld* World)
		{
			const UVaesenVoiceSubsystem* Voice = GetVoice(World);
			if (!Voice)
			{
				UE_LOG(LogVaesenVoice, Display, TEXT("Voice isn't available in this build or on this kind of instance."));
				return;
			}
			UE_LOG(LogVaesenVoice, Display, TEXT("Voice: %s, room '%s', microphone %s, hearing: %s"),
				*UEnum::GetDisplayValueAsText(Voice->GetState()).ToString(), *Voice->GetRoom(),
				Voice->IsMicrophoneMuted() ? TEXT("muted") : TEXT("on"),
				Voice->GetSpeakers().IsEmpty() ? TEXT("nobody") : *FString::Join(Voice->GetSpeakers(), TEXT(", ")));
		}));
}

bool UVaesenVoiceSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
	return !IsRunningDedicatedServer() && FVaesenVoiceModule::IsVoiceAvailable();
}

void UVaesenVoiceSubsystem::Deinitialize()
{
	Leave();
	Super::Deinitialize();
}

void UVaesenVoiceSubsystem::Join(const FString& Url, const FString& Token, const FString& InRoom)
{
	if (State != EVaesenVoiceState::Off && RoomName == InRoom)
	{
		return;
	}
	Leave();

	RoomName = InRoom;
	State = EVaesenVoiceState::Connecting;
	Room = MakeShared<FVaesenVoiceRoom, ESPMode::ThreadSafe>();
	Room->SetMicrophoneMuted(bMicrophoneMuted);
	UE_LOG(LogVaesenVoice, Log, TEXT("Joining voice room '%s' at %s"), *RoomName, *Url);

	// Connecting takes a moment and blocks, so it gets a thread of its own.
	const int32 Serial = ++JoinSerial;
	Async(EAsyncExecution::Thread, [ConnectingRoom = Room, Url, Token, Serial, WeakThis = TWeakObjectPtr<UVaesenVoiceSubsystem>(this)]
	{
		FString Error;
		const bool bSuccess = ConnectingRoom->Connect(Url, Token, Error);
		AsyncTask(ENamedThreads::GameThread, [WeakThis, Serial, bSuccess, Error]
		{
			if (UVaesenVoiceSubsystem* This = WeakThis.Get())
			{
				This->OnConnectFinished(Serial, bSuccess, Error);
			}
		});
	});
}

void UVaesenVoiceSubsystem::OnConnectFinished(int32 Serial, bool bSuccess, const FString& Error)
{
	if (Serial != JoinSerial || State != EVaesenVoiceState::Connecting)
	{
		// The game left or joined another room meanwhile; that room was let go of and closes itself.
		return;
	}

	if (!bSuccess)
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("Could not join voice room '%s': %s"), *RoomName, *Error);
		Leave();
		return;
	}

	State = EVaesenVoiceState::Connected;
	UE_LOG(LogVaesenVoice, Log, TEXT("In voice room '%s'."), *RoomName);
	StartMicrophone();
}

void UVaesenVoiceSubsystem::Leave()
{
	if (State == EVaesenVoiceState::Off)
	{
		return;
	}

	StopMicrophone();

	for (const TPair<FString, TObjectPtr<UVaesenVoiceSynthComponent>>& Speaker : Speakers)
	{
		if (IsValid(Speaker.Value))
		{
			Speaker.Value->DestroyComponent();
		}
	}
	Speakers.Reset();
	HeardSpeakers.Reset();

	// Leaving blocks too. While still connecting, the connecting thread holds the room and closes it when it's done;
	// otherwise a background task disconnects, and the room goes once the audio thread has let go of it as well.
	if (State == EVaesenVoiceState::Connected)
	{
		UE_LOG(LogVaesenVoice, Log, TEXT("Leaving voice room '%s'."), *RoomName);
		Async(EAsyncExecution::ThreadPool, [LeavingRoom = MoveTemp(Room)]
		{
			LeavingRoom->Disconnect();
		});
	}
	Room.Reset();

	State = EVaesenVoiceState::Off;
	RoomName.Reset();
	++JoinSerial;
}

void UVaesenVoiceSubsystem::SetMicrophoneMuted(bool bMuted)
{
	bMicrophoneMuted = bMuted;
	if (Room)
	{
		Room->SetMicrophoneMuted(bMuted);
	}
}

TArray<FString> UVaesenVoiceSubsystem::GetSpeakers() const
{
	TArray<FString> Identities;
	Speakers.GetKeys(Identities);
	return Identities;
}

void UVaesenVoiceSubsystem::StartMicrophone()
{
#if PLATFORM_LINUX && VAESEN_WITH_LIVEKIT
	FString SdlError;
	if (!Room->StartMicrophone(FVaesenSdlMicrophone::SampleRate, SdlError))
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("Could not send the microphone: %s"), *SdlError);
		return;
	}
	SdlMicrophone = MakeShared<FVaesenSdlMicrophone>();
	SdlMicrophone->Room = Room;
	if (!SdlMicrophone->Open(SdlError))
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("No microphone could be opened (%s). You can hear others, but they can't hear you."), *SdlError);
		SdlMicrophone.Reset();
		Room->StopMicrophone();
		return;
	}
	UE_LOG(LogVaesenVoice, Log, TEXT("Microphone: the default recording device (%d Hz)%s"), FVaesenSdlMicrophone::SampleRate, bMicrophoneMuted ? TEXT(", muted") : TEXT(""));
#else
	Microphone = MakeShared<Audio::FAudioCapture>();

	Audio::FCaptureDeviceInfo Device;
	if (!Microphone->GetCaptureDeviceInfo(Device) || Device.PreferredSampleRate <= 0)
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("No microphone found. You can hear others, but they can't hear you."));
		Microphone.Reset();
		return;
	}

	FString Error;
	const int32 SampleRate = Device.PreferredSampleRate;
	if (!Room->StartMicrophone(SampleRate, Error))
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("Could not send the microphone: %s"), *Error);
		Microphone.Reset();
		return;
	}

	// Called on the capture thread with 32-bit float samples, all channels interleaved. The room wants mono 16-bit.
	Audio::FOnAudioCaptureFunction OnCapture = [CaptureRoom = Room, SampleRate, Mono = TArray<int16>()]
		(const void* InAudio, int32 NumFrames, int32 NumChannels, int32 InSampleRate, double StreamTime, bool bOverflow) mutable
	{
		if (InSampleRate != SampleRate || NumChannels <= 0 || NumFrames <= 0)
		{
			return;
		}

		const float* Samples = static_cast<const float*>(InAudio);
		Mono.SetNumUninitialized(NumFrames, EAllowShrinking::No);
		for (int32 Frame = 0; Frame < NumFrames; ++Frame)
		{
			float Sum = 0.0f;
			for (int32 Channel = 0; Channel < NumChannels; ++Channel)
			{
				Sum += Samples[Frame * NumChannels + Channel];
			}
			Mono[Frame] = static_cast<int16>(FMath::Clamp(Sum / NumChannels, -1.0f, 1.0f) * 32767.0f);
		}
		CaptureRoom->PushMicrophone(Mono.GetData(), NumFrames);
	};

	// 10 ms at a time, like the frames the room sends.
	Audio::FAudioCaptureDeviceParams Params;
	if (!Microphone->OpenAudioCaptureStream(Params, MoveTemp(OnCapture), SampleRate / 100) || !Microphone->StartStream())
	{
		UE_LOG(LogVaesenVoice, Warning, TEXT("Could not open the microphone '%s'."), *Device.DeviceName);
		Microphone.Reset();
		Room->StopMicrophone();
		return;
	}

	UE_LOG(LogVaesenVoice, Log, TEXT("Microphone: %s (%d Hz, %d channels)%s"), *Device.DeviceName, SampleRate, Device.InputChannels,
		bMicrophoneMuted ? TEXT(", muted") : TEXT(""));
#endif
}

void UVaesenVoiceSubsystem::StopMicrophone()
{
	SdlMicrophone.Reset();
	if (Microphone)
	{
		// After this the capture callback isn't called again, so it can be let go of.
		Microphone->StopStream();
		Microphone->CloseStream();
		Microphone.Reset();
	}
}

void UVaesenVoiceSubsystem::Tick(float DeltaTime)
{
	if (State != EVaesenVoiceState::Connected || !Room)
	{
		return;
	}

	EVaesenVoiceRoomEvent Event;
	FString Identity;
	while (Room && Room->PollEvent(Event, Identity))
	{
		switch (Event)
		{
		case EVaesenVoiceRoomEvent::VoiceStarted:
			UE_LOG(LogVaesenVoice, Log, TEXT("Hearing %s."), *Identity);
			Speakers.FindOrAdd(Identity);
			TimeUntilAttach = 0.0f;
			break;

		case EVaesenVoiceRoomEvent::VoiceStopped:
		case EVaesenVoiceRoomEvent::ParticipantLeft:
			RemoveSpeaker(Identity);
			break;

		case EVaesenVoiceRoomEvent::Reconnecting:
			UE_LOG(LogVaesenVoice, Warning, TEXT("Lost the voice server; reconnecting."));
			break;

		case EVaesenVoiceRoomEvent::Reconnected:
			UE_LOG(LogVaesenVoice, Log, TEXT("Back in voice room '%s'."), *RoomName);
			break;

		case EVaesenVoiceRoomEvent::Disconnected:
			// Voice is off until the game joins again (the player controller tries every few seconds).
			UE_LOG(LogVaesenVoice, Warning, TEXT("Disconnected from voice room '%s'."), *RoomName);
			Leave();
			return;

		default:
			break;
		}
	}

	TimeUntilAttach -= DeltaTime;
	if (TimeUntilAttach <= 0.0f)
	{
		TimeUntilAttach = AttachInterval;
		AttachSpeakers();
	}
}

void UVaesenVoiceSubsystem::AttachSpeakers()
{
	if (!FindSpeaker.IsBound())
	{
		return;
	}

	for (TPair<FString, TObjectPtr<UVaesenVoiceSynthComponent>>& Speaker : Speakers)
	{
		// Still attached to a live actor: nothing to do. A component whose actor went (travel, respawn) is replaced.
		if (IsValid(Speaker.Value) && IsValid(Speaker.Value->GetOwner()))
		{
			// Being connected isn't hearing: say so once sound has really come through.
			if (!HeardSpeakers.Contains(Speaker.Key) && Speaker.Value->GetSecondsPlayed() >= 1.0f)
			{
				HeardSpeakers.Add(Speaker.Key);
				UE_LOG(LogVaesenVoice, Log, TEXT("%s's voice is coming through (the first second has played)."), *Speaker.Key);
			}
			continue;
		}
		Speaker.Value = nullptr;

		AActor* Actor = FindSpeaker.Execute(Speaker.Key);
		if (!IsValid(Actor) || !Actor->GetRootComponent())
		{
			continue;
		}

		UVaesenVoiceSynthComponent* Component = NewObject<UVaesenVoiceSynthComponent>(Actor);
		Component->SetVoice(Room, Speaker.Key);

		// Full volume close by, fading to nothing at HearingDistance, and coming from the speaker's direction.
		Component->bOverrideAttenuation = true;
		FSoundAttenuationSettings& Attenuation = Component->AttenuationOverrides;
		Attenuation.bAttenuate = true;
		Attenuation.bSpatialize = true;
		Attenuation.AttenuationShape = EAttenuationShape::Sphere;
		Attenuation.AttenuationShapeExtents = FVector(FullVolumeDistance);
		Attenuation.FalloffDistance = FMath::Max(HearingDistance - FullVolumeDistance, 1.0f);
		Attenuation.DistanceAlgorithm = EAttenuationDistanceModel::NaturalSound;
		Attenuation.dBAttenuationAtMax = -60.0f;

		Component->SetupAttachment(Actor->GetRootComponent());
		Component->SetRelativeLocation(FVector(0.0f, 0.0f, SpeakerHeight));
		Component->RegisterComponent();
		Component->Start();
		Speaker.Value = Component;
		UE_LOG(LogVaesenVoice, Log, TEXT("%s speaks from %s."), *Speaker.Key, *Actor->GetName());
	}
}

void UVaesenVoiceSubsystem::RemoveSpeaker(const FString& Identity)
{
	TObjectPtr<UVaesenVoiceSynthComponent> Component;
	if (Speakers.RemoveAndCopyValue(Identity, Component))
	{
		UE_LOG(LogVaesenVoice, Log, TEXT("No longer hearing %s (%.1f s of their voice was played)."), *Identity,
			IsValid(Component) ? Component->GetSecondsPlayed() : 0.0f);
		HeardSpeakers.Remove(Identity);
		if (IsValid(Component))
		{
			Component->DestroyComponent();
		}
	}
}
