#include "Misc/AutomationTest.h"
#include "World/VaesenServerRegion.h"

#if WITH_DEV_AUTOMATION_TESTS

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FVaesenServerRegionTimeTest, "Vaesen.World.RegionTime",
	EAutomationTestFlags::EditorContext | EAutomationTestFlags::ClientContext | EAutomationTestFlags::ServerContext | EAutomationTestFlags::EngineFilter)

bool FVaesenServerRegionTimeTest::RunTest(const FString& Parameters)
{
	using enum EVaesenServerRegion;
	const auto Is = [this](const TCHAR* What, EVaesenServerRegion Region, const FDateTime& Utc, const FDateTime& Local)
	{
		TestEqual(What, VaesenServerRegion::LocalTime(Region, Utc), Local);
	};

	Is(TEXT("Europe in winter"), Europe, FDateTime(2026, 12, 11, 12, 0), FDateTime(2026, 12, 11, 13, 0));
	Is(TEXT("Europe in summer"), Europe, FDateTime(2026, 7, 1, 23, 30), FDateTime(2026, 7, 2, 1, 30));
	Is(TEXT("Europe before its summer time"), Europe, FDateTime(2026, 3, 29, 0, 59), FDateTime(2026, 3, 29, 1, 59));
	Is(TEXT("Europe as its summer time begins"), Europe, FDateTime(2026, 3, 29, 1, 0), FDateTime(2026, 3, 29, 3, 0));
	Is(TEXT("Europe before its summer time ends"), Europe, FDateTime(2026, 10, 25, 0, 59), FDateTime(2026, 10, 25, 2, 59));
	Is(TEXT("Europe as its summer time ends"), Europe, FDateTime(2026, 10, 25, 1, 0), FDateTime(2026, 10, 25, 2, 0));

	Is(TEXT("North America in winter"), NorthAmerica, FDateTime(2026, 1, 1, 3, 0), FDateTime(2025, 12, 31, 22, 0));
	Is(TEXT("North America before its summer time"), NorthAmerica, FDateTime(2026, 3, 8, 6, 59), FDateTime(2026, 3, 8, 1, 59));
	Is(TEXT("North America as its summer time begins"), NorthAmerica, FDateTime(2026, 3, 8, 7, 0), FDateTime(2026, 3, 8, 3, 0));
	Is(TEXT("North America before its summer time ends"), NorthAmerica, FDateTime(2026, 11, 1, 5, 59), FDateTime(2026, 11, 1, 1, 59));
	Is(TEXT("North America as its summer time ends"), NorthAmerica, FDateTime(2026, 11, 1, 6, 0), FDateTime(2026, 11, 1, 1, 0));

	Is(TEXT("Asia in summer"), Asia, FDateTime(2026, 7, 1, 12, 0), FDateTime(2026, 7, 1, 20, 0));
	Is(TEXT("Asia in winter"), Asia, FDateTime(2026, 12, 31, 18, 0), FDateTime(2027, 1, 1, 2, 0));

	Is(TEXT("Oceania in its winter"), Oceania, FDateTime(2026, 7, 1, 12, 0), FDateTime(2026, 7, 1, 22, 0));
	Is(TEXT("Oceania in its summer"), Oceania, FDateTime(2026, 12, 11, 12, 0), FDateTime(2026, 12, 11, 23, 0));
	Is(TEXT("Oceania before its summer time ends"), Oceania, FDateTime(2026, 4, 4, 15, 59), FDateTime(2026, 4, 5, 2, 59));
	Is(TEXT("Oceania as its summer time ends"), Oceania, FDateTime(2026, 4, 4, 16, 0), FDateTime(2026, 4, 5, 2, 0));
	Is(TEXT("Oceania before its summer time"), Oceania, FDateTime(2026, 10, 3, 15, 59), FDateTime(2026, 10, 4, 1, 59));
	Is(TEXT("Oceania as its summer time begins"), Oceania, FDateTime(2026, 10, 3, 16, 0), FDateTime(2026, 10, 4, 3, 0));
	return true;
}

#endif
