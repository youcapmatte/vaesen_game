#include "Abilities/VaesenRuleLogSubsystem.h"

#include "Abilities/VaesenCheck.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "GameFramework/Pawn.h"
#include "Online/VaesenServerApiSubsystem.h"
#include "Player/VaesenPlayerState.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"
#include "TimerManager.h"

namespace VaesenRuleLog
{
	/** A batch goes when it is this old or this long. */
	constexpr float FlushSeconds = 30.0f;
	constexpr int32 FlushEntries = 100;
}

bool UVaesenRuleLogSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
	const UWorld* const World = Cast<UWorld>(Outer);
	return World && World->IsGameWorld() && Super::ShouldCreateSubsystem(Outer);
}

void UVaesenRuleLogSubsystem::OnWorldBeginPlay(UWorld& InWorld)
{
	Super::OnWorldBeginPlay(InWorld);
	if (InWorld.GetNetMode() != NM_Client)
	{
		CheckHandle = UVaesenCheckLibrary::OnCheckLogged.AddUObject(this, &UVaesenRuleLogSubsystem::OnCheck);
		InWorld.GetTimerManager().SetTimer(Timer, this, &UVaesenRuleLogSubsystem::Flush, VaesenRuleLog::FlushSeconds, true);
	}
}

void UVaesenRuleLogSubsystem::Deinitialize()
{
	UVaesenCheckLibrary::OnCheckLogged.Remove(CheckHandle);
	Flush();
	Super::Deinitialize();
}

void UVaesenRuleLogSubsystem::Record(const TSharedRef<FJsonObject>& Entry)
{
	if (!Entry->HasField(TEXT("at")))
	{
		Entry->SetStringField(TEXT("at"), FDateTime::UtcNow().ToIso8601());
	}
	if (!Entry->HasField(TEXT("worldId")))
	{
		Entry->SetStringField(TEXT("worldId"), GetWorld()->GetMapName());
	}
	Pending.Add(MakeShared<FJsonValueObject>(Entry));
	if (Pending.Num() >= VaesenRuleLog::FlushEntries)
	{
		Flush();
	}
}

void UVaesenRuleLogSubsystem::OnCheck(const FVaesenCheckLogEntry& Entry)
{
	// The delegate is the whole process's: in the editor there can be more than one world.
	if (Entry.WorldId != GetWorld()->GetMapName())
	{
		return;
	}
	const TSharedRef<FJsonObject> One = MakeShared<FJsonObject>();
	One->SetStringField(TEXT("type"), TEXT("check"));
	One->SetStringField(TEXT("at"), Entry.At.ToIso8601());
	One->SetStringField(TEXT("investigatorId"), Entry.InvestigatorId);
	One->SetStringField(TEXT("playerId"), Entry.PlayerId);
	One->SetStringField(TEXT("worldId"), Entry.WorldId);
	One->SetStringField(TEXT("checkType"), Entry.CheckType.ToString());
	One->SetStringField(TEXT("attribute"), Entry.Attribute.ToString());
	One->SetStringField(TEXT("skill"), Entry.Skill.ToString());
	One->SetNumberField(TEXT("difficulty"), Entry.Difficulty);
	One->SetNumberField(TEXT("score"), Entry.Result.Score);
	One->SetNumberField(TEXT("chance"), Entry.Result.Chance);
	One->SetNumberField(TEXT("roll"), Entry.Result.Roll);
	One->SetNumberField(TEXT("margin"), Entry.Result.Margin);
	One->SetBoolField(TEXT("success"), Entry.Result.bSuccess);
	One->SetStringField(TEXT("tier"), UEnum::GetDisplayValueAsText(Entry.Result.Tier).ToString());
	Record(One);
}

void UVaesenRuleLogSubsystem::RecordInjury(const AActor* Character, FName InjuryId, const FString& Location, const FString& Severity)
{
	UVaesenRuleLogSubsystem* const Log = Character && Character->GetWorld() ? Character->GetWorld()->GetSubsystem<UVaesenRuleLogSubsystem>() : nullptr;
	if (!Log || !Character->HasAuthority())
	{
		return;
	}
	const APawn* const Pawn = Cast<APawn>(Character);
	const AVaesenPlayerState* const State = Pawn ? Pawn->GetPlayerState<AVaesenPlayerState>() : nullptr;
	const TSharedRef<FJsonObject> One = MakeShared<FJsonObject>();
	One->SetStringField(TEXT("type"), TEXT("injury"));
	One->SetStringField(TEXT("investigatorId"), State && !State->GetCharacterId().IsEmpty() ? State->GetCharacterId() : Character->GetName());
	One->SetStringField(TEXT("playerId"), State ? State->GetPlayerSessionId() : FString());
	One->SetStringField(TEXT("injury"), InjuryId.ToString());
	One->SetStringField(TEXT("location"), Location);
	One->SetStringField(TEXT("severity"), Severity);
	Log->Record(One);
}

void UVaesenRuleLogSubsystem::Flush()
{
	const UWorld* const World = GetWorld();
	UVaesenServerApiSubsystem* const ServerApi = World && World->GetGameInstance() ? World->GetGameInstance()->GetSubsystem<UVaesenServerApiSubsystem>() : nullptr;
	if (Pending.IsEmpty() || !ServerApi)
	{
		Pending.Reset();
		return;
	}
	const TSharedRef<FJsonObject> Body = MakeShared<FJsonObject>();
	Body->SetArrayField(TEXT("entries"), Pending);
	Pending.Reset();
	FString Json;
	FJsonSerializer::Serialize(Body, TJsonWriterFactory<>::Create(&Json));
	ServerApi->Post(TEXT("/api/sessions/server/rule-log"), Json);
}
