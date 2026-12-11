#pragma once

#include "CoreMinimal.h"
#include "GameFramework/Info.h"
#include "VaesenWorldTime.generated.h"

class ADirectionalLight;

/**
 * The in-world time of day, as every client knows it. The server sets it: where a mystery is played from the engine's
 * clock (UVaesenNpcBehaviourSubsystem), elsewhere to the time in its region (AVaesenGameState). It replicates, and each client carries it forward at its rate between updates.
 *
 * On clients it turns the map's sun: up in the south-east at seven, low over the south at midday (it is October in
 * Bergslagen), down in the south-west at half past five, and a dim blue light through the night. A map whose sun is
 * not movable is left alone.
 */
UCLASS()
class VAESENGAME_API AVaesenWorldTime : public AInfo
{
	GENERATED_BODY()

public:
	AVaesenWorldTime();

	virtual void Tick(float DeltaSeconds) override;
	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	/** Server: the time now, how fast it passes (in-world minutes a real second) and whether it passes at all. */
	void SetTime(double InMinute, double InRate, bool bInRunning);

	/** Server: the time on a clock on the wall somewhere, which passes as fast as real time does. */
	void SetRealTime(const FDateTime& Local);

	/** Whether this is real time, a day taking a day: what should not take that long goes by a pace of its own. */
	bool IsRealTime() const { return bRealTime; }

	/** Minutes since midnight, now. */
	double GetMinute() const;

	/** In-world minutes a real second. */
	float GetRate() const { return Rate; }
	bool IsRunning() const { return bRunning; }

	/** The world's clock in this world, or null before the server has set one. */
	static AVaesenWorldTime* Get(const UWorld* World);

private:
	void TurnSun(double Minute);

	UPROPERTY(Replicated)
	float Minute = 12.0f * 60.0f;

	UPROPERTY(Replicated)
	float Rate = 0.0f;

	UPROPERTY(Replicated)
	bool bRunning = false;

	UPROPERTY(Replicated)
	bool bRealTime = false;

	/** The server's world time when Minute was set, for carrying it forward. */
	UPROPERTY(Replicated)
	float SetAt = 0.0f;

	TWeakObjectPtr<ADirectionalLight> Sun;
	float DayIntensity = -1.0f;
	FLinearColor DayColour = FLinearColor::White;
	bool bLookedForSun = false;
};
