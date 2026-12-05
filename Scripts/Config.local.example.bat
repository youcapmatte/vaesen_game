@echo off
rem Copy to Config.local.bat (git-ignored) and fill in for this machine.

rem set "UE_ROOT=F:\UE_SOURCE\UE5_8"

rem Where SetupLinuxToolchain.bat installs the Linux cross-compile toolchain (default: <engine drive>:\UnrealToolchains).
rem set "LINUX_TOOLCHAIN_DIR=F:\UnrealToolchains"

rem --- GameLift Anywhere (RegisterAnywhereCompute.bat / RunAnywhereServer.bat) ---
rem AWS CLI profile with GameLift permissions.
set "AWS_PROFILE=vaesen"
set "GAMELIFT_REGION=eu-central-1"
set "GAMELIFT_FLEET_ID=fleet-00000000-0000-0000-0000-000000000000"
rem Custom location attached to the Anywhere fleet.
set "GAMELIFT_LOCATION=custom-vaesen-dev"
rem Name this PC is registered under in the fleet.
set "GAMELIFT_COMPUTE_NAME=%COMPUTERNAME%"
rem Printed by RegisterAnywhereCompute.bat.
set "GAMELIFT_WEBSOCKET_URL="

rem --- Releasing client builds (ReleaseClient.bat) ---
rem S3 bucket behind the launcher's update address. Only needed to release somewhere else than vaesen-game-builds.
rem set "VAESEN_RELEASE_BUCKET=vaesen-game-builds"
rem The API that keeps the release history. Against production also set VAESEN_ADMIN_TOKEN (scope vaesen:admin).
set "VAESEN_API_URL=http://localhost:5230"
