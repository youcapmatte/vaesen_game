@echo off
rem Reads or changes the in-world clock of a Society's world through the API (api/behaviour/{society}/clock).
rem Usage: WorldClock.bat [show | pause | run | reset | restart | rate N | skip HH:mm] [SocietyId] [MysteryId]
rem   WorldClock.bat                  what time it is in the world
rem   WorldClock.bat pause            time stands still; people stay where they are
rem   WorldClock.bat run
rem   WorldClock.bat rate 2           in-world minutes per real second (0.5 is 48 real minutes a day)
rem   WorldClock.bat skip 08:00       to the next 08:00; people are placed for it, not walked
rem   WorldClock.bat reset            back to the Society's arrival in the case
rem   WorldClock.bat restart          the whole case over: clock, ledger, beats, trust and memories are deleted
setlocal
set "ACTION=%~1"
if "%ACTION%"=="" set "ACTION=show"
set "VALUE="
if /i "%ACTION%"=="rate" ( set "VALUE=%~2" & shift )
if /i "%ACTION%"=="skip" ( set "VALUE=%~2" & shift )
set "SOCIETY=%~2"
if "%SOCIETY%"=="" set "SOCIETY=caselab"
set "MYSTERY=%~3"
if "%MYSTERY%"=="" set "MYSTERY=mystery-fab4b607-d275-460c-bb12-215de2037fae"
set "URL=http://127.0.0.1:5230/api/behaviour/%SOCIETY%/clock?mysteryId=%MYSTERY%"

if /i "%ACTION%"=="restart" ( curl -s -X DELETE "http://127.0.0.1:5230/api/behaviour/%SOCIETY%/cases/%MYSTERY%/run" & echo. & exit /b 0 )
if /i "%ACTION%"=="show"  ( curl -s "%URL%" & echo. & exit /b 0 )
if /i "%ACTION%"=="pause" set "BODY={\"mode\":\"paused\"}"
if /i "%ACTION%"=="run"   set "BODY={\"mode\":\"running\"}"
if /i "%ACTION%"=="reset" set "BODY={\"reset\":true}"
if /i "%ACTION%"=="rate"  set "BODY={\"rate\":%VALUE%}"
if /i "%ACTION%"=="skip"  set "BODY={\"skipTo\":\"%VALUE%\"}"
if not defined BODY ( echo Unknown action "%ACTION%". & exit /b 1 )
curl -s -X POST "%URL%" -H "Content-Type: application/json" -d "%BODY%"
echo.
