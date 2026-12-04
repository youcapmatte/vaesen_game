@echo off
rem Builds L_Gruvbo, the grey-box of the Gruvbo level, by running Editor\CreateGruvboGreybox.py headless.
rem Build the editor first (BuildEditor.bat). Close the editor before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateGruvboGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
