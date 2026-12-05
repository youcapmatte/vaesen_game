@echo off
rem Gives an account a mystery, as if it had bought it. There is no shop yet, so this is how a player comes to own one:
rem everyone who takes the carriage to a case's level must own its mystery (403 "mystery_required" otherwise).
rem Needs the API running in Development (its admin endpoints are open there).
rem Usage: GrantMystery.bat <Username> [MysteryId]
rem   GrantMystery.bat Astrid
setlocal
set "USERNAME_=%~1"
if "%USERNAME_%"=="" ( echo Usage: GrantMystery.bat ^<Username^> [MysteryId] & exit /b 1 )
set "MYSTERY=%~2"
if "%MYSTERY%"=="" set "MYSTERY=mystery-fab4b607-d275-460c-bb12-215de2037fae"
set "API=http://127.0.0.1:5230"

set "ACCOUNT="
for /f "usebackq delims=" %%A in (`powershell -NoProfile -Command "try { (Invoke-RestMethod '%API%/api/accounts/by-username/%USERNAME_%').result.id } catch { '' }"`) do set "ACCOUNT=%%A"
if "%ACCOUNT%"=="" ( echo No account named "%USERNAME_%", or the API is not running on %API%. & exit /b 1 )

curl -s -X PUT "%API%/api/accounts/%ACCOUNT%/mysteries/%MYSTERY%"
echo.
exit /b 0
