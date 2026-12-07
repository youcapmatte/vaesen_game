@echo off
rem Compiles the editor target (VaesenGameEditor Win64 Development).
setlocal
call "%~dp0Config.bat" || exit /b 1

rem With the Linux toolchain installed (SetupLinuxToolchain.bat) the editor also gets what it needs to cook for Linux.
if not defined LINUX_TOOLCHAIN_DIR set "LINUX_TOOLCHAIN_DIR=%UE_ROOT:~0,2%\UnrealToolchains"
for /d %%T in ("%LINUX_TOOLCHAIN_DIR%\v*") do if exist "%%T\x86_64-unknown-linux-gnu\bin\clang++.exe" set "LINUX_MULTIARCH_ROOT=%%T\"

call "%UBT%" %PROJECT_NAME%Editor Win64 Development -Project="%UPROJECT%" -WaitMutex
exit /b %ERRORLEVEL%
