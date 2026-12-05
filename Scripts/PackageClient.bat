@echo off
rem Builds, cooks and packages the client-only game into Builds\Client\<Platform>\<Config>.
rem Usage: PackageClient.bat [Development|Shipping] [Win64|Linux]
rem Linux is cross-compiled: run SetupLinuxToolchain.bat and then BuildEditor.bat once first.
rem Mac builds are packaged on a Mac, with PackageClient.sh.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=Development"
set "PLATFORM=%~2"
if "%PLATFORM%"=="" set "PLATFORM=Win64"
set "OUT_DIR=%BUILDS_DIR%\Client\%PLATFORM%\%CONFIG%"

if /i "%PLATFORM%"=="Linux" call :UseLinuxToolchain || exit /b 1

call "%UAT%" BuildCookRun ^
    -project="%UPROJECT%" ^
    -noP4 -utf8output -unattended ^
    -client ^
    -platform=%PLATFORM% -clientconfig=%CONFIG% ^
    -build -cook -stage -pak -package -archive ^
    -archivedirectory="%OUT_DIR%"
if errorlevel 1 exit /b 1

echo.
echo Client packaged to "%OUT_DIR%"
exit /b 0

:UseLinuxToolchain
rem Points this run at the toolchain version the engine asks for, wherever SetupLinuxToolchain.bat put it.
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
if not exist "%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-LinuxTargetPlatform.dll" (
    echo ERROR: The editor was built without Linux support, so it cannot cook for Linux.
    echo Close the editor and run BuildEditor.bat now that the toolchain is installed.
    exit /b 1
)
exit /b 0
