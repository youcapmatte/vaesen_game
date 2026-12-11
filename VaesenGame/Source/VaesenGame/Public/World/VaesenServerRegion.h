#pragma once

#include "CoreMinimal.h"
#include "VaesenServerRegion.generated.h"

/**
 * The part of the world a server is for. Maps everyone shares keep its time of day: the real time in one time zone,
 * about the middle one where a region has several, with that zone's summer time.
 */
UENUM(BlueprintType)
enum class EVaesenServerRegion : uint8
{
	/** Central European time (Stockholm, Berlin): CET, CEST in summer. */
	Europe,
	/** Eastern time (New York): EST, EDT in summer. */
	NorthAmerica,
	/** UTC+8 (Singapore, China, Taiwan, the Philippines): no summer time. */
	Asia,
	/** Australian eastern time (Sydney): AEST, AEDT in summer, which is October to April. */
	Oceania,
};

namespace VaesenServerRegion
{
	/** What a clock on the wall shows in the region when it is Utc. */
	VAESENGAME_API FDateTime LocalTime(EVaesenServerRegion Region, const FDateTime& Utc);
}
