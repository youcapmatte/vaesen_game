@echo off
rem Makes only the lamps in Uppsala's houses, the forges and the inns' lanterns again, from what BuildUppsalaData.py last worked out.
rem The rest of the map stays as it is.
rem Build the editor first (BuildEditor.bat). Close the editor of this checkout before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "UPPSALA_ONLY=lamps"
"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
