#include "World/VaesenAnimal.h"

#include "Components/SceneComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/StaticMesh.h"
#include "Engine/World.h"
#include "GameFramework/GameStateBase.h"
#include "GameFramework/Pawn.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/PlayerState.h"
#include "Materials/MaterialInterface.h"
#include "Net/UnrealNetwork.h"
#include "UObject/ConstructorHelpers.h"
#include "World/VaesenCarriage.h"

namespace VaesenAnimal
{
	/** How far off a player is seen at all: with nobody nearer, an animal does nothing (and costs nothing). */
	constexpr double Sight = 8000.0;
	/** How often it thinks. */
	constexpr double ThinkEvery = 0.25;
}

AVaesenAnimal::AVaesenAnimal()
{
	PrimaryActorTick.bCanEverTick = true;
	bReplicates = true;
	// Where it is follows from its Move: nothing else is sent, and only to players near enough to see it.
	SetReplicatingMovement(false);
	SetNetUpdateFrequency(5.0f);
	SetNetCullDistanceSquared(FMath::Square(9000.0f));

	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));
	Visual = CreateDefaultSubobject<USceneComponent>(TEXT("Visual"));
	Visual->SetupAttachment(RootComponent);

	static ConstructorHelpers::FObjectFinder<UStaticMesh> Cube(TEXT("/Engine/BasicShapes/Cube"));
	// The grey-box colours the maps are built in: a dark, a brown and a grey coat.
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> Dark(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_DeadWood"));
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> Brown(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_Wood"));
	static ConstructorHelpers::FObjectFinder<UMaterialInterface> Grey(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/M_GB_Stone"));
	Coats = { Dark.Object, Brown.Object, Grey.Object };

	UStaticMesh* const Shape = Cube.Object;
	const auto Block = [this, Shape](const TCHAR* Name)
	{
		UStaticMeshComponent* const Made = CreateDefaultSubobject<UStaticMeshComponent>(Name);
		Made->SetupAttachment(Visual);
		Made->SetStaticMesh(Shape);
		// In nobody's way, and not to be used.
		Made->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		Made->SetCanEverAffectNavigation(false);
		return Made;
	};
	Body = Block(TEXT("Body"));
	Head = Block(TEXT("Head"));
	Tail = Block(TEXT("Tail"));
	for (int32 Leg = 0; Leg < 4; ++Leg)
	{
		Legs.Add(Block(*FString::Printf(TEXT("Leg%d"), Leg)));
	}
}

void AVaesenAnimal::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenAnimal, Move);
	DOREPLIFETIME(AVaesenAnimal, Mood);
}

void AVaesenAnimal::OnConstruction(const FTransform& Transform)
{
	Super::OnConstruction(Transform);
	Shape();
}

void AVaesenAnimal::Shape()
{
	// Each block: its middle and its size (cm), the animal standing on the origin and facing along X.
	const auto Put = [](UStaticMeshComponent* Block, const FVector& Middle, const FVector& Size, const FRotator& Turned = FRotator::ZeroRotator)
	{
		Block->SetRelativeLocation(Middle);
		Block->SetRelativeRotation(Turned);
		Block->SetRelativeScale3D(Size / 100.0);
		Block->SetVisibility(true);
	};

	switch (Kind)
	{
	case EVaesenAnimalKind::Cat:
		Put(Body, FVector(0.0, 0.0, 22.0), FVector(44.0, 14.0, 14.0));
		Put(Head, FVector(26.0, 0.0, 31.0), FVector(13.0, 12.0, 12.0));
		Put(Tail, FVector(-24.0, 0.0, 38.0), FVector(4.0, 4.0, 28.0), FRotator(-15.0, 0.0, 0.0));
		for (int32 Leg = 0; Leg < 4; ++Leg)
		{
			Put(Legs[Leg], FVector(Leg < 2 ? 15.0 : -15.0, Leg % 2 ? 5.0 : -5.0, 8.0), FVector(4.0, 4.0, 16.0));
		}
		break;
	case EVaesenAnimalKind::Dog:
		Put(Body, FVector(0.0, 0.0, 46.0), FVector(70.0, 22.0, 24.0));
		Put(Head, FVector(42.0, 0.0, 63.0), FVector(22.0, 16.0, 16.0));
		Put(Tail, FVector(-38.0, 0.0, 64.0), FVector(5.0, 5.0, 28.0), FRotator(-35.0, 0.0, 0.0));
		for (int32 Leg = 0; Leg < 4; ++Leg)
		{
			Put(Legs[Leg], FVector(Leg < 2 ? 26.0 : -26.0, Leg % 2 ? 8.0 : -8.0, 17.0), FVector(6.0, 6.0, 34.0));
		}
		break;
	case EVaesenAnimalKind::Rat:
		Put(Body, FVector(0.0, 0.0, 6.0), FVector(18.0, 7.0, 7.0));
		Put(Head, FVector(11.0, 0.0, 6.0), FVector(7.0, 5.0, 5.0));
		Put(Tail, FVector(-17.0, 0.0, 4.0), FVector(16.0, 1.5, 1.5));
		for (int32 Leg = 0; Leg < 4; ++Leg)
		{
			Put(Legs[Leg], FVector(Leg < 2 ? 6.0 : -6.0, Leg % 2 ? 3.0 : -3.0, 1.5), FVector(2.0, 2.0, 3.0));
		}
		break;
	case EVaesenAnimalKind::Horse:
	case EVaesenAnimalKind::Cow:
	case EVaesenAnimalKind::Sheep:
	{
		// The same beast in three sizes: a horse stands tall with its head up, a cow is long and low-headed, a sheep small and round.
		const bool bHorse = Kind == EVaesenAnimalKind::Horse;
		const double Size = bHorse ? 1.0 : Kind == EVaesenAnimalKind::Cow ? 0.9 : 0.45;
		const double Back = (bHorse ? 140.0 : 125.0) * Size;
		Put(Body, FVector(0.0, 0.0, Back), FVector(190.0, bHorse ? 55.0 : 75.0, bHorse ? 70.0 : 80.0) * Size);
		Put(Head, FVector(120.0 * Size, 0.0, Back + (bHorse ? 70.0 : 5.0) * Size), FVector(60.0, 28.0, 32.0) * Size, FRotator(bHorse ? -35.0 : -10.0, 0.0, 0.0));
		Put(Tail, FVector(-98.0 * Size, 0.0, Back - 20.0 * Size), FVector(8.0, 8.0, 70.0) * Size);
		for (int32 Leg = 0; Leg < 4; ++Leg)
		{
			Put(Legs[Leg], FVector((Leg < 2 ? 70.0 : -70.0) * Size, (Leg % 2 ? 18.0 : -18.0) * Size, (Back - 35.0 * Size) / 2.0), FVector(14.0 * Size, 14.0 * Size, Back - 35.0 * Size));
		}
		break;
	}
	default:
		// A hen; a pigeon is the same, smaller.
		Put(Body, FVector(0.0, 0.0, 22.0), FVector(22.0, 14.0, 16.0));
		Put(Head, FVector(12.0, 0.0, 36.0), FVector(8.0, 8.0, 8.0));
		Put(Tail, FVector(-13.0, 0.0, 33.0), FVector(4.0, 10.0, 12.0));
		for (int32 Leg = 0; Leg < 4; ++Leg)
		{
			Put(Legs[Leg], FVector(0.0, Leg % 2 ? 4.0 : -4.0, 7.0), FVector(2.0, 2.0, 14.0));
			Legs[Leg]->SetVisibility(Leg < 2);
		}
		Visual->SetRelativeScale3D(FVector(Kind == EVaesenAnimalKind::Pigeon ? 0.6 : 1.0));
		break;
	}

	UMaterialInterface* const Coat = Coats.Num() > 0 ? Coats[FMath::Abs(Seed) % Coats.Num()].Get() : nullptr;
	if (Coat)
	{
		Body->SetMaterial(0, Coat);
		Head->SetMaterial(0, Coat);
		Tail->SetMaterial(0, Coat);
		for (UStaticMeshComponent* const Leg : Legs)
		{
			Leg->SetMaterial(0, Coat);
		}
	}
}

void AVaesenAnimal::Temper()
{
	FRandomStream Born(Seed * 7919 + static_cast<int32>(Kind) * 104729);
	Bold = Born.FRand();
	Friendly = Born.FRand();
	Curious = Born.FRand();
	Lively = Born.FRand();

	switch (Kind)
	{
	case EVaesenAnimalKind::Cat:
		// Cats keep to themselves more than not, and to a yard or two.
		Friendly *= 0.85f;
		WalkPace = 85.0f;
		RunPace = 720.0f;
		Range = 1500.0f;
		Leash = 2600.0f;
		break;
	case EVaesenAnimalKind::Dog:
		// Dogs are bolder and fonder of people, and go further.
		Bold = 0.35f + Bold * 0.65f;
		Friendly = 0.25f + Friendly * 0.75f;
		WalkPace = 150.0f;
		RunPace = 650.0f;
		Range = 3000.0f;
		Leash = 6000.0f;
		break;
	case EVaesenAnimalKind::Rat:
		Bold *= 0.3f;
		Friendly = 0.0f;
		Lively = 0.6f + Lively * 0.4f;
		WalkPace = 110.0f;
		RunPace = 520.0f;
		Range = 900.0f;
		Leash = 1800.0f;
		break;
	case EVaesenAnimalKind::Horse:
	case EVaesenAnimalKind::Cow:
	case EVaesenAnimalKind::Sheep:
		// Beasts at pasture: they let people walk among them, and only move off from what comes at a run.
		Bold = Kind == EVaesenAnimalKind::Sheep ? 0.4f + Bold * 0.3f : 0.75f + Bold * 0.25f;
		Friendly = 0.0f;
		Curious *= 0.5f;
		Lively *= 0.5f;
		WalkPace = 70.0f;
		RunPace = Kind == EVaesenAnimalKind::Horse ? 800.0f : 450.0f;
		Range = 2500.0f;
		Leash = 4500.0f;
		break;
	default:
		// Hens and pigeons come to nobody and get out of everybody's way, but not far.
		Bold = 0.2f + Bold * 0.4f;
		Friendly = 0.0f;
		Lively = 0.5f + Lively * 0.5f;
		WalkPace = 60.0f;
		RunPace = Kind == EVaesenAnimalKind::Pigeon ? 520.0f : 330.0f;
		Range = Kind == EVaesenAnimalKind::Pigeon ? 1200.0f : 600.0f;
		Leash = 2400.0f;
		break;
	}

	if (bTethered)
	{
		// As far as the rope lets it, and never off it.
		Bold = 1.0f;
		Range = 90.0f;
		Leash = 100000.0f;
	}
}

void AVaesenAnimal::BeginPlay()
{
	Super::BeginPlay();
	Shape();
	Temper();

	if (HasAuthority())
	{
		Dice.Initialize(Seed * 31 + 17);
		Home = GetActorLocation();
		GroundAt(Home);
		const double Now = FMath::Max(ServerNow(), 0.01);
		Stay(Home, GetActorRotation().Yaw, EVaesenAnimalMood::Resting, Now);
		NextIdleAt = Now + Dice.FRandRange(2.0f, 20.0f);

		// A server that shows nothing only needs to know roughly where the animal is.
		if (GetNetMode() == NM_DedicatedServer)
		{
			SetActorTickInterval(VaesenAnimal::ThinkEvery);
		}
	}
}

double AVaesenAnimal::ServerNow() const
{
	const UWorld* const World = GetWorld();
	const AGameStateBase* const State = World ? World->GetGameState() : nullptr;
	return State ? State->GetServerWorldTimeSeconds() : (World ? World->GetTimeSeconds() : 0.0);
}

FVector AVaesenAnimal::PlaceAt(double Now, bool& bOutMoving) const
{
	const double Way = FVector::Dist(Move.From, Move.Goal);
	const double Gone = FMath::Max(0.0, Now - Move.StartedAt) * Move.Pace;
	bOutMoving = Gone < Way;
	return bOutMoving ? FMath::Lerp(Move.From, Move.Goal, Gone / Way) : Move.Goal;
}

void AVaesenAnimal::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);

	// Nothing heard from the server yet: it stays where the map has it.
	if (Move.StartedAt <= 0.0)
	{
		return;
	}

	const double Now = ServerNow();
	const FVector Here = PlaceAt(Now, bMoving);
	SetActorLocation(Here);

	if (GetNetMode() != NM_DedicatedServer)
	{
		// Facing the way it goes, or the way it stopped to look; turning quickly but not at once.
		const float Yaw = bMoving ? static_cast<float>((Move.Goal - Move.From).Rotation().Yaw) : Move.RestYaw;
		SetActorRotation(FMath::RInterpTo(GetActorRotation(), FRotator(0.0, Yaw, 0.0), DeltaSeconds, 8.0f));

		// A bob in its step, quicker when it runs; sitting back on its haunches when it has stopped by someone or to rest.
		const bool bSits = !bMoving && (Kind == EVaesenAnimalKind::Cat || Kind == EVaesenAnimalKind::Dog) && (Mood == EVaesenAnimalMood::Resting || Mood == EVaesenAnimalMood::Greeting || Mood == EVaesenAnimalMood::Watching);
		const float Step = bMoving ? FMath::Abs(FMath::Sin(static_cast<float>(Now) * (Move.Pace > WalkPace * 2.0f ? 16.0f : 9.0f))) * (Kind == EVaesenAnimalKind::Pigeon && Mood == EVaesenAnimalMood::Fleeing ? 45.0f : Kind == EVaesenAnimalKind::Dog || Kind == EVaesenAnimalKind::Horse ? 4.0f : 2.0f) : 0.0f;
		const FRotator Pose(bSits ? 22.0f : 0.0f, 0.0f, 0.0f);
		Visual->SetRelativeLocation(FVector(0.0, 0.0, Step));
		Visual->SetRelativeRotation(FMath::RInterpTo(Visual->GetRelativeRotation(), Pose, DeltaSeconds, 5.0f));
	}

	if (HasAuthority() && Now - ThoughtAt >= VaesenAnimal::ThinkEvery)
	{
		const float Elapsed = static_cast<float>(FMath::Min(Now - ThoughtAt, 1.0));
		ThoughtAt = Now;
		Think(Now, Elapsed);
	}
}

bool AVaesenAnimal::GroundAt(FVector& Point) const
{
	FHitResult Hit;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenAnimalGround), false, this);
	if (GetWorld()->LineTraceSingleByObjectType(Hit, Point + FVector(0.0, 0.0, 1500.0), Point - FVector(0.0, 0.0, 1500.0), FCollisionObjectQueryParams(ECC_WorldStatic), Params))
	{
		Point = Hit.ImpactPoint;
		return true;
	}
	return false;
}

float& AVaesenAnimal::TrustIn(const APawn* Pawn)
{
	return Trust.FindOrAdd(Pawn ? Pawn->GetPlayerState() : nullptr);
}

void AVaesenAnimal::Stay(const FVector& Here, float Yaw, EVaesenAnimalMood NewMood, double Now)
{
	Move.From = Move.Goal = Here;
	Move.Pace = 0.0f;
	Move.StartedAt = Now;
	Move.RestYaw = Yaw;
	Mood = NewMood;
	ArriveAt = Now;
}

bool AVaesenAnimal::SetOut(const FVector& Here, FVector Goal, float Pace, EVaesenAnimalMood NewMood, double Now)
{
	// Up to what is in the way, a little above the ground.
	const FVector Lift(0.0, 0.0, 30.0);
	FHitResult Hit;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenAnimalWay), false, this);
	if (GetWorld()->LineTraceSingleByObjectType(Hit, Here + Lift, FVector(Goal.X, Goal.Y, Here.Z) + Lift, FCollisionObjectQueryParams(ECC_WorldStatic), Params))
	{
		Goal = Hit.ImpactPoint - (Goal - Here).GetSafeNormal2D() * 45.0;
	}
	Goal.Z = Here.Z;

	// Onto the ground there, if it is ground an animal would take: not down a quay into the river, not up a wall.
	const double Way = FVector::Dist2D(Here, Goal);
	FVector Ground = Goal + FVector(0.0, 0.0, 200.0);
	FHitResult Floor;
	if (Way < 40.0 || !GetWorld()->LineTraceSingleByObjectType(Floor, Ground, Goal - FVector(0.0, 0.0, 600.0), FCollisionObjectQueryParams(ECC_WorldStatic), Params)
		|| FMath::Abs(Floor.ImpactPoint.Z - Here.Z) > 40.0 + Way * 0.45)
	{
		return false;
	}

	Move.From = Here;
	Move.Goal = Floor.ImpactPoint;
	Move.Pace = Pace;
	Move.StartedAt = Now;
	Move.RestYaw = static_cast<float>((Move.Goal - Here).Rotation().Yaw);
	Mood = NewMood;
	ArriveAt = Now + FVector::Dist(Move.From, Move.Goal) / FMath::Max(Pace, 1.0f);
	return true;
}

void AVaesenAnimal::Think(double Now, float Elapsed)
{
	bool bUnderWay = false;
	const FVector Here = PlaceAt(Now, bUnderWay);

	// Whoever is nearest.
	const APawn* Nearest = nullptr;
	double Distance = VaesenAnimal::Sight;
	for (FConstPlayerControllerIterator It = GetWorld()->GetPlayerControllerIterator(); It; ++It)
	{
		const APlayerController* const Player = It->Get();
		const APawn* const Pawn = Player ? Player->GetPawn() : nullptr;
		if (Pawn && FVector::Dist2D(Pawn->GetActorLocation(), Here) < Distance)
		{
			Distance = FVector::Dist2D(Pawn->GetActorLocation(), Here);
			Nearest = Pawn;
		}
	}
	// Nobody to see it: it is where it was when they come back.
	if (!Nearest)
	{
		return;
	}

	const FVector Theirs = Nearest->GetActorLocation();
	const FVector Away = (Here - Theirs).GetSafeNormal2D();
	const FVector Going = Nearest->GetVelocity();
	const double Speed = Going.Size2D();
	const bool bComing = FVector::DotProduct(Going.GetSafeNormal2D(), Away) > 0.5;
	const bool bCarriage = Nearest->IsA<AVaesenCarriage>();
	float& Trusted = TrustIn(Nearest);
	const float FacingThem = static_cast<float>((-Away).Rotation().Yaw);

	// Run at, or a carriage bearing down: off it goes. A bold animal lets them come near first, and so does one that
	// knows them.
	const double Scare = bCarriage ? 1100.0 : FMath::Lerp(950.0, 230.0, Bold) * (1.0 - 0.7 * Trusted);
	if (!bTethered && Distance < Scare && bComing && Speed > (bCarriage ? 200.0 : 380.0))
	{
		if (Mood != EVaesenAnimalMood::Fleeing || !bUnderWay)
		{
			const FVector Off = Away.RotateAngleAxis(Dice.FRandRange(-40.0f, 40.0f), FVector::UpVector);
			const double Far = (Kind == EVaesenAnimalKind::Hen ? 350.0 : FMath::Lerp(1500.0, 700.0, Bold)) * Dice.FRandRange(0.8f, 1.2f);
			// (A pigeon goes as far as a cat: it is its fluttering that is short.)
			// If there is no way straight off, to either side.
			if (!SetOut(Here, Here + Off * Far, RunPace, EVaesenAnimalMood::Fleeing, Now)
				&& !SetOut(Here, Here + Off.RotateAngleAxis(80.0f, FVector::UpVector) * Far, RunPace, EVaesenAnimalMood::Fleeing, Now))
			{
				SetOut(Here, Here + Off.RotateAngleAxis(-80.0f, FVector::UpVector) * Far, RunPace, EVaesenAnimalMood::Fleeing, Now);
			}
			if (!bCarriage)
			{
				Trusted = FMath::Max(0.0f, Trusted - 0.2f);
			}
			ScaredAt = Now;
		}
		return;
	}
	if (Mood == EVaesenAnimalMood::Fleeing && bUnderWay)
	{
		return;
	}

	// Someone quiet close by is someone to get used to.
	if (!bCarriage && Distance < 600.0 && Speed < 170.0)
	{
		Trusted = FMath::Min(1.0f, Trusted + 0.03f * Elapsed);
	}

	// Strayed too far: home.
	if (FVector::Dist2D(Here, Home) > Leash)
	{
		if (Mood != EVaesenAnimalMood::GoingHome || !bUnderWay)
		{
			if (!SetOut(Here, Home, WalkPace * 1.6f, EVaesenAnimalMood::GoingHome, Now))
			{
				// No straight way back: it lives here now.
				Home = Here;
			}
		}
		return;
	}

	// Someone it likes, walking calmly: it comes over, and keeps them company for as long as they stay (a dog comes
	// along, as far as it goes from home).
	const float Liking = Friendly + Trusted * 0.6f;
	const float Needed = Kind == EVaesenAnimalKind::Cat ? 0.8f : 0.6f;
	if (!bCarriage && (Kind == EVaesenAnimalKind::Cat || Kind == EVaesenAnimalKind::Dog) && Liking > Needed && Distance < 1400.0 && Speed < 320.0 && Now - ScaredAt > 8.0)
	{
		if (Distance > 190.0)
		{
			const FVector Beside = Theirs + Away * 110.0;
			if (!bUnderWay || Mood != EVaesenAnimalMood::Approaching || FVector::Dist2D(Move.Goal, Beside) > 120.0)
			{
				if (!SetOut(Here, FVector(Beside.X, Beside.Y, Here.Z), Kind == EVaesenAnimalKind::Dog ? WalkPace * 2.2f : WalkPace * 1.4f, EVaesenAnimalMood::Approaching, Now) && bUnderWay)
				{
					Stay(Here, FacingThem, EVaesenAnimalMood::Watching, Now);
				}
			}
		}
		else if (!bUnderWay)
		{
			// A cat winds round their legs now and then; otherwise it sits by them, looking up.
			if (Kind == EVaesenAnimalKind::Cat && Mood == EVaesenAnimalMood::Greeting && Now >= NextIdleAt
				&& SetOut(Here, Theirs + Away.RotateAngleAxis(Dice.FRand() < 0.5f ? 110.0f : -110.0f, FVector::UpVector) * 80.0, WalkPace * 0.8f, EVaesenAnimalMood::Greeting, Now))
			{
				NextIdleAt = Now + Dice.FRandRange(2.5f, 6.0f);
			}
			else if (Mood != EVaesenAnimalMood::Greeting || FMath::Abs(FRotator::NormalizeAxis(Move.RestYaw - FacingThem)) > 25.0f)
			{
				const bool bNew = Mood != EVaesenAnimalMood::Greeting;
				Stay(Here, FacingThem, EVaesenAnimalMood::Greeting, Now);
				if (bNew)
				{
					NextIdleAt = Now + Dice.FRandRange(2.0f, 4.0f);
				}
			}
		}
		return;
	}

	if (bUnderWay)
	{
		return;
	}

	// Someone near enough to be worth a look: it stops what it was about and watches them a while.
	if (Distance < FMath::Lerp(450.0, 1100.0, Curious) && (Kind == EVaesenAnimalKind::Cat || Kind == EVaesenAnimalKind::Dog || Kind == EVaesenAnimalKind::Horse))
	{
		if (Mood != EVaesenAnimalMood::Watching && Now >= NextIdleAt)
		{
			Stay(Here, FacingThem, EVaesenAnimalMood::Watching, Now);
			NextIdleAt = Now + Dice.FRandRange(3.0f, 7.0f);
			return;
		}
		if (Mood == EVaesenAnimalMood::Watching && Now < NextIdleAt)
		{
			if (FMath::Abs(FRotator::NormalizeAxis(Move.RestYaw - FacingThem)) > 20.0f)
			{
				Move.RestYaw = FacingThem;
			}
			return;
		}
	}

	// Its own business: a wander within its range, or a rest. A lively one wanders more and rests less.
	if (Now < NextIdleAt)
	{
		return;
	}
	if (Dice.FRand() < 0.35f + Lively * 0.5f)
	{
		const FVector To = Home + FVector(Dice.FRandRange(-Range, Range), Dice.FRandRange(-Range, Range), 0.0);
		if (SetOut(Here, FVector(To.X, To.Y, Here.Z), WalkPace * Dice.FRandRange(0.8f, 1.3f), EVaesenAnimalMood::Wandering, Now))
		{
			NextIdleAt = ArriveAt + Dice.FRandRange(1.0f, Kind == EVaesenAnimalKind::Hen || Kind == EVaesenAnimalKind::Pigeon ? 4.0f : 10.0f);
			return;
		}
	}
	Stay(Here, Move.RestYaw + Dice.FRandRange(-60.0f, 60.0f), EVaesenAnimalMood::Resting, Now);
	NextIdleAt = Now + Dice.FRandRange(4.0f, FMath::Lerp(40.0f, 12.0f, Lively));
}
