@echo off
rem Packages the client, uploads it to the update host and records the release in the API (see ReleaseClient.ps1).
rem Usage: ReleaseClient.bat -Version 0.4.0 [-Platform Win64^|Mac^|Linux] [-Required] [-Notes "..."] [-BuildDir folder]
setlocal
call "%~dp0Config.bat" || exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0ReleaseClient.ps1" %*
if errorlevel 1 (
    echo.
    echo ReleaseClient failed; see the message above.
    exit /b 1
)
