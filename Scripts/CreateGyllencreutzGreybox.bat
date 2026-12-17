@echo off
rem Builds the grey-box Castle Gyllencreutz into L_Gyllencreutz by running Editor\CreateGyllencreutzGreybox.py headless.
rem The castle is played in Uppsala: run CreateUppsalaGreybox.bat after this, which puts it into the town.
rem Build the editor first (BuildEditor.bat). Close the editor before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateGyllencreutzGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
