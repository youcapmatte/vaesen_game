#pragma once

#include "CoreMinimal.h"
#include "Subsystems/WorldSubsystem.h"
#include "VaesenResidentSubsystem.generated.h"

class AVaesenBaseCharacter;
class AVaesenDoor;
class APlayerController;

/**
 * The people who live in Uppsala (Docs/Uppsala-Map.md, "The people"). On the server only.
 *
 * Scripts/Uppsala makes two files of them, in Content/Vaesen/Data/Uppsala: ways.json, where one can walk, and
 * residents.json, who lives where and how the week goes for each. Everybody is always somewhere: at a spot, or so far
 * along the way to the next. That costs next to nothing. Only those near a player have a body, which then walks the rest
 * of the way itself, opening doors and shutting them; when nobody is near any more the body goes and the reckoning
 * carries on from where it was.
 *
 * Those asleep, and those gone out of the quarter, have no body. Residents do not talk yet: they are NPCs that the NPC
 * director is not told of (AVaesenBaseCharacter::IsBystander). They look at a player who comes close.
 */
UCLASS(Config = Game)
class VAESENGAME_API UVaesenResidentSubsystem : public UTickableWorldSubsystem
{
	GENERATED_BODY()

public:
	virtual bool DoesSupportWorldType(const EWorldType::Type WorldType) const override;
	virtual void OnWorldBeginPlay(UWorld& InWorld) override;
	virtual void Tick(float DeltaTime) override;
	virtual TStatId GetStatId() const override { RETURN_QUICK_DECLARE_CYCLE_STAT(UVaesenResidentSubsystem, STATGROUP_Tickables); }

	/** One line on everybody whose name, trade, home or whereabouts has Filter in it, and how it has gone so far. */
	void Describe(const FString& Filter, FOutputDevice& Out) const;

	/** For testing: walks somebody from the street into every room of the places whose id has Filter in it. */
	void TestDoors(const FString& Filter, int32 Part, int32 Parts, bool bQuit);

	/** For testing: has the player stand on the square for so long, then says how everybody got on. */
	void Watch(float Minutes, bool bQuit);

protected:
	/** The map they live in: its name has this in it. Empty: nobody lives anywhere. */
	UPROPERTY(Config)
	FString Map = TEXT("L_Uppsala");

	/** The most of them with a body at one time. */
	UPROPERTY(Config)
	int32 MaxBodies = 24;

	/** How near a player somebody out of doors gets a body, and somebody indoors (cm). */
	UPROPERTY(Config)
	float OutdoorRange = 6500.0f;

	UPROPERTY(Config)
	float IndoorRange = 2200.0f;

	/** How far off somebody may appear in plain sight of a player (cm). Nearer, they wait until nobody looks. */
	UPROPERTY(Config)
	float AppearRange = 4500.0f;

private:
	struct FWay
	{
		int32 To = 0;
		float Length = 0.0f;
		/** Free ground to either side (cm); 0 indoors. */
		float Room = 0.0f;
	};

	/** From a minute of the day on, somebody goes to a spot and stays there. */
	struct FStay
	{
		int32 From = 0;
		int32 Node = 0;
		float Yaw = 0.0f;
		bool bHidden = false;
		FString Activity;
		FString Spot;
	};

	struct FHouse
	{
		FString Id;
		int32 Outside = 0;
		FVector Door = FVector::ZeroVector;
		TWeakObjectPtr<AVaesenDoor> Actor;
		/** Opened by a resident, who shuts it again; and locks it, if it was. */
		bool bOpened = false;
		bool bRelock = false;
		double LastUsed = 0.0;
	};

	struct FResident
	{
		FString Id;
		FString Name;
		FString Role;
		FString Home;
		uint32 Seed = 0;
		TArray<TArray<FStay>> Days;
		int32 Week[7] = {};

		/** What they are doing: a stay of a day, the way to it, and how far along it they are. */
		int32 Day = INDEX_NONE;
		int32 Stay = INDEX_NONE;
		TArray<int32> Path;
		/** The points of the path, each on this person's own side of the way, and how far along each is. */
		TArray<FVector> Points;
		TArray<double> At;
		double Along = 0.0;
		bool bThere = true;
		/** Which side of the road, 0..1 of what there is room for. */
		float Lane = 0.5f;

		TWeakObjectPtr<AVaesenBaseCharacter> Body;
		int32 Next = 0;
		float StuckFor = 0.0f;
		double Nearest = 0.0;
		FVector Before = FVector::ZeroVector;
		TWeakObjectPtr<APawn> LooksAt;
		double LookUntil = 0.0;
		bool bTest = false;
	};

	struct FOnlooker
	{
		FVector Eyes = FVector::ZeroVector;
		FVector Looks = FVector::ForwardVector;
		TWeakObjectPtr<APawn> Pawn;
		double ArrivedAt = 0.0;
	};

	bool Load();
	int32 FindWeekday() const;
	const FStay* GetStay(const FResident& One) const;
	bool FindPath(int32 From, int32 To, TArray<int32>& OutPath) const;
	/** Sets off from a node to the one given; false if one cannot get there. */
	bool SetOff(FResident& One, int32 From, int32 To) const;
	/** Where everybody is by the timetable alone: at the start, and when the clock has been moved. */
	void PutEverybody(int32 Weekday, double Minute);
	void PutOne(FResident& One, int32 Weekday, double Minute) const;
	void Advance(FResident& One, int32 Weekday, double Minute, float DeltaTime);
	FVector WhereIs(const FResident& One, FVector* OutAhead = nullptr) const;
	bool IsIndoors(const FResident& One) const;

	void LookForPlayers();
	bool IsSeen(const FVector& Where, float Within) const;
	void ChooseBodies();
	bool GiveBody(FResident& One);
	void TakeBody(FResident& One);
	void Walk(FResident& One, AVaesenBaseCharacter& Body, float DeltaTime);
	void UseDoors(const FResident& One, AVaesenBaseCharacter& Body);
	void ShutDoors();
	void LookAbout(FResident& One, AVaesenBaseCharacter& Body);
	void RunTest(float DeltaTime);

	TArray<FVector> Nodes;
	TArray<TArray<FWay>> Ways;
	TBitArray<> Indoors;
	TArray<FHouse> Houses;
	TMap<int32, int32> HouseByOutside;
	TMap<FString, TPair<int32, float>> Spots;
	TArray<FResident> Residents;
	TArray<FOnlooker> Onlookers;

	double LastMinute = -1.0;
	int32 LastWeekday = INDEX_NONE;
	float UntilChoice = 0.0f;
	/** What the search for a way used last time, kept so that it is not made anew each time. */
	mutable TArray<float> Cost;
	mutable TArray<int32> Came;

	/** How it has gone: journeys walked to their end in the body, and those that had to be helped on, and where. */
	int32 Walked = 0;
	TMap<FString, int32> Helped;

	/** The server's frames since they were last told of. */
	mutable int32 Frames = 0;
	mutable double FramesTime = 0.0;
	mutable double FrameLongest = 0.0;

	struct FTest
	{
		TArray<int32> Houses;
		int32 House = INDEX_NONE;
		float Clock = 0.0f;
		bool bPlaced = false;
		bool bQuit = false;
		int32 Rooms = 0;
		int32 Failed = 0;
		TArray<FResident> Walkers;
	};
	TUniquePtr<FTest> Test;
	FTimerHandle WatchTimer;
};
