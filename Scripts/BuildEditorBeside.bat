@echo off
rem Compiles the editor target while an editor or server of this project is still running with Live Coding on.
rem The running process keeps the code it loaded; move its in-use module aside first if the link fails on it.
setlocal
call "%~dp0Config.bat" || exit /b 1

call "%UBT%" %PROJECT_NAME%Editor Win64 Development -Project="%UPROJECT%" -WaitMutex -NoHotReloadFromIDE
exit /b %ERRORLEVEL%
