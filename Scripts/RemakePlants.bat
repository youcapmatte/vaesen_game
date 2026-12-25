@echo off
rem Makes only what grows in Uppsala again (the grass that M_UppsalaGround grows, the bushes and the reeds) from what BuildUppsalaData.py last worked out
rem and the packs of Uppsala\CopyPlants.ps1. The rest of the map stays as it is.
rem Build the editor first (BuildEditor.bat). Close the editor of this checkout before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "UPPSALA_ONLY=plants"
"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
