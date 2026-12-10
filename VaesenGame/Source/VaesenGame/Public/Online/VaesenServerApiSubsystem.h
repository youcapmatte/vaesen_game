#pragma once

#include "CoreMinimal.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "Dom/JsonObject.h"
#include "VaesenServerApiSubsystem.generated.h"

DECLARE_LOG_CATEGORY_EXTERN(LogVaesenServerApi, Log, All);

/**
 * What a dedicated game server tells Vaesen.Api about the characters in its world (api/sessions/server/...):
 * when one leaves, and a regular heartbeat with the ones still here so their players' claims don't time out; and what a
 * joining character looks like. Reports are fire-and-forget: failures are logged, never block the game. Dedicated
 * servers only.
 */
UCLASS()
class VAESENGAME_API UVaesenServerApiSubsystem : public UGameInstanceSubsystem
{
	GENERATED_BODY()

public:
	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;

	/** The character left this world (logged out or lost the connection). */
	void ReportCharacterLeft(const FString& CharacterId);

	/** A joining character's record: its look and what it carries. Null if the API couldn't be reached or doesn't know it. */
	void GetCharacter(const FString& CharacterId, TFunction<void(const TSharedPtr<FJsonObject>& Character)> OnComplete);

	/** What the character carries, wears and has on its quick keys now, as the API's inventory JSON. */
	void SaveInventory(const FString& CharacterId, const FString& InventoryJson);

	/** The injuries the character has now, as the API's JSON array. */
	void SaveInjuries(const FString& CharacterId, const FString& InjuriesJson);

	/** The characters in this world right now. */
	void SendHeartbeat(const TArray<FString>& CharacterIds);

	void Post(const FString& Path, const FString& Body) { Send(TEXT("POST"), Path, Body); }

private:
	void Send(const FString& Verb, const FString& Path, const FString& Body);
};
