@echo off
rem Builds L_Uppsala, the grey-box of Uppsala in the 1880s: works the town out from map data
rem (Uppsala\BuildUppsalaData.py), then builds the map by running Editor\CreateUppsalaGreybox.py headless.
rem Fetch the map data first, once: python -I Scripts\Uppsala\FetchUppsalaData.py
rem Build the editor first (BuildEditor.bat). Close the editor before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

python -I "%~dp0Uppsala\BuildUppsalaData.py" || exit /b 1

"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
