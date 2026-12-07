#pragma once

#include "CoreMinimal.h"
#include "Modules/ModuleInterface.h"

DECLARE_LOG_CATEGORY_EXTERN(LogVaesenVoice, Log, All);

class FVaesenVoiceModule : public IModuleInterface
{
public:
	virtual void StartupModule() override;

	/** False on dedicated servers, and when LiveKit's DLLs weren't built in or couldn't be loaded. */
	VAESENVOICE_API static bool IsVoiceAvailable();

private:
	static bool bVoiceAvailable;
};
