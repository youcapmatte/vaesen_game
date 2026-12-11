#pragma once

#include "CoreMinimal.h"
#include "Engine/DeveloperSettings.h"
#include "World/VaesenServerRegion.h"
#include "VaesenSettings.generated.h"

class USoundBase;
class UTexture2D;
class UUserWidget;
class UVaesenInteractionCardWidget;
class UVaesenInventoryScreenWidget;
class UVaesenQuickBarWidget;
class UVaesenTermsWidget;
class UVaesenLoadingScreenWidget;
class UVaesenUIStyle;

/** How a map looks on the loading screen. */
USTRUCT()
struct FVaesenMapLoadingInfo
{
	GENERATED_BODY()

	UPROPERTY(EditAnywhere, Category = "Loading", meta = (AllowedClasses = "/Script/Engine.World"))
	TSoftObjectPtr<UWorld> Map;

	/** Shown on the loading screen, e.g. "Gyllencreutz". Empty = the map's asset name without "L_". */
	UPROPERTY(EditAnywhere, Category = "Loading")
	FText DisplayName;

	/** Empty = a random one of the default loading backgrounds. */
	UPROPERTY(EditAnywhere, Category = "Loading")
	TSoftObjectPtr<UTexture2D> Background;
};

/**
 * Project-wide default values. Edit in Project Settings > Game > Vaesen; saved to Config/DefaultGame.ini.
 * Read anywhere with UVaesenSettings::Get().
 */
UCLASS(Config = Game, DefaultConfig, meta = (DisplayName = "Vaesen"))
class VAESENGAME_API UVaesenSettings : public UDeveloperSettings
{
	GENERATED_BODY()

public:
	UVaesenSettings();

	static const UVaesenSettings* Get() { return GetDefault<UVaesenSettings>(); }

	virtual FName GetCategoryName() const override { return TEXT("Game"); }

	/** Base URL of Vaesen.Api in the editor and Development builds, e.g. "http://localhost:5230". */
	UPROPERTY(Config, EditAnywhere, Category = "API")
	FString ApiBaseUrl;

	/** Base URL of the deployed Vaesen.Api; Shipping builds (what players install) use it. Empty = ApiBaseUrl. */
	UPROPERTY(Config, EditAnywhere, Category = "API")
	FString LiveApiBaseUrl;

	/**
	 * Sent as X-Vaesen-Key with every API request. The deployed test API turns away requests without it
	 * (Access:Key in Vaesen.Api); a local API doesn't ask for one. It ships inside the client, so it keeps
	 * strangers out but is not a secret.
	 */
	UPROPERTY(Config, EditAnywhere, Category = "API")
	FString ApiAccessKey;

	/**
	 * Auth0 tenant the login screen signs in to, e.g. "dev-abc123.us.auth0.com". With Auth0ClientId it replaces
	 * the look-up by username: the e-mail address and password typed are checked by Auth0.
	 */
	UPROPERTY(Config, EditAnywhere, Category = "Sign-in")
	FString Auth0Domain;

	/** Client ID of the Auth0 application the game signs in as. It needs the "Password" grant type. Not a secret. */
	UPROPERTY(Config, EditAnywhere, Category = "Sign-in")
	FString Auth0ClientId;

	/** Identifier of Vaesen.Api in Auth0: what the token is asked for. Must be the API's Auth0:Audience. */
	UPROPERTY(Config, EditAnywhere, Category = "Sign-in")
	FString Auth0Audience;

	/** The Auth0 database connection holding e-mail addresses and passwords: the only way to sign in from the game. */
	UPROPERTY(Config, EditAnywhere, Category = "Sign-in")
	FString Auth0Connection;

	/**
	 * The API this build talks to, without a trailing slash: -ApiBaseUrl= on the command line (how a server on a
	 * GameLift fleet is pointed at the deployed API), else LiveApiBaseUrl in Shipping builds, else ApiBaseUrl.
	 */
	FString GetApiBaseUrl() const;

	/** Adds the headers every API request carries (the access key, when there is one). */
	void AddApiHeaders(class IHttpRequest& Request) const;

	/** The part of the world the servers are for: it decides the time of day in the maps everyone shares. */
	UPROPERTY(Config, EditAnywhere, Category = "Server")
	EVaesenServerRegion ServerRegion = EVaesenServerRegion::Europe;

	/** This server's region: -ServerRegion= on the command line (Europe, NorthAmerica, Asia or Oceania), else ServerRegion. */
	EVaesenServerRegion GetServerRegion() const;

	UPROPERTY(Config, EditAnywhere, Category = "Maps", meta = (AllowedClasses = "/Script/Engine.World"))
	TSoftObjectPtr<UWorld> LoginMap;

	UPROPERTY(Config, EditAnywhere, Category = "Maps", meta = (AllowedClasses = "/Script/Engine.World"))
	TSoftObjectPtr<UWorld> CharacterSelectMap;

	/** Each guild's base (its own instance of this map); where a character enters the world unless it can return to where it just was. */
	UPROPERTY(Config, EditAnywhere, Category = "Maps", meta = (AllowedClasses = "/Script/Engine.World"))
	TSoftObjectPtr<UWorld> GuildHubMap;

	/** Widget shown on the login map, e.g. WBP_Login (parent class VaesenLoginWidget). */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UUserWidget> LoginScreenWidget;

	/** Shown over the login screen when there are terms to accept, e.g. WBP_Terms (parent class VaesenTermsWidget). */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UVaesenTermsWidget> TermsWidget;

	/** Widget shown on the character select map. */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UUserWidget> CharacterSelectScreenWidget;

	/** Look of the Vaesen controls (buttons, text, text boxes, combo boxes), e.g. DA_VaesenUIStyle. Empty = built-in defaults. */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftObjectPtr<UVaesenUIStyle> UIStyle;

	/** Card shown at an interactable the player looks at, e.g. WBP_InteractionCard (parent class VaesenInteractionCardWidget). An interactable can pick its own instead. */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UVaesenInteractionCardWidget> InteractionCardWidget;

	/** The inventory screen (player inventory, plus a container being looted), e.g. WBP_InventoryScreen. */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UVaesenInventoryScreenWidget> InventoryScreenWidget;

	/**
	 * The in-game menu (top bar with the game's pages, opening on the inventory), e.g. WBP_Nexus_GameMenu. When set,
	 * it is shown instead of the inventory screen alone, and its inventory page is the inventory screen.
	 */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<class UVaesenGameMenuWidget> GameMenuWidget;

	/** The quick bar on screen during play (keys 1-8), e.g. WBP_QuickBar. Empty = none. */
	UPROPERTY(Config, EditAnywhere, Category = "UI")
	TSoftClassPtr<UVaesenQuickBarWidget> QuickBarWidget;

	/** Front-end music: starts on the login screen and carries on through character select. Leave empty for silence. Looping is set on the sound asset. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio")
	TSoftObjectPtr<USoundBase> LoginMusic;

	/** Played while the loading screen is up; fades out when the loading is done. Leave empty to keep the current music playing. Looping is set on the sound asset. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio")
	TSoftObjectPtr<USoundBase> LoadingMusic;

	/** How long the loading music takes to fade out, from when the loading is done: longer than the picture, so it lingers into the new map. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio", meta = (ClampMin = "0", Units = "s"))
	float LoadingMusicFadeOutSeconds = 3.0f;

	/** DT_AppearancePresets: everything a character's look may be made of (faces, bodies, grooms, colours). */
	UPROPERTY(Config, EditAnywhere, Category = "Characters|Appearance", meta = (RequiredAssetDataTags = "RowStructure=/Script/VaesenGame.VaesenAppearancePresetRow"))
	TSoftObjectPtr<class UDataTable> AppearancePresets;

	/** MetaHuman's skin tone model, for the skin tone slider. */
	UPROPERTY(Config, EditAnywhere, Category = "Characters|Appearance")
	TSoftObjectPtr<class UVaesenSkinToneTable> SkinToneTable;

	/** Retargets the mannequin's animation onto the MetaHuman body (IK_Mannequin to the MetaHuman IK rig). */
	UPROPERTY(Config, EditAnywhere, Category = "Characters|Appearance")
	TSoftObjectPtr<class UIKRetargeter> MetaHumanRetargeter;

	/** The animations NPCs stand, turn and walk with (Docs/NPC-Movement.md). Empty: the players' animation Blueprint. */
	UPROPERTY(Config, EditAnywhere, Category = "Characters|NPCs")
	TSoftObjectPtr<class UVaesenNpcMovementSet> NpcMovement;

	/** The character creator's panel; none: the plain UVaesenCharacterCreatorWidget. */
	UPROPERTY(Config, EditAnywhere, Category = "Characters|Appearance")
	TSoftClassPtr<class UVaesenCharacterCreatorWidget> CharacterCreatorWidget;

	/** The horse the "SpawnHorse" console command brings, e.g. BP_VaesenHorse. Empty = the plain AVaesenHorse (a block horse). */
	UPROPERTY(Config, EditAnywhere, Category = "Riding")
	TSoftClassPtr<class AVaesenHorse> HorseClass;

	/** First names the "Randomize" button on character creation picks from. */
	UPROPERTY(Config, EditAnywhere, Category = "Characters")
	TArray<FString> RandomFirstNames;

	/** Last names the "Randomize" button on character creation picks from (independently of the first name). */
	UPROPERTY(Config, EditAnywhere, Category = "Characters")
	TArray<FString> RandomLastNames;

	/** Shown while traveling between maps, e.g. WBP_LoadingScreen (parent class VaesenLoadingScreenWidget). Empty = no loading screen. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen")
	TSoftClassPtr<UVaesenLoadingScreenWidget> LoadingScreenWidget;

	/** One is picked at random for each load. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (MultiLine = "true"))
	TArray<FText> LoadingTips;

	/** Used for maps without their own background; one is picked at random. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen")
	TArray<TSoftObjectPtr<UTexture2D>> LoadingBackgrounds;

	/** Per-map name and background. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen")
	TArray<FVaesenMapLoadingInfo> MapLoadingInfo;

	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (ClampMin = "0", Units = "s"))
	float LoadingScreenFadeInSeconds = 0.3f;

	/** The loading screen fades out to reveal the new map. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (ClampMin = "0", Units = "s"))
	float LoadingScreenFadeOutSeconds = 0.8f;

	/** Never shown shorter than this, so a fast load doesn't flash. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (ClampMin = "0", Units = "s"))
	float LoadingScreenMinimumSeconds = 1.0f;

	/** Kept up this long after the map is ready, so textures can stream in before the reveal. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (ClampMin = "0", Units = "s"))
	float LoadingScreenSettleSeconds = 0.5f;

	/** Give up waiting for the map to be ready (streaming, your character, shaders) after this long. */
	UPROPERTY(Config, EditAnywhere, Category = "Loading Screen", meta = (ClampMin = "1", Units = "s"))
	float LoadingScreenTimeoutSeconds = 30.0f;

	/** Played to a player when they put something on, unless the item has its own Equip Sound. Leave empty for none. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio|Items")
	TSoftObjectPtr<USoundBase> DefaultEquipSound;

	/** Played to a player when something can't be put on (wrong slot, no room), unless the item has its own. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio|Items")
	TSoftObjectPtr<USoundBase> DefaultEquipRejectedSound;

	/** Played to a player when they drop something on the ground. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio|Items")
	TSoftObjectPtr<USoundBase> DropSound;

	/** Played when the login button is pressed (or Enter in the password box). Leave empty for none. */
	UPROPERTY(Config, EditAnywhere, Category = "Audio")
	TSoftObjectPtr<USoundBase> LoginButtonSound;
};
