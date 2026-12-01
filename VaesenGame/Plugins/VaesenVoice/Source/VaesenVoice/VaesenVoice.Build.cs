using System.IO;
using UnrealBuildTool;

public class VaesenVoice : ModuleRules
{
	public VaesenVoice(ReadOnlyTargetRules Target) : base(Target)
	{
		PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;

		PublicDependencyModuleNames.AddRange(new string[] { "Core", "CoreUObject", "Engine", "AudioMixer" });
		PrivateDependencyModuleNames.AddRange(new string[] { "AudioCaptureCore", "Projects" });

		// LiveKit comes as a DLL of ours with a C interface (Source/ThirdParty/LiveKit/Bridge) plus LiveKit's own two.
		// Scripts/SetupVoice.bat fetches and builds them; they aren't in git. Without them, and on dedicated servers
		// (which never join voice), the module compiles to one that reports voice as unavailable.
		string LiveKitDir = Path.Combine(PluginDirectory, "Source", "ThirdParty", "LiveKit");
		string BinariesDir = Path.Combine(LiveKitDir, "Win64");
		bool bWithLiveKit = Target.Platform == UnrealTargetPlatform.Win64
			&& Target.Type != TargetType.Server
			&& File.Exists(Path.Combine(BinariesDir, "VaesenLiveKitBridge.lib"));

		if (bWithLiveKit)
		{
			PrivateIncludePaths.Add(Path.Combine(LiveKitDir, "Bridge"));
			PublicAdditionalLibraries.Add(Path.Combine(BinariesDir, "VaesenLiveKitBridge.lib"));

			// Loaded by hand from the plugin's folder when the module starts (VaesenVoiceModule.cpp), so nothing has to
			// be copied next to the executable. Packaged builds get them at the same place under the project.
			PublicDelayLoadDLLs.Add("VaesenLiveKitBridge.dll");
			foreach (string Dll in new string[] { "livekit_ffi.dll", "livekit.dll", "VaesenLiveKitBridge.dll" })
			{
				RuntimeDependencies.Add(Path.Combine(BinariesDir, Dll));
			}

			// The microphone: AudioCaptureCore only finds a capture device if a platform implementation is loaded.
			PrivateDependencyModuleNames.Add("AudioCaptureWasapi");
		}
		else if (Target.Type != TargetType.Server)
		{
			System.Console.WriteLine("VaesenVoice: LiveKit isn't set up (run Scripts/SetupVoice.bat); building without voice.");
		}

		PrivateDefinitions.Add("VAESEN_WITH_LIVEKIT=" + (bWithLiveKit ? "1" : "0"));
	}
}
