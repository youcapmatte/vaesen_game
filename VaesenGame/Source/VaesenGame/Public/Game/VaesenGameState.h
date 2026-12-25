#pragma once

#include "CoreMinimal.h"
#include "GameFramework/GameStateBase.h"
#include "World/VaesenServerRegion.h"
#include "VaesenGameState.generated.h"

/** Replicated state of the world a server hosts, visible to every connected client. */
UCLASS()
class VAESENGAME_API AVaesenGameState : public AGameStateBase
{
	GENERATED_BODY()

public:
	virtual void BeginPlay() override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/**
	 * The time the weather is worked out from, in seconds: the same for every player here. Maps everyone shares (the
	 * castle, Uppsala) go by real time (UTC), so they have the same weather whichever server they are on and whenever
	 * it was started. A map a mystery is played in has weather of its own, the same for all of its game session.
	 * False until the server has said.
	 */
	bool GetWeatherTime(double& OutSeconds) const;

	/** The part of the world this server is for (UVaesenSettings::GetServerRegion). */
	EVaesenServerRegion GetServerRegion() const { return ServerRegion; }

private:
	/** Server: sets the weather and the time of day, and puts them right as its own time falls behind real time. */
	void KeepTime();
	void SetWeather(const FDateTime& Utc, bool bMystery);

	/** Maps everyone shares keep the real time of day in the server's region. A mystery's time is the mystery's. */
	void SetTimeOfDay(const FDateTime& Utc);

	UPROPERTY(Replicated)
	EVaesenServerRegion ServerRegion = EVaesenServerRegion::Europe;

	/** The weather's time when the server's world time was 0. */
	UPROPERTY(Replicated)
	double WeatherStart = 0.0;

	/** Testing: the hour told with Vaesen.World.Hour, and when it was, for one that runs on. */
	float ToldHour = -1.0f;
	double ToldAt = 0.0;

	/** For a mystery's map on a server without GameLift, so without a session name: another weather every time. */
	FGuid OwnWeather;
	FTimerHandle TimeTimer;
};
