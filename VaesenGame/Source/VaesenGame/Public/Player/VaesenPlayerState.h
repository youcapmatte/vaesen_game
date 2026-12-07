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

	/**
	 * The character's Willpower (1-20), from its record: what a Fear check is rolled against. The default until the
	 * API has answered, and for a character it could not be asked about. Server-only.
	 */
	int32 GetWillpower() const { return Willpower; }
	void SetWillpower(int32 InWillpower) { Willpower = FMath::Clamp(InWillpower, 1, 20); }

protected:
	/** Carry the player session across seamless travel within the same server. */
	virtual void CopyProperties(APlayerState* PlayerState) override;

private:
	FString PlayerSessionId;
	FString CharacterId;
	FVaesenAppearance CharacterAppearance;
	TSharedPtr<class FJsonObject> SavedInventory;
	bool bInventoryLoaded = false;
	int32 Willpower = 10;

	UPROPERTY(Replicated)
	FString VoiceIdentity;
};
