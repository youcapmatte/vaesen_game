#pragma once

#include "CoreMinimal.h"
#include "Interfaces/IHttpRequest.h"
#include "Online/VaesenApiTypes.h"
#include "Subsystems/GameInstanceSubsystem.h"
#include "VaesenApiSubsystem.generated.h"

DECLARE_LOG_CATEGORY_EXTERN(LogVaesenApi, Log, All);

class UVaesenSessionSubsystem;

/**
 * Client-side gateway to Vaesen.Api (base URL from UVaesenSettings): the HTTP calls and nothing else.
 * Results that describe who is playing (account, chosen character, token) go into UVaesenSessionSubsystem,
 * and every request carries the session's token. Not created on dedicated servers.
 */
UCLASS()
class VAESENGAME_API UVaesenApiSubsystem : public UGameInstanceSubsystem
{
	GENERATED_BODY()

public:
	using FGuildsCallback = TFunction<void(bool bSuccess, const TArray<FVaesenGuild>& Guilds, const FString& Error)>;
	using FGuildCallback = TFunction<void(bool bSuccess, const FVaesenGuild& Guild, const FString& Error)>;
	using FCharactersCallback = TFunction<void(bool bSuccess, const TArray<FVaesenCharacter>& Characters, const FString& Error)>;
	using FPeopleCallback = TFunction<void(bool bSuccess, const FVaesenGuildPeople& People, const FString& Error)>;
	using FInvitationsCallback = TFunction<void(bool bSuccess, const TArray<FVaesenGuildInvitation>& Invitations, const FString& Error)>;
	using FRosterCallback = TFunction<void(bool bSuccess, const TArray<FVaesenRosterEntry>& Roster, const FString& Error)>;
	using FCharacterCallback = TFunction<void(bool bSuccess, const FVaesenCharacter& Character, const FString& Error)>;
	using FStringsCallback = TFunction<void(bool bSuccess, const TArray<FString>& Values, const FString& Error)>;
	using FNameTakenCallback = TFunction<void(bool bSuccess, bool bTaken, const FString& Error)>;
	using FResultCallback = TFunction<void(bool bSuccess, const FString& Error)>;
	using FEnterWorldCallback = TFunction<void(bool bSuccess, const FVaesenEnterWorldResponse& Response, const FString& Error)>;
	using FVoiceJoinCallback = TFunction<void(bool bSuccess, const FVaesenVoiceJoinResponse& Response, const FString& Error)>;
	using FTermsCallback = TFunction<void(bool bSuccess, const TArray<FVaesenPlayTerms>& Pending, const FString& Error)>;
	using FProgressCallback = TFunction<void(const FText& Message)>;

	virtual bool ShouldCreateSubsystem(UObject* Outer) const override;

	/**
	 * Account login from the login screen: Auth0 checks the e-mail address and password (UVaesenSettings::Auth0Domain;
	 * e-mail and password only, no Google or Discord), then the API gives the account of that person, making one on
	 * their first sign-in (POST /api/identity/sign-in). OnProgress receives one status message per step
	 * ("Authenticating..."); each replaces the previous one.
	 *
	 * Without OnProgress it is the login of -DevPlayer=<username>: the account is looked up by username and no
	 * password is asked for; the API's dev login gives the token. Only an API running as Development allows that.
	 */
	void Login(const FString& Email, const FString& Password, FProgressCallback OnProgress, FResultCallback OnComplete);

	/** Stops a login in progress. Its callbacks are not called. */
	void CancelLogin();

	/**
	 * What the signed-in account has to accept before it may play (GET /api/play-terms/pending): the newest version of
	 * the game's terms, and of those for what the account has. Empty: nothing. The API refuses PlayCharacter until then.
	 */
	void GetPendingTerms(FTermsCallback OnComplete);

	/** Accepts the terms with these ids (POST /api/play-terms/accept). Gives what is still pending. */
	void AcceptTerms(const TArray<FString>& TermsIds, FTermsCallback OnComplete);

	/** The signed-in account's guilds (GET /api/guilds/by-account/{accountId}). */
	void GetMyGuilds(FGuildsCallback OnComplete);

	/** Creates a guild with the signed-in account as its first member and guild master (POST /api/guilds). */
	void CreateGuild(const FString& Name, FGuildCallback OnComplete);

	/** A guild's members and those invited, by username (GET /api/guilds/{guildId}/people). */
	void GetGuildPeople(const FString& GuildId, FPeopleCallback OnComplete);

	/** The signed-in account, as guild master, invites a player by username (POST /api/guilds/{guildId}/invitations). */
	void InviteToGuild(const FString& GuildId, const FString& Username, FResultCallback OnComplete);

	/** Invitations waiting for the signed-in account's answer (GET /api/guilds/invitations/by-account/{accountId}). */
	void GetMyInvitations(FInvitationsCallback OnComplete);

	/** The signed-in account joins a guild it was invited to (POST /api/guilds/{guildId}/invitations/{accountId}/accept). */
	void AcceptGuildInvitation(const FString& GuildId, FResultCallback OnComplete);

	/** Declines the account's own invitation, or (as guild master) takes back someone else's (DELETE /api/guilds/{guildId}/invitations/{accountId}). */
	void RemoveGuildInvitation(const FString& GuildId, const FString& AccountId, FResultCallback OnComplete);

	/** The signed-in account leaves a guild; the guild master can't (DELETE /api/guilds/{guildId}/members/{accountId}). */
	void LeaveGuild(const FString& GuildId, FResultCallback OnComplete);

	/** The signed-in account, as guild master, hands the guild to another member (PUT /api/guilds/{guildId}/guild-master). */
	void PromoteToGuildMaster(const FString& GuildId, const FString& AccountId, FResultCallback OnComplete);

	/** The signed-in account, as guild master, deletes the guild and its characters (DELETE /api/guilds/{guildId}). */
	void DeleteGuild(const FString& GuildId, FResultCallback OnComplete);

	/** A guild's characters (GET /api/guilds/{guildId}/characters). */
	void GetGuildCharacters(const FString& GuildId, FCharactersCallback OnComplete);

	/** A guild's characters with who is playing each one (GET /api/guilds/{guildId}/roster). */
	void GetGuildRoster(const FString& GuildId, FRosterCallback OnComplete);

	/** The classes a character can have (GET /api/characters/classes). */
	void GetCharacterClasses(FStringsCallback OnComplete);

	/** Whether a character with this name exists (GET /api/characters/by-name/{name}). */
	void IsCharacterNameTaken(const FString& Name, FNameTakenCallback OnComplete);

	/** Creates a character in the guild, made by the signed-in account (POST /api/guilds/{guildId}/characters). */
	void CreateCharacter(const FString& GuildId, const FString& FirstName, const FString& LastName, const FString& Class, FCharacterCallback OnComplete);

	/** The same, with the character creator's appearance (sent when set; the API checks it against the allowed presets). */
	void CreateCharacter(const FString& GuildId, const FString& FirstName, const FString& LastName, const FString& Class,
		const FVaesenAppearance& Appearance, FCharacterCallback OnComplete);

	/**
	 * Plays a character: assigns it to the signed-in account in its guild, then gets the account's play token for it
	 * (development login for now). On success the session holds the character and token.
	 */
	void PlayCharacter(const FVaesenCharacter& Character, FResultCallback OnComplete);

	/**
	 * Asks where the character (just claimed with PlayCharacter) enters the world: back where it just was, else its
	 * guild's hub (POST /api/sessions/enter). Status "starting" means ask again shortly.
	 */
	void EnterWorld(const FString& CharacterId, FEnterWorldCallback OnComplete);

	/** Takes the character being played to a shared world by its id, e.g. "gruvbo" (POST /api/sessions/worlds/{id}/travel). Same answers as EnterWorld. */
	void TravelToWorld(const FString& WorldId, const FString& CharacterId, FEnterWorldCallback OnComplete);

	/**
	 * Asks for the voice room of the instance the character is in (POST /api/voice/join). Fails if the character
	 * isn't in a world, or the API has no voice server set up.
	 */
	void JoinVoice(const FString& CharacterId, FVoiceJoinCallback OnComplete);

	/** Cancels a pending login and clears the session. */
	void Logout();

private:
	UVaesenSessionSubsystem* GetSession() const;

	TSharedRef<IHttpRequest, ESPMode::ThreadSafe> CreateRequest(const FString& Verb, const FString& Path) const;

	/** Sends a request whose answer is only success or the API's error message. */
	void SendForResult(const TSharedRef<IHttpRequest, ESPMode::ThreadSafe>& Request, FResultCallback OnComplete);

	/** Gets the dev play token for a character the signed-in account is assigned to. */
	void RequestCharacterToken(const FVaesenCharacter& Character, FResultCallback OnComplete);

	/** Turns a failed or non-2xx response into a readable error; empty when the request succeeded. */
	static FString GetError(FHttpRequestPtr Request, FHttpResponsePtr Response, bool bConnectedSuccessfully);

	void FinishLogin(bool bSuccess, const FString& Error);

	/** Asks Auth0 for a token for the pending e-mail address and this password; then RequestAccount. */
	void Authenticate(const FString& Password);

	/** Asks the API for the account of the person PendingAccountToken belongs to; then the login is done. */
	void RequestAccount();

	/** -DevPlayer: looks up the pending username in the API; on success stores the account and calls OnFound. */
	void VerifyAccount(TFunction<void()> OnFound);

	/** -DevPlayer: gets a token for the pending account, as a sign-in would have given; then the login is done. */
	void RequestDevAccountToken();

	/** Sends a request that answers with the terms still pending. */
	void SendForTerms(const TSharedRef<IHttpRequest, ESPMode::ThreadSafe>& Request, FTermsCallback OnComplete);

	/** Why Auth0 turned a sign-in down, in words for the player. */
	static FString GetSignInError(FHttpResponsePtr Response, bool bConnectedSuccessfully);

	/** Login in progress. */
	FString PendingAccountName;
	FVaesenAccount PendingAccount;
	FString PendingAccountToken;
	/** Incremented by every login/cancel, so responses of an abandoned login are ignored. */
	int32 LoginAttempt = 0;
	FProgressCallback LoginProgress;
	FResultCallback LoginComplete;
};
