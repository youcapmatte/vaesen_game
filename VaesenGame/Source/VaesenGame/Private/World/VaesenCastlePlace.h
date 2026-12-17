#pragma once

#include "CoreMinimal.h"
#include "Engine/World.h"
#include "EngineUtils.h"

/** For the development commands that look about Castle Gyllencreutz, wherever in a map it has been put. */
namespace VaesenCastlePlace
{
	/** The castle's own middle in this map: told from its marker in the hall, which is 1 m north of it and 8.5 m up. */
	inline bool Find(const UWorld& World, FVector& OutMiddle)
	{
		for (TActorIterator<AActor> It(&World); It; ++It)
		{
			if (It->ActorHasTag(TEXT("place:hub-hall")))
			{
				OutMiddle = It->GetActorLocation() - FVector(100.0, 0.0, 850.0);
				return true;
			}
		}
		return false;
	}
}
