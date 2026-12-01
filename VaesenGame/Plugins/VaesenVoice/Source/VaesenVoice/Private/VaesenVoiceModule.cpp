#include "VaesenVoiceModule.h"

#include "HAL/PlatformProcess.h"
#include "Interfaces/IPluginManager.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"

#if VAESEN_WITH_LIVEKIT
#include "VaesenLiveKitBridge.h"
#endif

DEFINE_LOG_CATEGORY(LogVaesenVoice);

bool FVaesenVoiceModule::bVoiceAvailable = false;

void FVaesenVoiceModule::StartupModule()
{
#if VAESEN_WITH_LIVEKIT
	if (IsRunningDedicatedServer() || IsRunningCommandlet())
	{
		return;
	}

	const TSharedPtr<IPlugin> Plugin = IPluginManager::Get().FindPlugin(TEXT("VaesenVoice"));
	if (!Plugin)
	{
		return;
	}

	// LiveKit's two DLLs first, then ours, which imports them. They stay loaded until the process ends: the SDK keeps
	// threads of its own running, so unloading it isn't safe.
	const FString BinariesDir = FPaths::ConvertRelativePathToFull(Plugin->GetBaseDir() / TEXT("Source/ThirdParty/LiveKit/Win64"));
	FPlatformProcess::PushDllDirectory(*BinariesDir);
	bool bLoaded = true;
	for (const TCHAR* Dll : { TEXT("livekit_ffi.dll"), TEXT("livekit.dll"), TEXT("VaesenLiveKitBridge.dll") })
	{
		if (!FPlatformProcess::GetDllHandle(*(BinariesDir / Dll)))
		{
			UE_LOG(LogVaesenVoice, Warning, TEXT("Could not load %s from %s. Voice is off."), Dll, *BinariesDir);
			bLoaded = false;
			break;
		}
	}
	FPlatformProcess::PopDllDirectory(*BinariesDir);

	if (bLoaded && vlk_initialize())
	{
		// The microphone's platform implementation registers itself when its module loads.
		FModuleManager::Get().LoadModule(TEXT("AudioCaptureWasapi"));
		bVoiceAvailable = true;
		UE_LOG(LogVaesenVoice, Log, TEXT("Voice is available (LiveKit C++ SDK %s)."), UTF8_TO_TCHAR(vlk_sdk_version()));
	}
#endif
}

bool FVaesenVoiceModule::IsVoiceAvailable()
{
	return bVoiceAvailable;
}

IMPLEMENT_MODULE(FVaesenVoiceModule, VaesenVoice)
