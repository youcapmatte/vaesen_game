@echo off
rem Checks the voice bridge DLL against the local voice server, without Unreal: two connections join one room, a tone
rem goes in at one and must come out at the other. Needs SetupVoice.bat, Python, and the server running:
rem   cd VaesenAPI ^&^& docker compose up -d livekit
setlocal
set "LIVEKIT_DIR=%~dp0..\VaesenGame\Plugins\VaesenVoice\Source\ThirdParty\LiveKit"
set "TEST=%LIVEKIT_DIR%\Win64\VaesenLiveKitBridgeTest.exe"
if not exist "%TEST%" (
    echo ERROR: "%TEST%" not found. Run SetupVoice.bat first.
    exit /b 1
)

for /f "delims=" %%T in ('python "%LIVEKIT_DIR%\Bridge\MintTestToken.py" speaker') do set "SPEAKER_TOKEN=%%T"
for /f "delims=" %%T in ('python "%LIVEKIT_DIR%\Bridge\MintTestToken.py" listener') do set "LISTENER_TOKEN=%%T"

"%TEST%" ws://127.0.0.1:7880 "%SPEAKER_TOKEN%" "%LISTENER_TOKEN%" speaker
exit /b %ERRORLEVEL%
