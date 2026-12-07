// Linux: the bridge's functions, found in libVaesenLiveKitBridge.so when the module starts. The game is not linked
// against the library, so a PC where it can't be loaded (an old system, a missing libcurl or OpenSSL) still starts
// the game, without voice. On Windows the linker's delay loading does the same.
#include "VaesenLiveKitBridgeLinux.h"

#if VAESEN_WITH_LIVEKIT && PLATFORM_LINUX

#include "VaesenLiveKitBridge.h"

#include <dlfcn.h>

namespace
{
	struct FBridge
	{
		int32_t (*initialize)(void) = nullptr;
		const char* (*sdk_version)(void) = nullptr;
		VlkRoom* (*room_create)(void) = nullptr;
		void (*room_destroy)(VlkRoom*) = nullptr;
		int32_t (*room_connect)(VlkRoom*, const char*, const char*) = nullptr;
		void (*room_disconnect)(VlkRoom*) = nullptr;
		int32_t (*room_is_connected)(VlkRoom*) = nullptr;
		int32_t (*room_last_error)(VlkRoom*, char*, int32_t) = nullptr;
		int32_t (*room_poll_event)(VlkRoom*, VlkEvent*) = nullptr;
		int32_t (*room_start_microphone)(VlkRoom*, int32_t) = nullptr;
		void (*room_stop_microphone)(VlkRoom*) = nullptr;
		void (*room_push_microphone)(VlkRoom*, const int16_t*, int32_t) = nullptr;
		int32_t (*room_read_voice)(VlkRoom*, const char*, int16_t*, int32_t) = nullptr;
	};

	FBridge Bridge;

	template <typename T>
	bool Find(void* Library, const char* Name, T& Out)
	{
		Out = reinterpret_cast<T>(dlsym(Library, Name));
		return Out != nullptr;
	}
}

bool VaesenLoadLiveKitBridge(const FString& Directory, FString& OutError)
{
	// It finds LiveKit's two libraries next to itself. Never unloaded: the SDK keeps threads of its own running.
	const FString Path = Directory / TEXT("libVaesenLiveKitBridge.so");
	void* const Library = dlopen(TCHAR_TO_UTF8(*Path), RTLD_NOW | RTLD_LOCAL);
	if (!Library)
	{
		const char* const Why = dlerror();
		OutError = Why ? FString(UTF8_TO_TCHAR(Why)) : FString(TEXT("unknown error"));
		return false;
	}

	FBridge Found;
	const bool bAll = Find(Library, "vlk_initialize", Found.initialize)
		&& Find(Library, "vlk_sdk_version", Found.sdk_version)
		&& Find(Library, "vlk_room_create", Found.room_create)
		&& Find(Library, "vlk_room_destroy", Found.room_destroy)
		&& Find(Library, "vlk_room_connect", Found.room_connect)
		&& Find(Library, "vlk_room_disconnect", Found.room_disconnect)
		&& Find(Library, "vlk_room_is_connected", Found.room_is_connected)
		&& Find(Library, "vlk_room_last_error", Found.room_last_error)
		&& Find(Library, "vlk_room_poll_event", Found.room_poll_event)
		&& Find(Library, "vlk_room_start_microphone", Found.room_start_microphone)
		&& Find(Library, "vlk_room_stop_microphone", Found.room_stop_microphone)
		&& Find(Library, "vlk_room_push_microphone", Found.room_push_microphone)
		&& Find(Library, "vlk_room_read_voice", Found.room_read_voice);
	if (!bAll)
	{
		OutError = TEXT("the library is not the one this game was built with");
		return false;
	}
	Bridge = Found;
	return true;
}

// The names VaesenLiveKitBridge.h declares. Nothing calls them unless the library loaded (IsVoiceAvailable).
extern "C"
{
	int32_t vlk_initialize(void) { return Bridge.initialize ? Bridge.initialize() : 0; }
	const char* vlk_sdk_version(void) { return Bridge.sdk_version ? Bridge.sdk_version() : ""; }
	VlkRoom* vlk_room_create(void) { return Bridge.room_create ? Bridge.room_create() : nullptr; }
	void vlk_room_destroy(VlkRoom* room) { if (Bridge.room_destroy) { Bridge.room_destroy(room); } }
	int32_t vlk_room_connect(VlkRoom* room, const char* url, const char* token) { return Bridge.room_connect ? Bridge.room_connect(room, url, token) : 0; }
	void vlk_room_disconnect(VlkRoom* room) { if (Bridge.room_disconnect) { Bridge.room_disconnect(room); } }
	int32_t vlk_room_is_connected(VlkRoom* room) { return Bridge.room_is_connected ? Bridge.room_is_connected(room) : 0; }
	int32_t vlk_room_last_error(VlkRoom* room, char* buffer, int32_t buffer_size) { return Bridge.room_last_error ? Bridge.room_last_error(room, buffer, buffer_size) : 0; }
	int32_t vlk_room_poll_event(VlkRoom* room, VlkEvent* out_event) { return Bridge.room_poll_event ? Bridge.room_poll_event(room, out_event) : 0; }
	int32_t vlk_room_start_microphone(VlkRoom* room, int32_t sample_rate) { return Bridge.room_start_microphone ? Bridge.room_start_microphone(room, sample_rate) : 0; }
	void vlk_room_stop_microphone(VlkRoom* room) { if (Bridge.room_stop_microphone) { Bridge.room_stop_microphone(room); } }
	void vlk_room_push_microphone(VlkRoom* room, const int16_t* samples, int32_t num_samples) { if (Bridge.room_push_microphone) { Bridge.room_push_microphone(room, samples, num_samples); } }
	int32_t vlk_room_read_voice(VlkRoom* room, const char* identity, int16_t* out_samples, int32_t max_samples) { return Bridge.room_read_voice ? Bridge.room_read_voice(room, identity, out_samples, max_samples) : 0; }
}

#endif
