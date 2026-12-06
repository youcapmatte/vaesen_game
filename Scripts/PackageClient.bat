@echo off
rem Builds, cooks and packages the client-only game into Builds\Client\<Platform>\<Config>.
rem Usage: PackageClient.bat [Development|Shipping] [Win64|Linux]
rem Linux is cross-compiled: run SetupLinuxToolchain.bat once first.
rem Mac builds are packaged on a Mac, with PackageClient.sh.
setlocal
call "%~dp0Config.bat" || exit /b 1

set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=Development"
set "PLATFORM=%~2"
if "%PLATFORM%"=="" set "PLATFORM=Win64"
set "OUT_DIR=%BUILDS_DIR%\Client\%PLATFORM%\%CONFIG%"

if /i "%PLATFORM%"=="Linux" call "%~dp0UseLinuxToolchain.bat" || exit /b 1

call "%UAT%" BuildCookRun ^
    -project="%UPROJECT%" ^
    -noP4 -utf8output -unattended ^
    -client ^
    -platform=%PLATFORM% -clientconfig=%CONFIG% ^
    -build -cook -stage -pak -package -archive ^
    -archivedirectory="%OUT_DIR%"
if errorlevel 1 exit /b 1

echo.
echo Client packaged to "%OUT_DIR%"
exit /b 0
