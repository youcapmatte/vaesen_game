#pragma once

#include "CoreMinimal.h"
#include "Widgets/SCompoundWidget.h"

class SVerticalBox;

/**
 * What NPCs near the player are saying, at the bottom of the screen: one line per speaker, "Name: sentence". A
 * speaker's next sentence replaces their line; a line goes when it has been up long enough to read, or when the
 * speaker is cut off. Plain Slate, so it needs no widget Blueprint (Docs/NPC-Dialogue.md).
 */
class SVaesenSubtitles : public SCompoundWidget
{
public:
	SLATE_BEGIN_ARGS(SVaesenSubtitles) {}
	SLATE_END_ARGS()

	void Construct(const FArguments& InArgs);

	/**
	 * Speaker now says Text. An empty Text takes the speaker's line away. Key tells speakers apart. Without a
	 * Speaker, the line is something the player notices, not something said, and is set in italics.
	 */
	void Say(const FString& Key, const FString& Speaker, const FString& Text);

	virtual void Tick(const FGeometry& AllottedGeometry, const double InCurrentTime, const float InDeltaTime) override;

private:
	struct FLine
	{
		FString Key;
		FString Speaker;
		FString Text;
		double Until = 0.0;
	};

	void Rebuild();

	TArray<FLine> Lines;
	TSharedPtr<SVerticalBox> Box;
};
