@echo off
rem Fetches LiveKit's C++ SDK and builds the voice bridge DLL (see SetupVoiceLinux.ps1). Run once per PC, then BuildEditor.bat.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0SetupVoiceLinux.ps1" %*
if errorlevel 1 (
    echo.
    echo SetupVoice failed; see the message above.
    exit /b 1
)
