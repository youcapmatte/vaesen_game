@echo off
rem Uploads the packaged Linux server to GameLift and points the test environment at it. See DeployServer.ps1.
setlocal
call "%~dp0Config.bat" || exit /b 1
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0DeployServer.ps1" %*
exit /b %ERRORLEVEL%
