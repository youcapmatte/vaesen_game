# Builds VaesenLiveKitBridge.dll (the C interface Unreal uses) and its test program against the LiveKit C++ SDK.
# Run through Scripts/SetupVoice.bat, which fetches the SDK first.
cmake_minimum_required(VERSION 3.21)
project(VaesenLiveKitBridge CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(LIVEKIT_SDK_DIR "" CACHE PATH "The unpacked LiveKit C++ SDK (the folder with bin, include and lib)")
find_package(LiveKit CONFIG REQUIRED PATHS "${LIVEKIT_SDK_DIR}/lib/cmake/LiveKit" NO_DEFAULT_PATH)

add_library(VaesenLiveKitBridge SHARED VaesenLiveKitBridge.cpp VaesenLiveKitBridge.h)
target_compile_definitions(VaesenLiveKitBridge PRIVATE VLK_BUILD _CRT_SECURE_NO_WARNINGS NOMINMAX)
target_link_libraries(VaesenLiveKitBridge PRIVATE LiveKit::livekit)

# Only the C interface: the test proves the DLL works without anything of the SDK on the caller's side.
add_executable(VaesenLiveKitBridgeTest BridgeTest.cpp)
target_link_libraries(VaesenLiveKitBridgeTest PRIVATE VaesenLiveKitBridge)

if(NOT WIN32)
	# Linux (Scripts/SetupVoiceLinux.bat, in a container): the three libraries side by side, each finding the others
	# next to itself, and the C++ runtime inside ours so it does not depend on the player's.
	set(VLK_OUTPUT_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../Linux")
	set_target_properties(VaesenLiveKitBridge VaesenLiveKitBridgeTest PROPERTIES BUILD_RPATH "\$ORIGIN" INSTALL_RPATH "\$ORIGIN" BUILD_WITH_INSTALL_RPATH ON)
	target_compile_options(VaesenLiveKitBridge PRIVATE -fvisibility=hidden)
	target_link_options(VaesenLiveKitBridge PRIVATE -static-libstdc++ -static-libgcc -Wl,--exclude-libs,ALL)
	add_custom_command(TARGET VaesenLiveKitBridgeTest POST_BUILD
		COMMAND ${CMAKE_COMMAND} -E make_directory "${VLK_OUTPUT_DIR}"
		COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:VaesenLiveKitBridge>" "${LIVEKIT_SDK_DIR}/lib/liblivekit.so" "${LIVEKIT_SDK_DIR}/lib/liblivekit_ffi.so" "$<TARGET_FILE:VaesenLiveKitBridgeTest>" "${VLK_OUTPUT_DIR}")
	return()
endif()

# Where Unreal's build looks (VaesenVoice.Build.cs): the import library and the three DLLs side by side.
set(VLK_OUTPUT_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../Win64")
add_custom_command(TARGET VaesenLiveKitBridgeTest POST_BUILD
	COMMAND ${CMAKE_COMMAND} -E make_directory "${VLK_OUTPUT_DIR}"
	COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:VaesenLiveKitBridge>" "$<TARGET_LINKER_FILE:VaesenLiveKitBridge>" "${VLK_OUTPUT_DIR}"
	COMMAND ${CMAKE_COMMAND} -E copy_if_different "${LIVEKIT_SDK_DIR}/bin/livekit.dll" "${LIVEKIT_SDK_DIR}/bin/livekit_ffi.dll" "${VLK_OUTPUT_DIR}"
	COMMAND ${CMAKE_COMMAND} -E copy_if_different "$<TARGET_FILE:VaesenLiveKitBridgeTest>" "${VLK_OUTPUT_DIR}")
