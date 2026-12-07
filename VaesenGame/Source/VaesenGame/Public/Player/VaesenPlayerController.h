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
	 * Shows a line to this player that nobody says: the carriage counting down, why it did not leave. A new line with
	 * the same Key replaces the last, and an empty Text takes it away. Local controllers only.
	 */
	void ShowNotice(const FString& Key, const FString& Text);

	/**
	 * Opens or closes the case notes: what the players have learned in the case of this world so far. Bound to J, and
	 * "Notes" in the console. The server fetches them from the engine's ledger; the client only shows them.
	 */
	UFUNCTION(Exec)
	void Notes();

	UFUNCTION(Server, Reliable)
	void ServerAskNotes();

	/**
	 * The notes, and under them the deeds towards ending the case that can be carried out now (ids, and what each
	 * is in words). With deeds to choose from the cursor comes out, as for the inventory.
	 */
	UFUNCTION(Client, Reliable)
	void ClientShowNotes(const FString& Title, const TArray<FString>& Lines, const TArray<FString>& DeedIds, const TArray<FString>& DeedLabels);

	/**
	 * Carries out one of the deeds the notes list, where the character stands: its button in the notes, or
	 * "Deed 1" in the console (numbered as the notes number them). The server asks the engine whether it is done.
	 */
	UFUNCTION(Exec)
	void Deed(int32 Number);

	UFUNCTION(Server, Reliable)
	void ServerDoDeed(const FString& DeedId);

	/**
	 * Server to this player: their character's nerve has broken (a failed Fear check). For Seconds the character runs
	 * from From by itself and the player's own steering is not heard; they can still look about. Then it is theirs again.
	 */
	UFUNCTION(Client, Reliable)
	void ClientFlee(FVector From, float Seconds);

	/**
	 * "TestFlee" in the console: the character runs for six seconds from a point two metres in front of it, as after a
	 * failed Fear check. For trying the running without playing a case up to something frightening.
	 */
	UFUNCTION(Exec)
	void TestFlee();

	/** Whether the character is running in terror and not the player's to steer. Local controllers only. */
	bool IsFleeing() const { return FleeTimeLeft > 0.0f; }

	virtual void PlayerTick(float DeltaTime) override;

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

	/** The deeds the notes last listed, in their order. */
	TArray<FString> NotesDeedIds;

	/** Whether the notes brought the cursor out (they list deeds to choose from). */
	bool bNotesCursor = false;

	/** When this player last tried a deed (server, world seconds). */
	double DeedAskedAt = -10.0;

	/** What the character runs from, how much longer, and which way it is running now. Local controllers only. */
	FVector FleeFrom = FVector::ZeroVector;
	float FleeTimeLeft = 0.0f;
	FVector FleeDirection = FVector::ForwardVector;
	/** How long it has made no headway (a wall): it then turns aside. */
	float FleeBlockedFor = 0.0f;
	bool bFleeTurnLeft = false;

	/** Takes the notes off the screen, and puts the cursor away if they brought it out. */
	void CloseNotes();

	/** The subtitles, put on the viewport if they aren't yet. Null without a viewport. */
	SVaesenSubtitles* GetSubtitles();
};
