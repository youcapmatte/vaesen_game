#include "World/VaesenTownLife.h"

#include "Components/AudioComponent.h"
#include "Components/ExponentialHeightFogComponent.h"
#include "Components/PointLightComponent.h"
#include "Components/SceneComponent.h"
#include "Components/StaticMeshComponent.h"
#include "Engine/ExponentialHeightFog.h"
#include "Engine/StaticMesh.h"
#include "Engine/Texture2D.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "Game/VaesenGameState.h"
#include "GameFramework/GameStateBase.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/RotatingMovementComponent.h"
#include "HAL/IConsoleManager.h"
#include "Kismet/KismetMaterialLibrary.h"
#include "Materials/MaterialInstanceDynamic.h"
#include "Materials/MaterialInterface.h"
#include "Materials/MaterialParameterCollection.h"
#include "Sound/SoundBase.h"
#include "TimerManager.h"
#include "World/VaesenWorldTime.h"

static TAutoConsoleVariable<float> CVarVaesenFalling(
	TEXT("Vaesen.Weather.Falling"), -1.0f,
	TEXT("How hard it rains (or snows), 0..1, on this machine only, for testing. Below 0: as the weather has it."), ECVF_Cheat);

namespace VaesenTownLife
{
	// The roofs known round the camera: RoofSide squares of RoofCell cm each way. The sheets of rain go 14 m out; M_UppsalaRain
	// and M_UppsalaSnow (CreateUppsalaGreybox.py, ROOFS_CM) know how far it all goes.
	constexpr int32 RoofSide = 128;
	constexpr double RoofCell = 25.0;
	/** Higher than anything: where nobody has looked yet it does not rain. */
	constexpr float RoofUnknown = 5000.0f;

	double ServerNow(const UWorld* World)
	{
		const AGameStateBase* const GameState = World ? World->GetGameState() : nullptr;
		return GameState ? GameState->GetServerWorldTimeSeconds() : (World ? World->GetTimeSeconds() : 0.0);
	}

	/** A number 0..1 that is always the same for the same cell. */
	float Chance(int32 Cell, int32 Salt)
	{
		uint32 Mixed = static_cast<uint32>(Cell) * 374761393u + static_cast<uint32>(Salt) * 668265263u;
		Mixed = (Mixed ^ (Mixed >> 13)) * 1274126177u;
		return static_cast<float>((Mixed ^ (Mixed >> 16)) & 0xFFFFu) / 65535.0f;
	}

	/** Chance, drifting smoothly from one cell to the next as X grows. */
	float Drift(double X, int32 Salt)
	{
		const int32 Cell = FMath::FloorToInt32(X);
		const float Along = static_cast<float>(X - Cell);
		return FMath::Lerp(Chance(Cell, Salt), Chance(Cell + 1, Salt), Along * Along * (3.0f - 2.0f * Along));
	}

	/** 1 at Middle, falling to 0 Width to either side. */
	float Around(float Hour, float Middle, float Width)
	{
		return FMath::Max(0.0f, 1.0f - FMath::Abs(Hour - Middle) / Width);
	}

	bool Eye(const UWorld* World, FVector& OutEye)
	{
		const APlayerController* const Player = World ? World->GetFirstPlayerController() : nullptr;
		if (!Player)
		{
			return false;
		}
		FRotator Looking;
		Player->GetPlayerViewPoint(OutEye, Looking);
		return true;
	}

	/** Heard this far off and no further, and from where it is. */
	void HeardWithin(UAudioComponent* Voice, float Radius)
	{
		Voice->bOverrideAttenuation = true;
		Voice->AttenuationOverrides.bAttenuate = true;
		Voice->AttenuationOverrides.bSpatialize = true;
		Voice->AttenuationOverrides.AttenuationShapeExtents = FVector(Radius * 0.08f);
		Voice->AttenuationOverrides.FalloffDistance = Radius;
	}
}

// ---------------------------------------------------------------- The ambience

AVaesenTownAmbience::AVaesenTownAmbience()
{
	PrimaryActorTick.bCanEverTick = true;
	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));

	const auto Sheet = [this](const TCHAR* Name)
	{
		UStaticMeshComponent* const Made = CreateDefaultSubobject<UStaticMeshComponent>(Name);
		Made->SetupAttachment(RootComponent);
		Made->SetUsingAbsoluteLocation(true);
		Made->SetUsingAbsoluteRotation(true);
		Made->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		Made->SetCastShadow(false);
		Made->SetVisibility(false);
		return Made;
	};
	Rain = Sheet(TEXT("Rain"));
	Snow = Sheet(TEXT("Snow"));

	const auto Loop = [this](const TCHAR* Name)
	{
		UAudioComponent* const Made = CreateDefaultSubobject<UAudioComponent>(Name);
		Made->SetupAttachment(RootComponent);
		Made->bAutoActivate = false;
		// All round the listener, wherever they are.
		Made->bAllowSpatialization = false;
		return Made;
	};
	RainAudio = Loop(TEXT("RainAudio"));
	WindAudio = Loop(TEXT("WindAudio"));

	for (int32 Index = 0; Index < 10; ++Index)
	{
		UPointLightComponent* const Lamp = CreateDefaultSubobject<UPointLightComponent>(*FString::Printf(TEXT("LampLight%d"), Index));
		Lamp->SetupAttachment(RootComponent);
		Lamp->SetUsingAbsoluteLocation(true);
		Lamp->SetMobility(EComponentMobility::Movable);
		Lamp->SetCastShadows(false);
		Lamp->SetIntensity(0.0f);
		Lamp->SetAttenuationRadius(1500.0f);
		Lamp->SetLightColor(FLinearColor(1.0f, 0.74f, 0.42f));
		LampLights.Add(Lamp);
	}
}

AVaesenTownAmbience* AVaesenTownAmbience::Get(const UWorld* World)
{
	if (World)
	{
		for (TActorIterator<AVaesenTownAmbience> It(World); It; ++It)
		{
			return *It;
		}
	}
	return nullptr;
}

FVaesenTownState AVaesenTownAmbience::Compute(const UWorld* World, bool bWinter)
{
	using namespace VaesenTownLife;
	FVaesenTownState Out;

	const AVaesenWorldTime* const Clock = AVaesenWorldTime::Get(World);
	Out.Hour = Clock ? static_cast<float>(Clock->GetMinute() / 60.0) : 12.0f;
	const float Hour = Out.Hour;

	// The sun is down at half past five and up at seven (AVaesenWorldTime).
	Out.Night = Hour >= 12.0f ? FMath::SmoothStep(17.0f, 18.25f, Hour) : 1.0f - FMath::SmoothStep(6.25f, 7.25f, Hour);
	// From six in the evening the windows go dark one by one, till two; from five the early risers light theirs.
	const float SinceDusk = Hour >= 12.0f ? Hour - 18.0f : Hour + 6.0f;
	Out.Late = FMath::Clamp(SinceDusk / 8.0f, 0.0f, 1.0f);
	if (SinceDusk > 11.0f)
	{
		Out.Late = FMath::Lerp(1.0f, 0.7f, FMath::Clamp((SinceDusk - 11.0f) / 1.5f, 0.0f, 1.0f));
	}
	Out.Smoke = 0.55f + 0.45f * FMath::Max(Around(Hour, 7.5f, 2.0f), Around(Hour, 18.5f, 3.0f));

	// The weather drifts with a time of its own, the same on every server of a map everyone shares: a few minutes of
	// this, a few of that. Until the server has said what it is, the weather is calm.
	const AVaesenGameState* const GameState = World ? World->GetGameState<AVaesenGameState>() : nullptr;
	double Now = 0.0;
	if (!GameState || !GameState->GetWeatherTime(Now))
	{
		return Out;
	}
	float Falling = FMath::Clamp((Drift(Now / 420.0, 11) - 0.62f) * 5.0f, 0.0f, 1.0f);
	if (const float Told = CVarVaesenFalling.GetValueOnGameThread(); Told >= 0.0f)
	{
		Falling = FMath::Min(Told, 1.0f);
	}
	Out.Rain = bWinter ? 0.0f : Falling;
	Out.Snow = bWinter ? Falling : 0.0f;
	Out.Fog = FMath::Clamp((Drift(Now / 600.0, 23) - 0.68f) * 4.0f, 0.0f, 1.0f);
	Out.Mist = FMath::Clamp(Around(Hour, 6.0f, 2.5f) * (0.4f + 0.6f * Drift(Now / 900.0, 31)) + Out.Fog * 0.4f, 0.0f, 1.0f);
	Out.Wind = 0.25f + 0.75f * Drift(Now / 180.0, 47);

	// Some nights, between eleven and four.
	const bool bSmallHours = Hour >= 23.0f || Hour < 4.0f;
	Out.Uncanny = bSmallHours ? FMath::Clamp((Drift(Now / 700.0, 59) - 0.6f) * 5.0f, 0.0f, 1.0f) : 0.0f;
	return Out;
}

void AVaesenTownAmbience::BeginPlay()
{
	Super::BeginPlay();

	if (HasAuthority())
	{
		// A moment for whoever else sets the world's clock; then, if nobody has, this does.
		GetWorldTimerManager().SetTimer(ClockTimer, this, &AVaesenTownAmbience::StartClock, 3.0f, false);
	}

	if (GetNetMode() == NM_DedicatedServer)
	{
		SetActorTickEnabled(false);
		return;
	}

	Rain->SetStaticMesh(RainMesh);
	Snow->SetStaticMesh(SnowMesh);

	// What is overhead, for the materials of both to leave out what would fall through it.
	const int32 Squares = VaesenTownLife::RoofSide * VaesenTownLife::RoofSide;
	RoofHeights.Init(FFloat16(VaesenTownLife::RoofUnknown), Squares);
	RoofCells.Init(FIntPoint(MAX_int32, MAX_int32), Squares);
	Roofs = UTexture2D::CreateTransient(VaesenTownLife::RoofSide, VaesenTownLife::RoofSide, PF_R16F, NAME_None,
		TConstArrayView64<uint8>(reinterpret_cast<const uint8*>(RoofHeights.GetData()), RoofHeights.Num() * sizeof(FFloat16)));
	if (Roofs)
	{
		Roofs->SRGB = false;
		Roofs->AddressX = TA_Wrap;
		Roofs->AddressY = TA_Wrap;
		Roofs->Filter = TF_Bilinear;
		Roofs->NeverStream = true;
		Roofs->UpdateResource();
		for (UStaticMeshComponent* const Sheet : { Rain.Get(), Snow.Get() })
		{
			if (UMaterialInstanceDynamic* const Look = Sheet->GetStaticMesh() ? Sheet->CreateDynamicMaterialInstance(0) : nullptr)
			{
				Look->SetTextureParameterValue(TEXT("Roofs"), Roofs);
				Look->SetScalarParameterValue(TEXT("RoofsKnown"), 1.0f);
			}
		}
	}
	if (RainSound)
	{
		RainAudio->SetSound(RainSound);
	}
	if (WindSound)
	{
		WindAudio->SetSound(WindSound);
	}
}

void AVaesenTownAmbience::StartClock()
{
	UWorld* const World = GetWorld();
	if (World && !AVaesenWorldTime::Get(World))
	{
		if (AVaesenWorldTime* const Clock = World->SpawnActor<AVaesenWorldTime>())
		{
			Clock->SetTime(StartHour * 60.0, 1440.0 / (FMath::Max(DayLengthMinutes, 1.0f) * 60.0), true);
		}
	}
}

void AVaesenTownAmbience::PlaceLampLights(const FVector& Eye)
{
	// The lamps nearest whoever looks get the real lights; the rest only glow.
	TArray<int32> Order;
	Order.Reserve(LampPlaces.Num());
	for (int32 Index = 0; Index < LampPlaces.Num(); ++Index)
	{
		if (FVector::DistSquared(LampPlaces[Index], Eye) < FMath::Square(9000.0))
		{
			Order.Add(Index);
		}
	}
	Order.Sort([this, &Eye](int32 A, int32 B) { return FVector::DistSquared(LampPlaces[A], Eye) < FVector::DistSquared(LampPlaces[B], Eye); });
	for (int32 Index = 0; Index < LampLights.Num(); ++Index)
	{
		const bool bUsed = Order.IsValidIndex(Index);
		LampLights[Index]->SetVisibility(bUsed && State.Night > 0.02f);
		if (bUsed)
		{
			LampLights[Index]->SetWorldLocation(LampPlaces[Order[Index]] - FVector(0.0, 0.0, 20.0));
		}
	}
}

void AVaesenTownAmbience::FindRoof(const FIntPoint& Cell, const FVector& Eye)
{
	using namespace VaesenTownLife;
	const FVector Top((Cell.X + 0.5) * RoofCell, (Cell.Y + 0.5) * RoofCell, Eye.Z + 15000.0);
	const FVector Bottom(Top.X, Top.Y, Eye.Z - 2000.0);

	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenRoofs), /*bTraceComplex*/ true);
	float Height = static_cast<float>(Bottom.Z);
	// Past whatever can move (a horse, a carriage, a door): it would leave a dry patch behind.
	for (int32 Try = 0; Try < 4; ++Try)
	{
		FHitResult Hit;
		if (!GetWorld()->LineTraceSingleByChannel(Hit, Top, Bottom, ECC_Visibility, Params))
		{
			break;
		}
		const UPrimitiveComponent* const What = Hit.GetComponent();
		if (!What || What->Mobility != EComponentMobility::Movable)
		{
			Height = static_cast<float>(Hit.ImpactPoint.Z);
			break;
		}
		Params.AddIgnoredComponent(What);
	}

	const int32 Index = (Cell.Y & (RoofSide - 1)) * RoofSide + (Cell.X & (RoofSide - 1));
	RoofHeights[Index] = FFloat16(Height / 100.0f);
	RoofCells[Index] = Cell;
}

void AVaesenTownAmbience::FindRoofs(const FVector& Eye)
{
	using namespace VaesenTownLife;
	if (!Roofs)
	{
		return;
	}

	const FIntPoint Middle(FMath::FloorToInt32(Eye.X / RoofCell), FMath::FloorToInt32(Eye.Y / RoofCell));
	if (Middle != RoofsMiddle)
	{
		// Somewhere else altogether: what is known is of no use, and would show for a moment.
		if (RoofsMiddle.X == MAX_int32 || FMath::Max(FMath::Abs(Middle.X - RoofsMiddle.X), FMath::Abs(Middle.Y - RoofsMiddle.Y)) > RoofSide / 2)
		{
			RoofHeights.Init(FFloat16(RoofUnknown), RoofSide * RoofSide);
			RoofCells.Init(FIntPoint(MAX_int32, MAX_int32), RoofSide * RoofSide);
		}
		RoofsMiddle = Middle;
		bRoofsMissing = true;
	}

	const FIntPoint Corner = Middle - FIntPoint(RoofSide / 2, RoofSide / 2);
	const auto CellAt = [&Corner](int32 Index) { return Corner + FIntPoint(Index % RoofSide, Index / RoofSide); };

	// The squares come into reach since last time (all of them at first, over half a second or so)...
	if (bRoofsMissing)
	{
		int32 Left = 512;
		bRoofsMissing = false;
		for (int32 Index = 0; Index < RoofSide * RoofSide; ++Index)
		{
			const FIntPoint Cell = CellAt(Index);
			if (RoofCells[(Cell.Y & (RoofSide - 1)) * RoofSide + (Cell.X & (RoofSide - 1))] != Cell)
			{
				if (Left-- <= 0)
				{
					bRoofsMissing = true;
					break;
				}
				FindRoof(Cell, Eye);
			}
		}
	}
	// ...and a few of the rest again, as houses may have been streamed in since.
	for (int32 Again = 0; Again < 64; ++Again)
	{
		FindRoof(CellAt(NextRoof), Eye);
		NextRoof = (NextRoof + 1) % (RoofSide * RoofSide);
	}

	const int32 Size = RoofHeights.Num() * sizeof(FFloat16);
	uint8* const Copy = static_cast<uint8*>(FMemory::Malloc(Size));
	FMemory::Memcpy(Copy, RoofHeights.GetData(), Size);
	Roofs->UpdateTextureRegions(0, 1, new FUpdateTextureRegion2D(0, 0, 0, 0, RoofSide, RoofSide), RoofSide * sizeof(FFloat16), sizeof(FFloat16), Copy,
		[](uint8* Data, const FUpdateTextureRegion2D* Region)
		{
			FMemory::Free(Data);
			delete Region;
		});
}

void AVaesenTownAmbience::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	UWorld* const World = GetWorld();
	State = Compute(World, bWinter);

	if (Collection)
	{
		const auto Tell = [this](const TCHAR* Name, float Value)
		{
			UKismetMaterialLibrary::SetScalarParameterValue(this, Collection, FName(Name), Value);
		};
		Tell(TEXT("Night"), State.Night);
		Tell(TEXT("Late"), State.Late);
		Tell(TEXT("Smoke"), State.Smoke);
		Tell(TEXT("Mist"), State.Mist);
		Tell(TEXT("Roost"), State.Night);
		Tell(TEXT("Uncanny"), State.Uncanny);
		Tell(TEXT("Rain"), State.Rain);
		Tell(TEXT("Snow"), State.Snow);
		Tell(TEXT("Wind"), State.Wind);
	}

	FVector Eye;
	if (!VaesenTownLife::Eye(World, Eye))
	{
		return;
	}

	// Rain and snow fall round whoever looks.
	Rain->SetVisibility(RainMesh && State.Rain > 0.02f);
	Snow->SetVisibility(SnowMesh && State.Snow > 0.02f);
	Rain->SetWorldLocation(Eye);
	Snow->SetWorldLocation(Eye);
	if (State.Rain > 0.02f || State.Snow > 0.02f)
	{
		FindRoofs(Eye);
	}

	if (RainSound)
	{
		const bool bRaining = State.Rain > 0.02f;
		if (bRaining && !RainAudio->IsPlaying())
		{
			RainAudio->Play();
		}
		else if (!bRaining && RainAudio->IsPlaying())
		{
			RainAudio->Stop();
		}
		RainAudio->SetVolumeMultiplier(FMath::Max(0.05f, State.Rain));
	}
	if (WindSound)
	{
		if (!WindAudio->IsPlaying())
		{
			WindAudio->Play();
		}
		WindAudio->SetVolumeMultiplier(0.05f + 0.6f * State.Wind * State.Wind);
	}

	// Fog and mist thicken the map's own fog.
	if (!bLookedForFog)
	{
		bLookedForFog = true;
		for (TActorIterator<AExponentialHeightFog> It(World); It; ++It)
		{
			Fog = *It;
			FogDensity = It->GetComponent() ? It->GetComponent()->FogDensity : -1.0f;
			break;
		}
	}
	if (Fog.IsValid() && Fog->GetComponent() && FogDensity >= 0.0f)
	{
		Fog->GetComponent()->SetFogDensity(FogDensity * (1.0f + 6.0f * State.Fog + 1.5f * State.Mist + 2.0f * FMath::Max(State.Rain, State.Snow)));
	}

	const double Now = World->GetTimeSeconds();
	if (Now - LampsPlacedAt > 0.5)
	{
		LampsPlacedAt = Now;
		PlaceLampLights(Eye);
	}
	for (UPointLightComponent* const Lamp : LampLights)
	{
		Lamp->SetIntensity(600.0f * State.Night);
	}
}

// ---------------------------------------------------------------- Sounds

AVaesenSoundSpot::AVaesenSoundSpot()
{
	PrimaryActorTick.bCanEverTick = true;
	PrimaryActorTick.TickInterval = 0.2f;
	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));
	for (int32 Index = 0; Index < 3; ++Index)
	{
		UAudioComponent* const Voice = CreateDefaultSubobject<UAudioComponent>(*FString::Printf(TEXT("Voice%d"), Index));
		Voice->SetupAttachment(RootComponent);
		Voice->bAutoActivate = false;
		Voices.Add(Voice);
	}
}

void AVaesenSoundSpot::BeginPlay()
{
	Super::BeginPlay();
	if (GetNetMode() == NM_DedicatedServer || !Sound)
	{
		SetActorTickEnabled(false);
		return;
	}

	for (UAudioComponent* const Voice : Voices)
	{
		Voice->SetSound(Sound);
		Voice->SetVolumeMultiplier(Volume);
		VaesenTownLife::HeardWithin(Voice, Radius);
	}
	Ambience = AVaesenTownAmbience::Get(GetWorld());
	// Not all at once, the smiths.
	NextAt = GetWorld()->GetTimeSeconds() + FMath::FRandRange(1.0f, 12.0f);
}

void AVaesenSoundSpot::Stroke()
{
	UAudioComponent* const Voice = Voices[NextVoice++ % Voices.Num()];
	Voice->Stop();
	Voice->Play();
}

void AVaesenSoundSpot::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	const UWorld* const World = GetWorld();
	const FVaesenTownState State = Ambience.IsValid() ? Ambience->GetState() : AVaesenTownAmbience::Compute(World, false);
	const double Now = World->GetTimeSeconds();

	FVector Eye;
	const bool bNear = VaesenTownLife::Eye(World, Eye) && FVector::DistSquared(Eye, GetActorLocation()) < FMath::Square(Radius * 1.1f);
	const bool bInHours = State.Hour >= FromHour && State.Hour < ToHour && (!bUncannyOnly || State.Uncanny > 0.3f);
	const int32 Hour = FMath::FloorToInt32(State.Hour);

	switch (Mode)
	{
	case EVaesenSoundMode::Loop:
	{
		UAudioComponent* const Voice = Voices[0];
		if (bNear && bInHours && !Voice->IsPlaying())
		{
			Voice->FadeIn(1.5f, Volume);
		}
		else if (!(bNear && bInHours) && Voice->IsPlaying())
		{
			Voice->FadeOut(1.5f, 0.0f);
		}
		break;
	}
	case EVaesenSoundMode::Strike:
	case EVaesenSoundMode::Ring:
		// A new hour (and not the one this machine came in on).
		if (LastHour >= 0 && Hour != LastHour)
		{
			if (Mode == EVaesenSoundMode::Strike)
			{
				Pending = Hour % 12 == 0 ? 12 : Hour % 12;
			}
			else if (Hours.Contains(Hour))
			{
				Pending = 30;
			}
			NextAt = Now;
		}
		LastHour = Hour;
		if (Pending > 0 && Now >= NextAt)
		{
			--Pending;
			NextAt = Now + (Mode == EVaesenSoundMode::Strike ? 2.6 : 1.3);
			if (bNear)
			{
				Stroke();
			}
		}
		break;
	case EVaesenSoundMode::NowAndThen:
		if (Now >= NextAt)
		{
			if (Pending <= 0)
			{
				Pending = FMath::RandRange(3, 8);
			}
			--Pending;
			NextAt = Now + (Pending > 0 ? FMath::FRandRange(0.42f, 0.6f) : FMath::FRandRange(5.0f, 18.0f));
			if (bNear && bInHours)
			{
				Stroke();
			}
		}
		break;
	}
}

// ---------------------------------------------------------------- The train and the steamboat

AVaesenPathMover::AVaesenPathMover()
{
	PrimaryActorTick.bCanEverTick = true;
	RootComponent = CreateDefaultSubobject<USceneComponent>(TEXT("Root"));
	RootComponent->SetMobility(EComponentMobility::Movable);
	Whistle = CreateDefaultSubobject<UAudioComponent>(TEXT("Whistle"));
	Whistle->SetupAttachment(RootComponent);
	Whistle->bAutoActivate = false;
}

USceneComponent* AVaesenPathMover::AddCar(float Behind)
{
	USceneComponent* const Car = NewObject<USceneComponent>(this);
	Car->SetMobility(EComponentMobility::Movable);
	Car->SetupAttachment(RootComponent);
	Car->SetUsingAbsoluteLocation(true);
	Car->SetUsingAbsoluteRotation(true);
	Car->RegisterComponent();
	Cars.Add(Car);
	Behinds.Add(Behind);
	return Car;
}

void AVaesenPathMover::AddBlock(USceneComponent* Car, UStaticMesh* Shape, const TCHAR* Look, const FVector& Middle, const FVector& Size, const FRotator& Turned)
{
	UStaticMeshComponent* const Block = NewObject<UStaticMeshComponent>(this);
	Block->SetMobility(EComponentMobility::Movable);
	Block->SetupAttachment(Car);
	Block->SetStaticMesh(Shape);
	if (UMaterialInterface* const Material = LoadObject<UMaterialInterface>(nullptr, *FString::Printf(TEXT("/Game/Vaesen/Maps/Gruvbo/Materials/%s.%s"), Look, Look)))
	{
		Block->SetMaterial(0, Material);
	}
	Block->SetRelativeLocation(Middle);
	Block->SetRelativeRotation(Turned);
	Block->SetRelativeScale3D(Size / 100.0);
	Block->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Block->RegisterComponent();
}

void AVaesenPathMover::BeginPlay()
{
	Super::BeginPlay();
	if (GetNetMode() == NM_DedicatedServer || Path.Num() < 2)
	{
		SetActorTickEnabled(false);
		return;
	}

	Lengths.Add(0.0);
	for (int32 Index = 1; Index < Path.Num(); ++Index)
	{
		Lengths.Add(Lengths.Last() + FVector::Dist(Path[Index - 1], Path[Index]));
	}

	UStaticMesh* const Cube = LoadObject<UStaticMesh>(nullptr, TEXT("/Engine/BasicShapes/Cube.Cube"));
	UStaticMesh* const Cylinder = LoadObject<UStaticMesh>(nullptr, TEXT("/Engine/BasicShapes/Cylinder.Cylinder"));
	if (Kind == EVaesenMoverKind::Train)
	{
		// The engine: boiler, cab, funnel and dome; a tender; three carriages. Each follows the line by itself.
		USceneComponent* const Engine = AddCar(0.0f);
		AddBlock(Engine, Cube, TEXT("M_GB_Iron"), FVector(-380.0, 0.0, 70.0), FVector(760.0, 230.0, 60.0));
		AddBlock(Engine, Cylinder, TEXT("M_GB_Iron"), FVector(-300.0, 0.0, 210.0), FVector(170.0, 170.0, 520.0), FRotator(90.0, 0.0, 0.0));
		AddBlock(Engine, Cube, TEXT("M_GB_DeadWood"), FVector(-650.0, 0.0, 250.0), FVector(200.0, 250.0, 260.0));
		AddBlock(Engine, Cylinder, TEXT("M_GB_Iron"), FVector(-110.0, 0.0, 350.0), FVector(55.0, 55.0, 150.0));
		AddBlock(Engine, Cylinder, TEXT("M_GB_Iron"), FVector(-330.0, 0.0, 315.0), FVector(70.0, 70.0, 60.0));
		USceneComponent* const Tender = AddCar(850.0f);
		AddBlock(Tender, Cube, TEXT("M_GB_Iron"), FVector(-250.0, 0.0, 160.0), FVector(500.0, 240.0, 220.0));
		for (int32 Index = 0; Index < 3; ++Index)
		{
			USceneComponent* const Carriage = AddCar(1450.0f + Index * 1250.0f);
			AddBlock(Carriage, Cube, TEXT("M_GB_Wood"), FVector(-575.0, 0.0, 215.0), FVector(1150.0, 260.0, 270.0));
			AddBlock(Carriage, Cube, TEXT("M_GB_Roof"), FVector(-575.0, 0.0, 360.0), FVector(1180.0, 280.0, 20.0));
			AddBlock(Carriage, Cube, TEXT("M_GB_Iron"), FVector(-575.0, 0.0, 55.0), FVector(1100.0, 200.0, 50.0));
		}
	}
	else
	{
		// A small paddle steamer: hull, deckhouse, funnel and the two paddle boxes.
		USceneComponent* const Boat = AddCar(0.0f);
		AddBlock(Boat, Cube, TEXT("M_GB_Wood"), FVector(-1100.0, 0.0, 60.0), FVector(2400.0, 480.0, 190.0));
		AddBlock(Boat, Cube, TEXT("M_GB_Wall"), FVector(-1250.0, 0.0, 260.0), FVector(1100.0, 320.0, 210.0));
		AddBlock(Boat, Cube, TEXT("M_GB_Roof"), FVector(-1250.0, 0.0, 372.0), FVector(1200.0, 360.0, 14.0));
		AddBlock(Boat, Cylinder, TEXT("M_GB_Iron"), FVector(-1050.0, 0.0, 520.0), FVector(80.0, 80.0, 300.0));
		for (const double Side : { -290.0, 290.0 })
		{
			AddBlock(Boat, Cylinder, TEXT("M_GB_DeadWood"), FVector(-1050.0, Side, 150.0), FVector(330.0, 330.0, 110.0), FRotator(0.0, 0.0, 90.0));
		}
	}

	if (Sound)
	{
		Whistle->SetSound(Sound);
		VaesenTownLife::HeardWithin(Whistle, 90000.0f);
	}
}

bool AVaesenPathMover::PlaceOn(double Distance, FVector& OutPlace, FRotator& OutFacing) const
{
	if (Distance < 0.0 || Distance > Lengths.Last())
	{
		return false;
	}

	const int32 After = FMath::Clamp(Algo::UpperBound(Lengths, Distance), 1, Lengths.Num() - 1);
	const double Stretch = Lengths[After] - Lengths[After - 1];
	OutPlace = FMath::Lerp(Path[After - 1], Path[After], Stretch > 0.0 ? (Distance - Lengths[After - 1]) / Stretch : 0.0);
	// Along the line a little either side of it, so that it does not jerk from stretch to stretch.
	const int32 From = FMath::Max(After - 2, 0);
	const int32 To = FMath::Min(After + 1, Path.Num() - 1);
	OutFacing = (Path[To] - Path[From]).Rotation();
	return true;
}

void AVaesenPathMover::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);

	// Coming in it runs at speed and slows to a stand; setting off, the other way round.
	const auto SlowingIn = [](double X) { return 1.5 * X - 0.5 * X * X * X; };
	const double Total = Lengths.Last();
	const double Stop = FMath::Clamp(static_cast<double>(StopAt), 1.0, Total - 1.0);
	const double In = Stop / FMath::Max(Speed, 1.0f) * 1.3;
	const double Out = (bReturns ? Stop : Total - Stop) / FMath::Max(Speed, 1.0f) * 1.3;
	const double Time = FMath::Fmod(VaesenTownLife::ServerNow(GetWorld()), static_cast<double>(FMath::Max(Period, 1.0f)));

	double Distance = -1.0;
	bool bBackwards = false;
	if (Time < In)
	{
		Distance = Stop * SlowingIn(Time / In);
	}
	else if (Time < In + StopSeconds)
	{
		Distance = Stop;
	}
	else if (Time < In + StopSeconds + Out)
	{
		const double X = (Time - In - StopSeconds) / Out;
		if (bReturns)
		{
			Distance = Stop * SlowingIn(1.0 - X);
			bBackwards = true;
		}
		else
		{
			Distance = Stop + (Total - Stop) * (1.0 - SlowingIn(1.0 - X));
		}
	}

	const bool bHere = Distance >= 0.0;
	for (int32 Index = 0; Index < Cars.Num(); ++Index)
	{
		FVector Place = FVector::ZeroVector;
		FRotator Facing = FRotator::ZeroRotator;
		const bool bOnLine = bHere && PlaceOn(Distance - Behinds[Index], Place, Facing);
		Cars[Index]->SetVisibility(bOnLine, true);
		if (bOnLine)
		{
			Cars[Index]->SetWorldLocationAndRotation(Place, bBackwards ? FRotator(-Facing.Pitch, Facing.Yaw + 180.0, 0.0) : Facing);
			if (Index == 0)
			{
				SetActorLocation(Place);
			}
		}
	}

	// A whistle on the way in, and one on setting off.
	if (Sound && LastTime >= 0.0)
	{
		for (const double Mark : { In * 0.5, In + static_cast<double>(StopSeconds) })
		{
			if (LastTime < Mark && Time >= Mark)
			{
				Whistle->Play();
			}
		}
	}
	LastTime = Time;
}

// ---------------------------------------------------------------- The mill wheel

AVaesenSpinner::AVaesenSpinner()
{
	Turning = CreateDefaultSubobject<URotatingMovementComponent>(TEXT("Turning"));
	GetStaticMeshComponent()->SetMobility(EComponentMobility::Movable);
	GetStaticMeshComponent()->SetCollisionEnabled(ECollisionEnabled::NoCollision);
}

void AVaesenSpinner::BeginPlay()
{
	Super::BeginPlay();
	Turning->RotationRate = FRotator(Rate, 0.0, 0.0);
}

// ---------------------------------------------------------------- Flames

AVaesenFlameLight::AVaesenFlameLight()
{
	PrimaryActorTick.bCanEverTick = true;
	PrimaryActorTick.TickInterval = 0.05f;
	Light = CreateDefaultSubobject<UPointLightComponent>(TEXT("Light"));
	RootComponent = Light;
	Light->SetMobility(EComponentMobility::Movable);
	Light->SetCastShadows(false);
}

void AVaesenFlameLight::OnConstruction(const FTransform& Transform)
{
	Super::OnConstruction(Transform);
	Kindle();
}

void AVaesenFlameLight::Kindle()
{
	Light->SetIntensity(Intensity);
	Light->SetAttenuationRadius(Radius);
	Light->SetLightColor(bForge ? FLinearColor(1.0f, 0.45f, 0.16f) : bIndoors ? FLinearColor(1.0f, 0.93f, 0.82f) : FLinearColor(1.0f, 0.72f, 0.42f));
	Light->SetCastShadows(bIndoors);
	Light->MaxDrawDistance = bIndoors ? FMath::Max(4000.0f, Radius * 3.0f) : 0.0f;
	Light->MaxDistanceFadeRange = 800.0f;
	Light->MarkRenderStateDirty();
}

void AVaesenFlameLight::BeginPlay()
{
	Super::BeginPlay();
	Kindle();
	if (GetNetMode() == NM_DedicatedServer)
	{
		SetActorTickEnabled(false);
		return;
	}
	Ambience = AVaesenTownAmbience::Get(GetWorld());
	// Each to its own rhythm.
	Own = static_cast<float>(GetUniqueID() % 1000) * 0.37f;
}

void AVaesenFlameLight::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	if (bIndoors)
	{
		// There is one in every other room of the town: those that are out look only now and then whether somebody comes.
		FVector Eye;
		const bool bNear = VaesenTownLife::Eye(GetWorld(), Eye) && FVector::DistSquared(Eye, GetActorLocation()) < FMath::Square(Light->MaxDrawDistance);
		SetActorTickInterval(bNear ? 0.05f : 0.5f);
		if (!bNear)
		{
			return;
		}
	}
	const float Time = static_cast<float>(GetWorld()->GetTimeSeconds()) + Own;
	const float Flicker = 0.5f * FMath::Sin(Time * 9.1f) + 0.3f * FMath::Sin(Time * 17.3f + 1.3f) + 0.2f * FMath::Sin(Time * 31.7f + 0.4f);
	const float Night = Ambience.IsValid() ? Ambience->GetState().Night : 1.0f;
	if (bIndoors)
	{
		Light->SetLightColor(FMath::Lerp(FLinearColor(1.0f, 0.93f, 0.82f), FLinearColor(1.0f, 0.72f, 0.42f), Night));
		Light->SetIntensity(Intensity * FMath::Lerp(1.0f, 0.4f * (1.0f + Flicker * 0.1f), Night));
		return;
	}
	// By day a flame is lost in the daylight.
	Light->SetIntensity(Intensity * (1.0f + Flicker * (bForge ? 0.35f : 0.1f)) * FMath::Lerp(bForge ? 0.6f : 0.3f, 1.0f, Night));
}
