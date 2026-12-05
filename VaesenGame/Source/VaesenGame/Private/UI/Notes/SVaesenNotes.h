#pragma once

#include "CoreMinimal.h"
#include "Widgets/SCompoundWidget.h"

/** A deed the player chose to carry out, by its id. */
DECLARE_DELEGATE_OneParam(FOnVaesenDeedChosen, const FString& /*DeedId*/);

/**
 * The player's case notes, down the left of the screen: the case's name, and under it everything the players have
 * learned so far with how they came by it. What it shows comes from the engine's ledger by way of the game server;
 * it holds nothing the players have not been told. Plain Slate, like the subtitles, so it needs no widget Blueprint.
 *
 * Under the notes come the deeds towards ending the case that can be carried out now, each as a button. With no deeds
 * the panel takes no clicks at all.
 */
class SVaesenNotes : public SCompoundWidget
{
public:
	SLATE_BEGIN_ARGS(SVaesenNotes) {}
		SLATE_ARGUMENT(FString, Title)
		SLATE_ARGUMENT(TArray<FString>, Lines)
		SLATE_ARGUMENT(TArray<FString>, DeedIds)
		SLATE_ARGUMENT(TArray<FString>, DeedLabels)
		SLATE_EVENT(FOnVaesenDeedChosen, OnDeedChosen)
	SLATE_END_ARGS()

	void Construct(const FArguments& InArgs);
};
