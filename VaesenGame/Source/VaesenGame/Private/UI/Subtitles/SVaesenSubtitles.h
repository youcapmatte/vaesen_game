#pragma once

#include "CoreMinimal.h"
#include "Widgets/SCompoundWidget.h"

class AActor;
class APlayerController;
class SVerticalBox;

/**
 * What NPCs near the player are saying, at the bottom of the screen: one line per speaker, "Name: sentence". A
 * speaker's next sentence replaces their line; a line goes when it has been up long enough to read, or when the
 * speaker is cut off. While a speaker's line is up, their name also stands over their head in the world, so it can be
 * seen who is talking. Plain Slate, so it needs no widget Blueprint (Docs/NPC-Dialogue.md).
 */
class SVaesenSubtitles : public SCompoundWidget
{
public:
	SLATE_BEGIN_ARGS(SVaesenSubtitles) {}
	SLATE_END_ARGS()

	void Construct(const FArguments& InArgs);

	/**
	 * Speaker now says Text. An empty Text takes the speaker's line away. Key tells speakers apart. Without a
	 * Speaker, the line is something the player notices, not something said, and is set in italics. With Actor and
	 * Viewer (the local player), the speaker's name is drawn over Actor's head for as long as the line is up.
	 */
	void Say(const FString& Key, const FString& Speaker, const FString& Text, const AActor* Actor = nullptr, const APlayerController* Viewer = nullptr);

	virtual void Tick(const FGeometry& AllottedGeometry, const double InCurrentTime, const float InDeltaTime) override;
	virtual int32 OnPaint(const FPaintArgs& Args, const FGeometry& AllottedGeometry, const FSlateRect& MyCullingRect, FSlateWindowElementList& OutDrawElements,
		int32 LayerId, const FWidgetStyle& InWidgetStyle, bool bParentEnabled) const override;

private:
	struct FLine
	{
		FString Key;
		FString Speaker;
		FString Text;
		TWeakObjectPtr<const AActor> Actor;
		double Until = 0.0;
	};

	void Rebuild();

	TArray<FLine> Lines;
	TWeakObjectPtr<const APlayerController> Viewer;
	TSharedPtr<SVerticalBox> Box;
};
