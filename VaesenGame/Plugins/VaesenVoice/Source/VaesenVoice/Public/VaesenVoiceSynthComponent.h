#pragma once

#include "CoreMinimal.h"
#include "Components/SynthComponent.h"

#include <atomic>

#include "VaesenVoiceSynthComponent.generated.h"

class FVaesenVoiceRoom;

/**
 * Plays one participant's voice from where the component is. The voice subsystem attaches one to each speaker's
 * character, so Unreal's attenuation and spatialization make voices fade with distance and come from a direction.
 */
UCLASS(ClassGroup = Vaesen)
class VAESENVOICE_API UVaesenVoiceSynthComponent : public USynthComponent
{
	GENERATED_BODY()

public:
	UVaesenVoiceSynthComponent(const FObjectInitializer& ObjectInitializer);

	/** Whose voice, from which room. Call before Start. */
	void SetVoice(const TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe>& InRoom, const FString& InIdentity);

	/** How much of the voice has arrived and been played so far, in seconds. Silence between words doesn't count. */
	float GetSecondsPlayed() const;

protected:
	virtual bool Init(int32& SampleRate) override;
	virtual ISoundGeneratorPtr CreateSoundGenerator(const FSoundGeneratorInitParams& InParams) override;

private:
	TSharedPtr<FVaesenVoiceRoom, ESPMode::ThreadSafe> Room;
	FString Identity;

	/** Counted on the audio thread, read on the game thread. */
	TSharedPtr<std::atomic<int64>, ESPMode::ThreadSafe> SamplesPlayed;
};
