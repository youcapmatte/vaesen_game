#include "Online/VaesenServerApiSubsystem.h"

#include "Online/VaesenGameLiftSubsystem.h"
#include "Misc/CommandLine.h"
#include "Core/VaesenSettings.h"
#include "Dom/JsonObject.h"
#include "GenericPlatform/GenericPlatformHttp.h"
#include "HttpModule.h"
#include "Interfaces/IHttpResponse.h"
#include "Serialization/JsonSerializer.h"

DEFINE_LOG_CATEGORY(LogVaesenServerApi);

bool UVaesenServerApiSubsystem::ShouldCreateSubsystem(UObject* Outer) const
{
	return IsRunningDedicatedServer() && Super::ShouldCreateSubsystem(Outer);
}

void UVaesenServerApiSubsystem::ReportCharacterLeft(const FString& CharacterId)
{
	if (!CharacterId.IsEmpty())
	{
		// Which instance it left, where this server knows it: its GameLift game session, or -VoiceRoom= when testing
		// without GameLift. A character that travelled on is by then in another instance, and the API leaves it there.
		FString Session;
		if (const UVaesenGameLiftSubsystem* const GameLift = GetGameInstance()->GetSubsystem<UVaesenGameLiftSubsystem>())
		{
			Session = GameLift->GetGameSessionName();
		}
		if (Session.IsEmpty())
		{
			FParse::Value(FCommandLine::Get(), TEXT("VoiceRoom="), Session);
		}

		Post(FString::Printf(TEXT("/api/sessions/server/characters/%s/left"), *FGenericPlatformHttp::UrlEncode(CharacterId)),
			FString::Printf(TEXT("{\"sessionName\":\"%s\"}"), *Session.ReplaceCharWithEscapedChar()));
	}
}

void UVaesenServerApiSubsystem::SendHeartbeat(const TArray<FString>& CharacterIds)
{
	if (CharacterIds.IsEmpty())
	{
		return;
	}

	TArray<TSharedPtr<FJsonValue>> Ids;
	for (const FString& Id : CharacterIds)
	{
		Ids.Add(MakeShared<FJsonValueString>(Id));
	}
	const TSharedRef<FJsonObject> Body = MakeShared<FJsonObject>();
	Body->SetArrayField(TEXT("characterIds"), Ids);

	FString Json;
	FJsonSerializer::Serialize(Body, TJsonWriterFactory<>::Create(&Json));
	Post(TEXT("/api/sessions/server/heartbeat"), Json);
}

void UVaesenServerApiSubsystem::GetCharacter(const FString& CharacterId, TFunction<void(const TSharedPtr<FJsonObject>& Character)> OnComplete)
{
	const FString Path = FString::Printf(TEXT("/api/sessions/server/characters/%s"), *FGenericPlatformHttp::UrlEncode(CharacterId));
	const auto Request = FHttpModule::Get().CreateRequest();
	Request->SetURL(UVaesenSettings::Get()->GetApiBaseUrl() + Path);
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetVerb(TEXT("GET"));
	Request->OnProcessRequestComplete().BindLambda([Path, OnComplete = MoveTemp(OnComplete)](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		TSharedPtr<FJsonObject> Envelope;
		const TSharedPtr<FJsonObject>* Character = nullptr;
		if (!bConnected || !Response.IsValid() || !EHttpResponseCodes::IsOk(Response->GetResponseCode()))
		{
			UE_LOG(LogVaesenServerApi, Warning, TEXT("GET %s: %s"), *Path, Response.IsValid() ? *Response->GetContentAsString() : TEXT("couldn't reach the API."));
		}
		else if (FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Response->GetContentAsString()), Envelope) && Envelope.IsValid()
			&& Envelope->TryGetObjectField(TEXT("result"), Character))
		{
			OnComplete(*Character);
			return;
		}
		OnComplete(nullptr);
	});
	Request->ProcessRequest();
}

void UVaesenServerApiSubsystem::SaveInventory(const FString& CharacterId, const FString& InventoryJson)
{
	if (!CharacterId.IsEmpty())
	{
		Send(TEXT("PUT"), FString::Printf(TEXT("/api/sessions/server/characters/%s/inventory"), *FGenericPlatformHttp::UrlEncode(CharacterId)), InventoryJson);
	}
}

void UVaesenServerApiSubsystem::SaveInjuries(const FString& CharacterId, const FString& InjuriesJson)
{
	if (!CharacterId.IsEmpty())
	{
		Send(TEXT("PUT"), FString::Printf(TEXT("/api/sessions/server/characters/%s/injuries"), *FGenericPlatformHttp::UrlEncode(CharacterId)), InjuriesJson);
	}
}

void UVaesenServerApiSubsystem::Send(const FString& Verb, const FString& Path, const FString& Body)
{
	// No machine credentials yet: the API leaves these endpoints open in Development.
	const auto Request = FHttpModule::Get().CreateRequest();
	Request->SetURL(UVaesenSettings::Get()->GetApiBaseUrl() + Path);
	UVaesenSettings::Get()->AddApiHeaders(*Request);
	Request->SetVerb(Verb);
	Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
	Request->SetContentAsString(Body);
	Request->OnProcessRequestComplete().BindLambda([Verb, Path](FHttpRequestPtr, FHttpResponsePtr Response, bool bConnected)
	{
		if (!bConnected || !Response.IsValid())
		{
			UE_LOG(LogVaesenServerApi, Warning, TEXT("%s %s: couldn't reach the API."), *Verb, *Path);
		}
		else if (!EHttpResponseCodes::IsOk(Response->GetResponseCode()))
		{
			UE_LOG(LogVaesenServerApi, Warning, TEXT("%s %s: %d %s"), *Verb, *Path, Response->GetResponseCode(), *Response->GetContentAsString());
		}
	});
	Request->ProcessRequest();
}
