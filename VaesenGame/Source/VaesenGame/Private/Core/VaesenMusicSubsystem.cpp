#include "Core/VaesenMusicSubsystem.h"

#include "Components/AudioComponent.h"
#include "Core/VaesenSettings.h"
#include "Engine/GameInstance.h"
#include "Kismet/GameplayStatics.h"
#include "Sound/SoundBase.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenMusic, Log, All);

bool UVaesenMusicSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
	return !IsRunningDedicatedServer() && Super::ShouldCreateSubsystem(Outer);
}

void UVaesenMusicSubsystem::Deinitialize()
{
	if (Current)
	{
		Current->Stop();
	}
	for (UAudioComponent* Track : FadingOut)
	{
		if (Track)
		{
			Track->Stop();
		}
	}
	Current = nullptr;
	FadingOut.Reset();
	Super::Deinitialize();
}

void UVaesenMusicSubsystem::PlayMusic(USoundBase* Music, float FadeSeconds)
{
	if (bLoading)
	{
		AfterLoading = Music;
		return;
	}

	StartTrack(Music, FadeSeconds);
}

void UVaesenMusicSubsystem::StartTrack(USoundBase* Music, float FadeSeconds)
{
	if (!Music)
	{
		FadeOutCurrent(FadeSeconds);
		return;
	}

	// Already playing: let it carry on.
	if (Current && Current->Sound == Music && Current->IsPlaying())
	{
		return;
	}

	FadeOutCurrent(FadeSeconds);

	// Persistent: not owned by a world, and not stopped when the map changes. Not auto-destroyed, so it can be
	// faded out and reused; we hold the reference.
	UWorld* World = GetGameInstance()->GetWorld();
	Current = World ? UGameplayStatics::CreateSound2D(World, Music, 1.0f, 1.0f, 0.0f, nullptr,
		/*bPersistAcrossLevelTransition*/ true, /*bAutoDestroy*/ false) : nullptr;
	if (Current)
	{
		UE_LOG(LogVaesenMusic, Log, TEXT("Playing %s"), *Music->GetName());
		Current->FadeIn(FadeSeconds);
	}
}

void UVaesenMusicSubsystem::StopMusic(float FadeSeconds)
{
	PlayMusic(nullptr, FadeSeconds);
}

void UVaesenMusicSubsystem::BeginLoadingMusic()
{
	USoundBase* LoadingMusic = UVaesenSettings::Get()->LoadingMusic.LoadSynchronous();
	if (!LoadingMusic || bLoading)
	{
		return;
	}

	// Unless the new map asks for something else, what plays now comes back (e.g. the travel failed and we stay here).
	AfterLoading = Current && Current->IsPlaying() ? Current->Sound : nullptr;
	bLoading = true;
	StartTrack(LoadingMusic, 1.0f);
}

void UVaesenMusicSubsystem::EndLoadingMusic(float FadeSeconds)
{
	if (!bLoading)
	{
		return;
	}

	bLoading = false;
	StartTrack(AfterLoading, FadeSeconds);
	AfterLoading = nullptr;
}

void UVaesenMusicSubsystem::FadeOutCurrent(float FadeSeconds)
{
	FadingOut.RemoveAll([](const UAudioComponent* Track) { return !Track || !Track->IsPlaying(); });
	if (Current)
	{
		UE_LOG(LogVaesenMusic, Log, TEXT("Fading out %s over %.1f s (active %d, playing %d)"), *GetNameSafe(Current->Sound), FadeSeconds, Current->IsActive(), Current->IsPlaying());
		Current->FadeOut(FadeSeconds, 0.0f);
		FadingOut.Add(Current);
		Current = nullptr;
	}
}
