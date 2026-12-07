@echo off
rem Starts the two game servers a case is played on, from the editor build and without GameLift:
rem   the hub, Castle Gyllencreutz, where editor Blom brings the case (port 7777), and
rem   Gruvbo, where its people live and walk their schedules (port 7780, the "gruvbo" world in the API's settings).
rem Each is told its voice room, so NPCs there are heard.
rem
rem Before this: sign in to AWS (the API reads characters from DynamoDB), start the API
rem (dotnet run --project VaesenAPI\Api\Vaesen.Api), the voice server (docker compose in VaesenAPI) and the NPC
rem director (uv run director.py in NpcDirector, with UV_PYTHON_INSTALL_DIR=F:\Caches\uv-python).
rem After this: open the editor, play Standalone, log in and press Play. Blom is by the fire; the carriage for
rem Gruvbo stands outside the gate.
rem
rem A run of the case is the guild's: give the guild's id ("guild-...", as GET api/dev/guilds lists it) and both
rem servers are that guild's instances, as the API names them for its players. Without a guild id the Gruvbo server
rem plays the test Society's run ("caselab", from DefaultGame.ini). Every player who takes the carriage must own the
rem mystery (GrantMystery.bat).
rem
rem Usage: RunMystery.bat [GuildId] [GruvboMap]
rem   RunMystery.bat guild-1a2b3c4d-0000-4000-8000-000000000001
setlocal
call "%~dp0Config.bat" || exit /b 1

set "GUILD=%~1"
if "%GUILD%"=="" set "GUILD=upsala-society"
set "GRUVBO=%~2"
if "%GRUVBO%"=="" set "GRUVBO=/Game/Vaesen/Maps/L_Gruvbo"

if not exist "%UE_EDITOR%" (
    echo ERROR: "%UE_EDITOR%" not found. Build the editor first ^(BuildEditor.bat^).
    exit /b 1
)

start "Vaesen hub :7777" "%UE_EDITOR%" "%UPROJECT%" /Game/Vaesen/Maps/L_Gyllencreutz -server -port=7777 -NoGameLift -VoiceRoom=gyllencreutz-%GUILD% -log
start "Vaesen Gruvbo :7780" "%UE_EDITOR%" "%UPROJECT%" %GRUVBO% -server -port=7780 -NoGameLift -VoiceRoom=gruvbo-%GUILD% -log

rem The world's clock is left paused at the Society's arrival between sessions; starting the servers starts time.
set "SOCIETY=caselab"
if /i "%GUILD:~0,6%"=="guild-" set "SOCIETY=%GUILD%"
call "%~dp0WorldClock.bat" run %SOCIETY% >nul
exit /b 0
