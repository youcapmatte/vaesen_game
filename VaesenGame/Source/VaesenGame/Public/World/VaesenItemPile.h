#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Actor.h"
#include "VaesenItemPile.generated.h"

class AVaesenBaseCharacter;
class AVaesenPlayerCharacter;
class UBoxComponent;
class UInstancedStaticMeshComponent;
class UVaesenAffordanceComponent;
class UVaesenInteractionComponent;
class UVaesenInventoryComponent;
class UVaesenItem;

/** What a pile of items in the world is, and what it offers NPCs. (FVaesenItemStack is a stack in an inventory.) */
USTRUCT(BlueprintType)
struct FVaesenItemPileSetup
{
	GENERATED_BODY()

	/** What lies in it, e.g. "/Script/VaesenGame.VaesenLibraryBook". */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	TSoftClassPtr<UVaesenItem> Item;

	/** What the card calls it, e.g. "Returned books". */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FString Name;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile", meta = (ClampMin = "0"))
	int32 Count = 0;

	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile", meta = (ClampMin = "1"))
	int32 Capacity = 10;

	/** Standing side by side, as on a shelf. Off: lying on each other, as in a pile. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	bool bInRow = false;

	/** What NPCs ask for to take one from it, e.g. "take-book". None: they don't. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FName TakeKind;

	/** "taking a returned book from the pile". */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FString TakeDoing;

	/** "took a returned book from the pile": what the NPC remembers. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FString TakeDone;

	/** What NPCs ask for to put one in it, e.g. "shelve-book". None: they don't. */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FName PutKind;

	/** "putting a book on the shelf". */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FString PutDoing;

	/** "put a book on the shelf". */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile")
	FString PutDone;

	/** How long an NPC takes over either (seconds). */
	UPROPERTY(EditAnywhere, BlueprintReadOnly, Config, Category = "Pile", meta = (ClampMin = "0", Units = "s"))
	float Seconds = 3.0f;
};

/**
 * A number of the same item in the world, which players and NPCs take from and put back: a pile of returned books, a
 * shelf, firewood, plates. How many there are is the server's to say; everyone sees that many. They are not physics
 * objects and not items until someone takes one: it is then an ordinary item in that character's inventory.
 *
 * The actor stands where the items lie, with its X towards whoever uses it. A player who carries one puts it in, and
 * takes one otherwise (or when it is full).
 */
UCLASS()
class VAESENGAME_API AVaesenItemPile : public AActor
{
	GENERATED_BODY()

public:
	AVaesenItemPile();

	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** Server: what it is. Before BeginPlay. */
	void SetUp(const FVaesenItemPileSetup& NewSetup);

	/** Server: one from here into Inventory. False when there is none, or no room for it. */
	bool TakeOne(UVaesenInventoryComponent& Inventory);

	/** Server: one from Inventory in here. False when they have none, or it is full. */
	bool PutOne(UVaesenInventoryComponent& Inventory);

	bool CanTakeOne(const UVaesenInventoryComponent& Inventory) const;
	bool CanPutOne(const UVaesenInventoryComponent& Inventory) const;

	UFUNCTION(BlueprintPure, Category = "Pile")
	int32 GetCount() const { return Count; }

	int32 GetCapacity() const { return Setup.Capacity; }
	const FString& GetPileName() const { return Setup.Name; }

protected:
	virtual void BeginPlay() override;

	/** Server: a player used it. */
	UFUNCTION()
	void OnUsed(AVaesenPlayerCharacter* Character);

	/** On the machine of the player who looks at it: what using it would do. */
	UFUNCTION()
	void OnLookedAt(AVaesenPlayerCharacter* Character);

	UFUNCTION()
	void OnLookedAway(AVaesenPlayerCharacter* Character);

	/** The card's action, for the player who looks at it. Also when what they carry changes. */
	UFUNCTION()
	void ShowAction();

	UFUNCTION()
	void OnRep_Setup();

	UFUNCTION()
	void OnRep_Count();

	UPROPERTY(EditAnywhere, ReplicatedUsing = OnRep_Setup, Category = "Pile")
	FVaesenItemPileSetup Setup;

	UPROPERTY(ReplicatedUsing = OnRep_Count)
	int32 Count = 0;

	/** Where the items are, or would be: what the interaction trace finds, also when it is empty. Blocks nobody. */
	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Pile")
	TObjectPtr<UBoxComponent> Space;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Pile")
	TObjectPtr<UInstancedStaticMeshComponent> Items;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Pile")
	TObjectPtr<UVaesenInteractionComponent> InteractionComponent;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Pile")
	TObjectPtr<UVaesenAffordanceComponent> TakeAffordance;

	UPROPERTY(VisibleAnywhere, BlueprintReadOnly, Category = "Pile")
	TObjectPtr<UVaesenAffordanceComponent> PutAffordance;

private:
	void SetCount(int32 NewCount);
	/** The items drawn, the space they take and the card, for how it is now. */
	void Show();
	FTransform PlaceOf(int32 Index, const FVector& Size) const;

	/** The local player looking at it, if any. */
	TWeakObjectPtr<const AVaesenPlayerCharacter> LookedAtBy;
};
