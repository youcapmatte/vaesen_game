#pragma once

#include "CoreMinimal.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "VaesenMusicSubsystem.generated.h"

class UAudioComponent;
class USoundBase;

/**
 * Background music that survives map changes. One track plays at a time; starting another crossfades. Asking for the
 * track that's already playing does nothing, so login and character select both ask for the front-end music and it
 * simply carries on between them.
 * While a loading screen is up, UVaesenSettings::LoadingMusic (if set) takes over. A new map asks for its music (or for
 * silence) as soon as it starts, which is before the loading is done: that waits until the loading screen goes, and
 * then the loading music fades out into it. Clients only.
 */
UCLASS()
class VAESENGAME_API UVaesenMusicSubsystem : public UGameInstanceSubsystem
{
	GENERATED_BODY()

public:
	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;
	virtual void Deinitialize() override;

	/** Plays Music (looping is set on the sound asset). Null stops the music. */
	void PlayMusic(USoundBase* Music, float FadeSeconds = 1.0f);
	void StopMusic(float FadeSeconds = 1.0f);

	/** Called by the loading screen: switches to the loading music, if one is set. */
	void BeginLoadingMusic();

	/** Called by the loading screen when it fades out: fades the loading music out and what was asked for meanwhile in. */
	void EndLoadingMusic(float FadeSeconds = 1.0f);

private:
	void StartTrack(USoundBase* Music, float FadeSeconds);
	void FadeOutCurrent(float FadeSeconds);

	/** The loading music is playing; other music waits in AfterLoading. */
	bool bLoading = false;

	/** Played when the loading is done; null for silence. */
	UPROPERTY(Transient)
	TObjectPtr<USoundBase> AfterLoading;

	/** The track playing now. */
	UPROPERTY(Transient)
	TObjectPtr<UAudioComponent> Current;

	/** Tracks fading out; kept referenced until they've stopped. */
	UPROPERTY(Transient)
	TArray<TObjectPtr<UAudioComponent>> FadingOut;
};
