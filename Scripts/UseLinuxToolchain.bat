@echo off
rem Points this run at the Linux cross-compile toolchain the engine asks for, wherever SetupLinuxToolchain.bat put it.
rem Called by the scripts that build for Linux, after Config.bat; not meant to be run directly.
set "LINUX_SDK_VERSION="
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "(Get-Content '%UE_ROOT%\Engine\Config\Linux\Linux_SDK.json' -Raw | ConvertFrom-Json).MainVersion"`) do set "LINUX_SDK_VERSION=%%V"
if not defined LINUX_TOOLCHAIN_DIR set "LINUX_TOOLCHAIN_DIR=%UE_ROOT:~0,2%\UnrealToolchains"
set "TOOLCHAIN=%LINUX_TOOLCHAIN_DIR%\%LINUX_SDK_VERSION%"
if not exist "%TOOLCHAIN%\x86_64-unknown-linux-gnu\bin\clang++.exe" set "TOOLCHAIN=C:\UnrealToolchains\%LINUX_SDK_VERSION%"
if not exist "%TOOLCHAIN%\x86_64-unknown-linux-gnu\bin\clang++.exe" (
    echo ERROR: Linux toolchain %LINUX_SDK_VERSION% is not installed. Run SetupLinuxToolchain.bat.
    exit /b 1
)
set "LINUX_MULTIARCH_ROOT=%TOOLCHAIN%\"
if /i "%~1"=="NoCook" exit /b 0
if not exist "%UE_ROOT%\Engine\Binaries\Win64\Linux\UnrealEditor-LinuxTargetPlatform.dll" (
    echo ERROR: The editor was built without Linux support, so it cannot cook for Linux.
    echo Close the editor and run BuildEditor.bat.
    exit /b 1
)
exit /b 0
