@echo off
rem Builds L_WitchCatInn, the grey-box of the Witch Cat Inn level (The Dance of Dreams), by running Editor\CreateWitchCatInnGreybox.py headless.
rem Build the editor first (BuildEditor.bat). Close the editor before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateWitchCatInnGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
