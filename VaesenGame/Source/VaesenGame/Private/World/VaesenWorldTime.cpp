#include "World/VaesenWorldTime.h"

#include "Components/DirectionalLightComponent.h"
#include "Engine/DirectionalLight.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "GameFramework/GameStateBase.h"
#include "Net/UnrealNetwork.h"

namespace
{
	constexpr double WorldDayMinutes = 24.0 * 60.0;
	// October in Bergslagen: the sun is up from about seven to half past five and never climbs high.
	constexpr double WorldSunrise = 7.0 * 60.0;
	constexpr double WorldSunset = 17.5 * 60.0;
	constexpr double WorldTwilight = 40.0;
	constexpr double WorldNoonElevation = 34.0;
}

AVaesenWorldTime::AVaesenWorldTime()
{
	PrimaryActorTick.bCanEverTick = true;
	bReplicates = true;
	bAlwaysRelevant = true;
	SetNetUpdateFrequency(1.0f);
}

void AVaesenWorldTime::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenWorldTime, Minute);
	DOREPLIFETIME(AVaesenWorldTime, Rate);
	DOREPLIFETIME(AVaesenWorldTime, bRunning);
	DOREPLIFETIME(AVaesenWorldTime, SetAt);
	DOREPLIFETIME(AVaesenWorldTime, bRealTime);
}

AVaesenWorldTime* AVaesenWorldTime::Get(const UWorld* World)
{
	if (World)
	{
		for (TActorIterator<AVaesenWorldTime> It(World); It; ++It)
		{
			return *It;
		}
	}

	return nullptr;
}

void AVaesenWorldTime::SetTime(double InMinute, double InRate, bool bInRunning)
{
	Minute = static_cast<float>(InMinute);
	Rate = static_cast<float>(InRate);
	bRunning = bInRunning;
	bRealTime = false;
	SetAt = GetWorld()->GetTimeSeconds();
	ForceNetUpdate();
}

void AVaesenWorldTime::SetRealTime(const FDateTime& Local)
{
	const double Now = Local.GetTimeOfDay().GetTotalMinutes();
	// Carried forward it stays right by itself, all but for a server's own time falling behind and summer time: it is
	// sent again only when it is off by more than a second or so.
	const double Off = FMath::Abs(GetMinute() - Now);
	if (!bRealTime || FMath::Min(Off, WorldDayMinutes - Off) > 0.02)
	{
		SetTime(Now, 1.0 / 60.0, true);
		bRealTime = true;
	}
}

double AVaesenWorldTime::GetMinute() const
{
	const UWorld* const World = GetWorld();
	const AGameStateBase* const GameState = World ? World->GetGameState() : nullptr;
	// The server's clock as this machine knows it, so every client turns the sun alike.
	const double Now = GameState ? GameState->GetServerWorldTimeSeconds() : (World ? World->GetTimeSeconds() : 0.0);
	const double Passed = bRunning ? FMath::Max(0.0, Now - SetAt) * Rate : 0.0;
	return FMath::Fmod(Minute + Passed, WorldDayMinutes);
}

void AVaesenWorldTime::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	if (GetNetMode() != NM_DedicatedServer)
	{
		TurnSun(GetMinute());
	}
}

void AVaesenWorldTime::TurnSun(double Now)
{
	if (!bLookedForSun)
	{
		bLookedForSun = true;
		for (TActorIterator<ADirectionalLight> It(GetWorld()); It; ++It)
		{
			if (It->GetLightComponent() && It->GetLightComponent()->Mobility == EComponentMobility::Movable)
			{
				Sun = *It;
				DayIntensity = It->GetLightComponent()->Intensity;
				DayColour = It->GetLightComponent()->GetLightColor();
				break;
			}
		}
	}

	ADirectionalLight* const Light = Sun.Get();
	if (!Light)
	{
		return;
	}

	// How much of the day's light there is: 0 through the night, 1 in full day, in between at dawn and dusk.
	const double Rising = FMath::Clamp((Now - (WorldSunrise - WorldTwilight)) / WorldTwilight, 0.0, 1.0);
	const double Setting = FMath::Clamp(((WorldSunset + WorldTwilight) - Now) / WorldTwilight, 0.0, 1.0);
	const double Day = FMath::Min(Rising, Setting);

	FRotator Rotation;
	if (Day > 0.0)
	{
		// Across the southern sky, from the south-east to the south-west. A light points the way its light travels.
		const double Across = FMath::Clamp((Now - WorldSunrise) / (WorldSunset - WorldSunrise), 0.0, 1.0);
		const double Elevation = FMath::Max(7.0, FMath::Sin(Across * UE_DOUBLE_PI) * WorldNoonElevation);
		const double Azimuth = FMath::Lerp(120.0, 240.0, Across);
		Rotation = FRotator(-Elevation, Azimuth + 180.0, 0.0);
	}
	else
	{
		// Night: a little cold light from high in the south, so the village is dark and not black.
		Rotation = FRotator(-55.0, 10.0, 0.0);
	}

	const FLinearColor Night(0.45f, 0.55f, 0.9f);
	Light->SetActorRotation(Rotation);
	Light->GetLightComponent()->SetIntensity(FMath::Lerp(DayIntensity * 0.09f, DayIntensity, static_cast<float>(Day)));
	Light->GetLightComponent()->SetLightColor(FMath::Lerp(Night, DayColour, static_cast<float>(Day)));
}
