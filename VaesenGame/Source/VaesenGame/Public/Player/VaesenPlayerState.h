#pragma once

#include "CoreMinimal.h"
#include "GameFramework/PlayerState.h"
#include "Appearance/VaesenAppearance.h"
#include "VaesenPlayerState.generated.h"

UCLASS()
class VAESENGAME_API AVaesenPlayerState : public APlayerState
{
	GENERATED_BODY()

public:
	/** GameLift player session this player joined with. Server-only; not replicated. */
	const FString& GetPlayerSessionId() const { return PlayerSessionId; }
	void SetPlayerSessionId(const FString& InPlayerSessionId) { PlayerSessionId = InPlayerSessionId; }

	/** The character this player plays ("character-{guid}", the "CharacterId" URL option). Server-only; not replicated. */
	const FString& GetCharacterId() const { return CharacterId; }
	void SetCharacterId(const FString& InCharacterId);

	/**
	 * Who this player is in the voice room (the character's id), so each client can play a voice from the right
	 * character. Replicated to everyone; empty for a player without a character.
	 */
	const FString& GetVoiceIdentity() const { return VoiceIdentity; }

	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** The character's look, loaded from the API when the player joined (unset until then). Server-only. */
	const FVaesenAppearance& GetCharacterAppearance() const { return CharacterAppearance; }
	void SetCharacterAppearance(const FVaesenAppearance& InAppearance) { CharacterAppearance = InAppearance; }

	/**
	 * What the character had when it last played, as the API gave it: null for a character that has never been saved.
	 * Whether the API answered at all is IsInventoryLoaded: until it has, nothing is saved over what the API holds.
	 * Server-only.
	 */
	bool IsInventoryLoaded() const { return bInventoryLoaded; }
	const TSharedPtr<class FJsonObject>& GetSavedInventory() const { return SavedInventory; }
	void SetSavedInventory(const TSharedPtr<class FJsonObject>& InInventory) { SavedInventory = InInventory; bInventoryLoaded = true; }

protected:
	/** Carry the player session across seamless travel within the same server. */
	virtual void CopyProperties(APlayerState* PlayerState) override;

private:
	FString PlayerSessionId;
	FString CharacterId;
	FVaesenAppearance CharacterAppearance;
	TSharedPtr<class FJsonObject> SavedInventory;
	bool bInventoryLoaded = false;

	UPROPERTY(Replicated)
	FString VoiceIdentity;
};
