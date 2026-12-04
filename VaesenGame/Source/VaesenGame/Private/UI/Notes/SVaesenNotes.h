#pragma once

#include "CoreMinimal.h"
#include "Widgets/SCompoundWidget.h"

/**
 * The player's case notes, down the left of the screen: the case's name, and under it everything the players have
 * learned so far with how they came by it. What it shows comes from the engine's ledger by way of the game server;
 * it holds nothing the players have not been told. Plain Slate, like the subtitles, so it needs no widget Blueprint.
 */
class SVaesenNotes : public SCompoundWidget
{
public:
	SLATE_BEGIN_ARGS(SVaesenNotes) {}
		SLATE_ARGUMENT(FString, Title)
		SLATE_ARGUMENT(TArray<FString>, Lines)
	SLATE_END_ARGS()

	void Construct(const FArguments& InArgs);
};
