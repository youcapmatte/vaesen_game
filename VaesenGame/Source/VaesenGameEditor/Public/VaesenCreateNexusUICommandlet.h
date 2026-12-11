#pragma once

#include "CoreMinimal.h"
#include "Commandlets/Commandlet.h"
#include "VaesenCreateNexusUICommandlet.generated.h"

/**
 * Builds the Nexus UI's assets under /Game/Nexus/UI from code and from the pictures in Scripts/NexusUI/Textures:
 *   Fonts/           Cinzel and Cormorant Garamond with a typeface per weight, from Scripts/NexusUI/Fonts
 *   Textures/        the pictures, imported for UI (UI group, uncompressed RGBA, sRGB, no mipmaps)
 *   DA_NexusUITheme  the theme: the palette, the project's fonts, and every brush and button style with its picture
 *   Widgets/         the Widget Blueprints: the in-game menu, its inventory page and what that is made of
 *
 * An asset that already exists is left alone, so what was changed by hand in the editor stays. -Replace makes the
 * Widget Blueprints anew (the theme and the textures too with -ReplaceTheme): run that after changing this file.
 *
 * Run with the editor closed:
 *   UnrealEditor-Cmd.exe VaesenGame.uproject -run=VaesenCreateNexusUI [-Replace] [-ReplaceTheme]
 */
UCLASS()
class UVaesenCreateNexusUICommandlet : public UCommandlet
{
	GENERATED_BODY()

public:
	UVaesenCreateNexusUICommandlet();

	virtual int32 Main(const FString& Params) override;
};
