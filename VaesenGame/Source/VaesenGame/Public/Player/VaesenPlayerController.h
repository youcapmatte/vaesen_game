#pragma once

#include "CoreMinimal.h"
#include "GameFramework/PlayerController.h"
#include "VaesenPlayerController.generated.h"

class SVaesenSubtitles;
class UInputMappingContext;
class UVaesenInventoryComponent;
class UVaesenInventoryScreenWidget;
class UVaesenQuickBarWidget;

/**
 * Player controller used in the worlds. Adds the default Enhanced Input mapping for the local player, shows the quick
 * bar during play (Project Settings > Vaesen > Quick Bar Widget), and shows the inventory screen (Inventory Screen
 * Widget): the mouse is free and the view stays still while it's open, but the character can still walk.
 */
UCLASS()
class VAESENGAME_API AVaesenPlayerController : public APlayerController
{
	GENERATED_BODY()

public:
	/** Opens the player's inventory, with Container (e.g. a chest) beside it if given. */
	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void OpenInventory(UVaesenInventoryComponent* Container = nullptr);

	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void CloseInventory();

	UFUNCTION(BlueprintCallable, Category = "Inventory")
	void ToggleInventory();

	UFUNCTION(BlueprintPure, Category = "Inventory")
	bool IsInventoryOpen() const;

	/**
	 * Shows what Speaker (an NPC called Name) is saying as a subtitle, if this player is near enough to hear it.
	 * An empty Text takes the speaker's subtitle away. Local controllers only.
	 */
	void ShowSubtitle(const AActor* Speaker, const FString& Name, const FString& Text);

	/**
	 * Server to this player alone: something their character noticed about an NPC and the others did not (it is
	 * lying, it is afraid). Shown like a subtitle, without a speaker.
	 */
	UFUNCTION(Client, Reliable)
	void ClientNotice(const FString& Text);

	/**
	 * Opens or closes the case notes: what the players have learned in the case of this world so far. Bound to J, and
	 * "Notes" in the console. The server fetches them from the engine's ledger; the client only shows them.
	 */
	UFUNCTION(Exec)
	void Notes();

	UFUNCTION(Server, Reliable)
	void ServerAskNotes();

	UFUNCTION(Client, Reliable)
	void ClientShowNotes(const FString& Title, const TArray<FString>& Lines);

protected:
	virtual void BeginPlay() override;
	virtual void SetupInputComponent() override;
	virtual void EndPlay(const EEndPlayReason::Type EndPlayReason) override;

	/**
	 * Joins the voice room of the instance this client just entered (Docs/NPC-Dialogue.md), and from then on joins it
	 * again whenever voice is found off: the voice server or the API may have been away for a while.
	 */
	void JoinVoice();

	/** Gameplay input mapping; assign in the Blueprint subclass (e.g. IMC_Default). */
	UPROPERTY(EditDefaultsOnly, Category = "Input")
	TObjectPtr<UInputMappingContext> DefaultMappingContext;

private:
	/** Looks every VoiceRetryInterval whether voice is off, and joins again if so. */
	FTimerHandle VoiceRetryTimer;
	UPROPERTY(Transient)
	TObjectPtr<UVaesenInventoryScreenWidget> InventoryScreen;

	UPROPERTY(Transient)
	TObjectPtr<UVaesenQuickBarWidget> QuickBar;

	/** Subtitles for what NPCs say, on the viewport from the first one shown. */
	TSharedPtr<SVaesenSubtitles> Subtitles;

	/** The case notes while they are open. */
	TSharedPtr<class SVaesenNotes> NotesShown;

	/** When this player last asked for the notes (server, world seconds): one ask a second is plenty. */
	double NotesAskedAt = -10.0;

	/** The subtitles, put on the viewport if they aren't yet. Null without a viewport. */
	SVaesenSubtitles* GetSubtitles();
};
