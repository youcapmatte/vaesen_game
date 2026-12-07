#pragma once

#include "CoreMinimal.h"

/** Linux: loads libVaesenLiveKitBridge.so from Directory and finds its functions. False, with why, if it can't. */
bool VaesenLoadLiveKitBridge(const FString& Directory, FString& OutError);
