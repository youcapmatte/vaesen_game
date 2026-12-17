@echo off
rem Builds L_Uppsala, the grey-box of Uppsala in the 1880s: works the town out from map data
rem (Uppsala\BuildUppsalaData.py), then builds the map by running Editor\CreateUppsalaGreybox.py headless.
rem Fetch the map data first, once: python -I Scripts\Uppsala\FetchUppsalaData.py
rem The castle is put into it: run CreateGyllencreutzGreybox.bat first if the castle has changed.
rem Build the editor first (BuildEditor.bat). Close the editor before running.
setlocal
call "%~dp0Config.bat" || exit /b 1

python -I "%~dp0Uppsala\BuildUppsalaData.py" || exit /b 1

rem The map keeps each actor in a file of its own, and a headless rebuild leaves the old files behind: without this
rem every rebuild adds one more copy of every animal, door and lamp. Everything in the map is made by the script.
for %%D in (__ExternalActors__ __ExternalObjects__) do (
    if exist "%~dp0..\VaesenGame\Content\%%D\Vaesen\Maps\L_Uppsala" rmdir /s /q "%~dp0..\VaesenGame\Content\%%D\Vaesen\Maps\L_Uppsala"
)

"%UE_ROOT%\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "%UPROJECT%" -run=pythonscript -script="%~dp0Editor\CreateUppsalaGreybox.py" -unattended -nop4 -nosplash -stdout
exit /b %ERRORLEVEL%
