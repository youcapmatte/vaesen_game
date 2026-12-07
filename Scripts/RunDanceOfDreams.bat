@echo off
rem Starts the two game servers The Dance of Dreams is played on, from the editor build and without GameLift:
rem   the hub, Castle Gyllencreutz, where the maid Elin Alm brings Klint's letter (port 7777), and
rem   the Witch Cat Inn, where the case is (port 7781, the "witchcat" world in the API's settings).
rem It is RunMystery.bat for another case: read that file for what must be running first.
rem Every player who takes the coach must own the mystery:
rem   GrantMystery.bat <Username> mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5
rem The map must exist first (CreateWitchCatInnGreybox.bat), and the castle rebuilt for its second carriage
rem (CreateGyllencreutzGreybox.py).
rem
rem Usage: RunDanceOfDreams.bat [GuildId]
setlocal
call "%~dp0Config.bat" || exit /b 1

set "MYSTERY=mystery-7d0c5a9e-3b1f-4c2a-9e6d-da0ce0fd4ea5"
set "GUILD=%~1"
if "%GUILD%"=="" set "GUILD=upsala-society"

if not exist "%UE_EDITOR%" (
    echo ERROR: "%UE_EDITOR%" not found. Build the editor first ^(BuildEditor.bat^).
    exit /b 1
)

start "Vaesen hub :7777" "%UE_EDITOR%" "%UPROJECT%" /Game/Vaesen/Maps/L_Gyllencreutz -server -port=7777 -NoGameLift -VoiceRoom=gyllencreutz-%GUILD% -log
start "Vaesen Witch Cat Inn :7781" "%UE_EDITOR%" "%UPROJECT%" /Game/Vaesen/Maps/L_WitchCatInn -server -port=7781 -NoGameLift -VoiceRoom=witchcat-%GUILD% -log

rem The world's clock is left paused at the Society's arrival between sessions; starting the servers starts time.
set "SOCIETY=caselab"
if /i "%GUILD:~0,6%"=="guild-" set "SOCIETY=%GUILD%"
call "%~dp0WorldClock.bat" run %SOCIETY% %MYSTERY% >nul
exit /b 0
