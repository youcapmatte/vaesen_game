/*
 * VaesenLiveKitBridge: a C interface to the LiveKit C++ SDK, for Unreal.
 *
 * The SDK is ordinary C++ (std::string, shared_ptr, exceptions) built against the plain C runtime. Unreal replaces
 * operator new/delete and builds without exceptions, so the two can't share C++ types across a DLL boundary. This
 * DLL keeps all of the SDK's types to itself and gives Unreal plain C: handles, numbers and UTF-8 strings.
 *
 * Threads: every function may be called from any thread. vlk_room_connect blocks until connected or failed, so call
 * it off the game thread. vlk_room_read_voice and vlk_room_push_microphone never block; they're for audio threads.
 */
#pragma once

#include <stdint.h>

#if defined(_WIN32)
#ifdef VLK_BUILD
#define VLK_API __declspec(dllexport)
#else
#define VLK_API __declspec(dllimport)
#endif
#elif defined(VLK_BUILD)
#define VLK_API __attribute__((visibility("default")))
#else
/* Linux: Unreal finds the functions itself when the library is there (VaesenLiveKitBridgeLinux.cpp). */
#define VLK_API
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* All voice read with vlk_room_read_voice is mono at this rate. */
#define VLK_VOICE_SAMPLE_RATE 48000

#define VLK_IDENTITY_SIZE 128

typedef struct VlkRoom VlkRoom;

typedef enum VlkEventType
{
	VLK_EVENT_NONE = 0,
	/* The connection was lost or closed. identity is empty. */
	VLK_EVENT_DISCONNECTED = 1,
	VLK_EVENT_RECONNECTING = 2,
	VLK_EVENT_RECONNECTED = 3,
	VLK_EVENT_PARTICIPANT_JOINED = 4,
	VLK_EVENT_PARTICIPANT_LEFT = 5,
	/* identity's voice can now be read with vlk_room_read_voice. */
	VLK_EVENT_VOICE_STARTED = 6,
	/* identity's voice is gone (they left, stopped their microphone, or we were unsubscribed). */
	VLK_EVENT_VOICE_STOPPED = 7
} VlkEventType;

typedef struct VlkEvent
{
	int32_t type;
	char identity[VLK_IDENTITY_SIZE];
} VlkEvent;

/* Starts the SDK. Call once before anything else; calling it again does nothing. Returns 1 on success. */
VLK_API int32_t vlk_initialize(void);

/* The LiveKit C++ SDK version this was built against, e.g. "1.13.1". */
VLK_API const char* vlk_sdk_version(void);

VLK_API VlkRoom* vlk_room_create(void);

/* Leaves the room if connected, and frees it. */
VLK_API void vlk_room_destroy(VlkRoom* room);

/* Joins the room the token is for. Blocks. Returns 1 on success; on failure see vlk_room_last_error. */
VLK_API int32_t vlk_room_connect(VlkRoom* room, const char* url, const char* token);

VLK_API void vlk_room_disconnect(VlkRoom* room);

VLK_API int32_t vlk_room_is_connected(VlkRoom* room);

/* Copies the last error message (UTF-8, null-terminated) into buffer. Returns its length. */
VLK_API int32_t vlk_room_last_error(VlkRoom* room, char* buffer, int32_t buffer_size);

/* Takes the next event, oldest first. Returns 1 if there was one. */
VLK_API int32_t vlk_room_poll_event(VlkRoom* room, VlkEvent* out_event);

/*
 * Publishes a microphone track fed by vlk_room_push_microphone with mono sound at sample_rate. Returns 1 on success.
 * The room must be connected.
 */
VLK_API int32_t vlk_room_start_microphone(VlkRoom* room, int32_t sample_rate);

VLK_API void vlk_room_stop_microphone(VlkRoom* room);

/* Queues mono 16-bit samples for the microphone track. Never blocks; drops the oldest sound if it falls behind. */
VLK_API void vlk_room_push_microphone(VlkRoom* room, const int16_t* samples, int32_t num_samples);

/*
 * Reads up to max_samples of identity's voice (mono 16-bit at VLK_VOICE_SAMPLE_RATE). Returns how many were written;
 * fewer than asked (or none) when no more has arrived, and the caller plays silence for the rest. Never blocks.
 */
VLK_API int32_t vlk_room_read_voice(VlkRoom* room, const char* identity, int16_t* out_samples, int32_t max_samples);

#ifdef __cplusplus
}
#endif
