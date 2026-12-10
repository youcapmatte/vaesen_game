#include "Player/VaesenPlayerState.h"

#include "Net/UnrealNetwork.h"

void AVaesenPlayerState::SetCharacterId(const FString& InCharacterId)
{
	CharacterId = InCharacterId;
	VoiceIdentity = InCharacterId;
}

void AVaesenPlayerState::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenPlayerState, VoiceIdentity);
}

void AVaesenPlayerState::CopyProperties(APlayerState* PlayerState)
{
	Super::CopyProperties(PlayerState);

	if (AVaesenPlayerState* VaesenPlayerState = Cast<AVaesenPlayerState>(PlayerState))
	{
		VaesenPlayerState->PlayerSessionId = PlayerSessionId;
		VaesenPlayerState->SetCharacterId(CharacterId);
		VaesenPlayerState->CharacterAppearance = CharacterAppearance;
		VaesenPlayerState->SetSavedStats(SavedAttributes, SavedSkills, CharacterClass);
		VaesenPlayerState->SavedInjuries = SavedInjuries;
		VaesenPlayerState->InjuriesSavedAt = InjuriesSavedAt;
	}
}
