#include "World/VaesenServerRegion.h"

namespace
{
	/** The month's Count-th Sunday, at midnight; 0 is its last. */
	FDateTime SundayOf(int32 Year, int32 Month, int32 Count)
	{
		if (Count > 0)
		{
			const FDateTime First(Year, Month, 1);
			return First + FTimespan::FromDays(6 - static_cast<int32>(First.GetDayOfWeek()) + 7 * (Count - 1));
		}
		const FDateTime Last(Year, Month, FDateTime::DaysInMonth(Year, Month));
		return Last - FTimespan::FromDays((static_cast<int32>(Last.GetDayOfWeek()) + 1) % 7);
	}
}

FDateTime VaesenServerRegion::LocalTime(EVaesenServerRegion Region, const FDateTime& Utc)
{
	// The rules are written out, and not asked of the machine: a server's own clock and time zones may be set to
	// anything. They are those in force in 2026.
	const int32 Year = Utc.GetYear();
	int32 Hours = 0;
	bool bSummer = false;
	switch (Region)
	{
	case EVaesenServerRegion::Europe:
		// From the last Sunday of March to the last of October, at 01:00 UTC.
		Hours = 1;
		bSummer = Utc >= SundayOf(Year, 3, 0) + FTimespan::FromHours(1) && Utc < SundayOf(Year, 10, 0) + FTimespan::FromHours(1);
		break;
	case EVaesenServerRegion::NorthAmerica:
		// From the second Sunday of March to the first of November, at 02:00 by the clock on the wall.
		Hours = -5;
		bSummer = Utc >= SundayOf(Year, 3, 2) + FTimespan::FromHours(7) && Utc < SundayOf(Year, 11, 1) + FTimespan::FromHours(6);
		break;
	case EVaesenServerRegion::Asia:
		Hours = 8;
		break;
	case EVaesenServerRegion::Oceania:
		// From the first Sunday of October to the first of April, both at 02:00 standard time: 16:00 UTC the day before.
		Hours = 10;
		bSummer = Utc >= SundayOf(Year, 10, 1) - FTimespan::FromHours(8) || Utc < SundayOf(Year, 4, 1) - FTimespan::FromHours(8);
		break;
	}
	return Utc + FTimespan::FromHours(Hours + (bSummer ? 1 : 0));
}
