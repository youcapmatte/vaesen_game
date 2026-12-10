#pragma once

#include "CoreMinimal.h"
#include "Appearance/VaesenAppearance.h"
#include "VaesenApiTypes.generated.h"

/** Who plays one of a guild's characters right now. */
USTRUCT(BlueprintType)
struct FVaesenCharacterAssignment
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString CharacterId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString AccountId;
};

/** An agreement the player has to accept before playing (GET /api/play-terms/pending). */
USTRUCT(BlueprintType)
struct FVaesenPlayTerms
{
	GENERATED_BODY()

	/** "playterms-{guid}": this version of this agreement. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	FString Id;

	/** "game", "mysteries", "subscription" or a product's store id. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	FString Key;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	int32 Number = 0;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	FString Title;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	FString Text;

	/** The player accepted an earlier version of it. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Terms")
	bool IsUpdate = false;
};

/** A guild (GET /api/guilds/...). */
USTRUCT(BlueprintType)
struct FVaesenGuild
{
	GENERATED_BODY()

	/** "guild-{guid}". */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString Id;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString Name;

	/** The account that leads the guild (its creator). */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString GuildMasterAccountId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	TArray<FString> MemberAccountIds;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	TArray<FString> CharacterIds;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	TArray<FVaesenCharacterAssignment> CharacterAssignments;
};

/** A character owned by a guild (GET /api/guilds/{id}/characters, /api/characters/...). */
USTRUCT(BlueprintType)
struct FVaesenCharacter
{
	GENERATED_BODY()

	/** "character-{guid}". */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString Id;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString GuildId;

	/** "{FirstName} {LastName}"; unique. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString Name;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString FirstName;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString LastName;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FString Class;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	int32 HealthPoints = 0;

	/**
	 * How the character looks (the API's "appearance"); not set (AppearanceVersion 0) for characters made before the
	 * character creator. Named differently from the JSON field on purpose: it's read with FVaesenAppearance::FromJson,
	 * since the generic JSON reader can't map the API's slider map onto the replicable slider list.
	 */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Character")
	FVaesenAppearance CharacterAppearance;
};

/** A member of a guild, or someone invited to it, by name. */
USTRUCT(BlueprintType)
struct FVaesenGuildPerson
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString AccountId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString Username;

	/** Named as the API's field ("isGuildMaster"), which the JSON reader matches by name. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	bool IsGuildMaster = false;
};

/** A guild's members (the guild master first) and those invited (GET /api/guilds/{id}/people). */
USTRUCT(BlueprintType)
struct FVaesenGuildPeople
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString GuildId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	TArray<FVaesenGuildPerson> Members;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	TArray<FVaesenGuildPerson> Invited;
};

/** An invitation to a guild waiting for the signed-in account's answer (GET /api/guilds/invitations/by-account/{id}). */
USTRUCT(BlueprintType)
struct FVaesenGuildInvitation
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString GuildId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString GuildName;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString InvitedByUsername;
};

/** One of a guild's characters and who is playing it (GET /api/guilds/{id}/roster). */
USTRUCT(BlueprintType)
struct FVaesenRosterEntry
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FVaesenCharacter Character;

	/** The account playing it; empty when the character is free. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString PlayerAccountId;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Guild")
	FString PlayerUsername;

	bool IsFree() const { return PlayerAccountId.IsEmpty(); }
};

/** What's needed to join the voice room of the instance the character is in (POST /api/voice/join). */
USTRUCT()
struct FVaesenVoiceJoinResponse
{
	GENERATED_BODY()

	/** The LiveKit server. */
	UPROPERTY()
	FString Url;

	/** Lets this player into Room as Identity, and nowhere else. */
	UPROPERTY()
	FString Token;

	/** The instance's name, e.g. "gyllencreutz-guild-{guid}". */
	UPROPERTY()
	FString Room;

	/** The character's id; other clients find the character to play the voice from by it. */
	UPROPERTY()
	FString Identity;
};

/** Answer to entering the world (POST /api/sessions/enter). */
USTRUCT()
struct FVaesenEnterWorldResponse
{
	GENERATED_BODY()

	/** "ready": connect to ConnectUrl. "starting": the world's server is starting; ask again after RetryAfterSeconds. */
	UPROPERTY()
	FString Status;

	UPROPERTY()
	FString WorldId;

	/** e.g. "Gyllencreutz". */
	UPROPERTY()
	FString DisplayName;

	/** Package of the map the server runs, e.g. "/Game/Vaesen/Maps/L_Gyllencreutz". */
	UPROPERTY()
	FString Map;

	/** "{host}:{port}?PlayerSessionId={id}". */
	UPROPERTY()
	FString ConnectUrl;

	UPROPERTY()
	int32 RetryAfterSeconds = 0;

	bool IsReady() const { return Status == TEXT("ready"); }
};

/** The account's subscription, as returned by the API. */
USTRUCT(BlueprintType)
struct FVaesenAccountSubscription
{
	GENERATED_BODY()

	/** None, Trialing, Active, PastDue or Canceled. */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FString Status;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FString Plan;
};

/** A player account (GET /api/accounts/...). */
USTRUCT(BlueprintType)
struct FVaesenAccount
{
	GENERATED_BODY()

	/** "account-{guid}". */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FString Id;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FString Username;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FString Email;

	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	FVaesenAccountSubscription Subscription;

	/** Ids of the guilds this account is a member of ("guild-{guid}"). */
	UPROPERTY(BlueprintReadOnly, Category = "Vaesen|Account")
	TArray<FString> GuildIds;
};

/** Response of POST /api/dev/login. */
USTRUCT()
struct FVaesenDevLoginResponse
{
	GENERATED_BODY()

	UPROPERTY()
	FString AccessToken;

	UPROPERTY()
	int32 ExpiresIn = 0;

	UPROPERTY()
	FString PlayerId;

	UPROPERTY()
	FString PlayerName;

	UPROPERTY()
	FString GuildId;

	UPROPERTY()
	FString AccountId;

	UPROPERTY()
	FString CharacterId;
};
