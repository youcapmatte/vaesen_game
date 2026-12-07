// Copyright Epic Games, Inc. All Rights Reserved.

#include "VaesenGame.h"

#include "Misc/CoreDelegates.h"
#include "Misc/NetworkVersion.h"
#include "Modules/ModuleManager.h"

DEFINE_LOG_CATEGORY_STATIC(LogVaesenVersion, Log, All);

/**
 * Lets a patch release of the client play on the servers that are already running. Unreal turns a client away when
 * its ProjectVersion differs from the server's in any digit. Here only the first two numbers count: 0.2.1 plays with
 * 0.2.0 and 0.2.7, not with 0.3.0. So a release that changes what client and server say to each other must raise the
 * second number, and then needs new servers (Scripts\DeployServer.bat).
 */
class FVaesenGameModule : public FDefaultGameModuleImpl
{
public:
	virtual void StartupModule() override
	{
		// The engine sets the version from the project settings while it starts; this runs just after.
		PostEngineInit = FCoreDelegates::OnPostEngineInit.AddLambda([]
		{
			TArray<FString> Numbers;
			FNetworkVersion::GetProjectVersion().ParseIntoArray(Numbers, TEXT("."));
			if (Numbers.Num() >= 2)
			{
				// Written as x.y.0, which is what a server of the first release of x.y calls itself.
				const FString Compatible = FString::Printf(TEXT("%s.%s.0"), *Numbers[0], *Numbers[1]);
				UE_LOG(LogVaesenVersion, Log, TEXT("Version %s plays with every %s.%s release."), *FNetworkVersion::GetProjectVersion(), *Numbers[0], *Numbers[1]);
				FNetworkVersion::SetProjectVersion(*Compatible);
			}
		});
	}

	virtual void ShutdownModule() override
	{
		FCoreDelegates::OnPostEngineInit.Remove(PostEngineInit);
	}

private:
	FDelegateHandle PostEngineInit;
};

IMPLEMENT_PRIMARY_GAME_MODULE( FVaesenGameModule, VaesenGame, "VaesenGame" );
