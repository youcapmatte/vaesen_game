@echo off
rem Installs the Linux cross-compile toolchain the engine asks for (see SetupLinuxToolchain.ps1). Run once per PC,
rem then BuildEditor.bat, then PackageClient.bat Shipping Linux.
setlocal
call "%~dp0Config.bat" || exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0SetupLinuxToolchain.ps1" -UeRoot "%UE_ROOT%" %*
if errorlevel 1 (
    echo.
    echo SetupLinuxToolchain failed; see the message above.
    exit /b 1
)
