@echo off
rem Makes only the ground of Uppsala again (its textures and M_UppsalaGround), from what BuildUppsalaData.py last worked out
rem and from the surfaces of Uppsala\MakeGroundSurfaces.ps1, without touching any map.
rem Build the editor first (BuildEditor.bat). Close the editor of this checkout before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "UPPSALA_ONLY=ground"
"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
