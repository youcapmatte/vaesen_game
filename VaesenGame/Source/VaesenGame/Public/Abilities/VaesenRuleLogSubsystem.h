#pragma once

#include "CoreMinimal.h"
#include "Dom/JsonObject.h"
#include "Subsystems/WorldSubsystem.h"
#include "VaesenRuleLogSubsystem.generated.h"

struct FVaesenCheckLogEntry;

/**
 * Sends every hidden check and every injury of this world to the API, a batch at a time (POST
 * api/sessions/server/rule-log), for balancing the rules from (Docs/Stats-And-Injuries.md). Server only. Nothing
 * waits for it and nothing depends on it: a batch the API does not take is lost.
 */
UCLASS()
class VAESENGAME_API UVaesenRuleLogSubsystem : public UWorldSubsystem
{
	GENERATED_BODY()

public:
	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;
	virtual void OnWorldBeginPlay(UWorld& InWorld) override;
	virtual void Deinitialize() override;

	/** Server: one more line for the next batch. "at" and "worldId" are filled in. */
	void Record(const TSharedRef<FJsonObject>& Entry);

	/** Server: an injury a character got. */
	static void RecordInjury(const AActor* Character, FName InjuryId, const FString& Location, const FString& Severity);

private:
	void OnCheck(const FVaesenCheckLogEntry& Entry);
	void Flush();

	TArray<TSharedPtr<FJsonValue>> Pending;
	FTimerHandle Timer;
	FDelegateHandle CheckHandle;
};
