#include "Game/VaesenGameState.h"

#include "Core/VaesenSettings.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "HAL/IConsoleManager.h"
#include "Misc/Crc.h"
#include "Net/UnrealNetwork.h"
#include "Npc/VaesenNpcBehaviourSubsystem.h"
#include "Online/VaesenGameLiftSubsystem.h"
#include "TimerManager.h"
#include "World/VaesenWorldTime.h"

static TAutoConsoleVariable<float> CVarVaesenHour(
	TEXT("Vaesen.World.Hour"), -1.0f,
	TEXT("On the server: the time of day in the maps everyone shares, 0..24, held there for testing. Below 0: the time in the server's region."), ECVF_Cheat);

static TAutoConsoleVariable<bool> CVarVaesenHourPasses(
	TEXT("Vaesen.World.HourPasses"), false,
	TEXT("On the server: the hour told with Vaesen.World.Hour runs on from there instead of being held."), ECVF_Cheat);

void AVaesenGameState::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME(AVaesenGameState, WeatherStart);
	DOREPLIFETIME(AVaesenGameState, ServerRegion);
}

void AVaesenGameState::BeginPlay()
{
	Super::BeginPlay();
	if (HasAuthority())
	{
		ServerRegion = UVaesenSettings::Get()->GetServerRegion();
		OwnWeather = FGuid::NewGuid();
		KeepTime();
		GetWorldTimerManager().SetTimer(TimeTimer, this, &AVaesenGameState::KeepTime, 2.0f, true);
	}
}

void AVaesenGameState::KeepTime()
{
	const FDateTime Utc = FDateTime::UtcNow();
	const UVaesenNpcBehaviourSubsystem* const Behaviour = GetWorld()->GetSubsystem<UVaesenNpcBehaviourSubsystem>();
	const bool bMystery = Behaviour && Behaviour->HasCase();
	SetWeather(Utc, bMystery);
	if (!bMystery)
	{
		SetTimeOfDay(Utc);
	}
}

void AVaesenGameState::SetTimeOfDay(const FDateTime& Utc)
{
	AVaesenWorldTime* Clock = AVaesenWorldTime::Get(GetWorld());
	Clock = Clock ? Clock : GetWorld()->SpawnActor<AVaesenWorldTime>();
	if (!Clock)
	{
		return;
	}

	FDateTime Local = VaesenServerRegion::LocalTime(ServerRegion, Utc);
	if (const float Told = CVarVaesenHour.GetValueOnGameThread(); Told >= 0.0f)
	{
		if (Told != ToldHour)
		{
			ToldHour = Told;
			ToldAt = GetWorld()->GetTimeSeconds();
		}
		const double Since = CVarVaesenHourPasses.GetValueOnGameThread() ? (GetWorld()->GetTimeSeconds() - ToldAt) / 3600.0 : 0.0;
		Local = Local.GetDate() + FTimespan::FromHours(FMath::Fmod(Told + Since, 24.0));
	}
	Clock->SetRealTime(Local);
}

void AVaesenGameState::SetWeather(const FDateTime& Utc, bool bMystery)
{
	double Start = (Utc - FDateTime(1970, 1, 1)).GetTotalSeconds() - GetWorld()->GetTimeSeconds();
	if (bMystery)
	{
		// Somewhere else in the same weather, up to three years off.
		const UVaesenGameLiftSubsystem* const GameLift = GetGameInstance() ? GetGameInstance()->GetSubsystem<UVaesenGameLiftSubsystem>() : nullptr;
		const FString Session = GameLift ? GameLift->GetGameSessionName() : FString();
		Start += 3600.0 + FCrc::StrCrc32(Session.IsEmpty() ? *OwnWeather.ToString() : *Session) % 100000000u;
	}

	// Sent only when it is off by enough to matter.
	if (FMath::Abs(Start - WeatherStart) > 0.5)
	{
		WeatherStart = Start;
	}
}

bool AVaesenGameState::GetWeatherTime(double& OutSeconds) const
{
	OutSeconds = WeatherStart + GetServerWorldTimeSeconds();
	return WeatherStart != 0.0;
}
