@echo off
rem Makes only the material of the river and the ponds again (M_UppsalaWater), without touching any map.
rem Build the editor first (BuildEditor.bat). Close the editor of this checkout before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "UPPSALA_ONLY=water"
"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
