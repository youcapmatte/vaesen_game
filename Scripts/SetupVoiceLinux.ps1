# Sets up in-game voice for the Linux client: fetches LiveKit's C++ SDK for Linux and builds our bridge library
# against it, in an Ubuntu 22.04 container. Run once per PC (and again after changing the bridge or the SDK version),
# then package the Linux client. Needs Docker Desktop running.
#
#   SetupVoiceLinux.bat           fetch the SDK if it's missing, build the bridge
#   SetupVoiceLinux.bat -Force    fetch the SDK again even if it's there
#
# Nothing of this is in git. The result is VaesenGame/Plugins/VaesenVoice/Source/ThirdParty/LiveKit/Linux, which
# VaesenVoice.Build.cs looks for; without it the Linux client builds without voice.
#
# What the player's PC needs: glibc 2.35 or later (Ubuntu 22.04, or any distribution of 2022 or later), libcurl 4 and
# OpenSSL 3. Without them the game starts and says in its log why voice is off.
param([switch]$Force)

$ErrorActionPreference = 'Stop'

# The same SDK release as SetupVoice.ps1, and the SHA-256 GitHub publishes for its Ubuntu 22.04 archive.
$SdkVersion = '1.13.1'
$SdkSha256 = 'df818eda28c916873efd2cc280c7fcd7cd81bb1be246617946f19ba6a07bb29d'
$SdkName = "livekit-sdk-ubuntu-22.04-x64-$SdkVersion"
$SdkUrl = "https://github.com/livekit/client-sdk-cpp/releases/download/v$SdkVersion/$SdkName.tar.gz"

$LiveKitDir = Join-Path $PSScriptRoot '..\VaesenGame\Plugins\VaesenVoice\Source\ThirdParty\LiveKit' | Resolve-Path
$SdkRoot = Join-Path $LiveKitDir 'sdk'
$SdkDir = Join-Path $SdkRoot $SdkName

if ($Force -or -not (Test-Path (Join-Path $SdkDir 'lib\liblivekit.so'))) {
    $Archive = Join-Path $LiveKitDir "$SdkName.tar.gz"
    Write-Host "Downloading $SdkUrl"
    Invoke-WebRequest -Uri $SdkUrl -OutFile $Archive -UseBasicParsing

    $Actual = (Get-FileHash -Path $Archive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($Actual -ne $SdkSha256) {
        Remove-Item $Archive
        throw "The download's SHA-256 is $Actual, expected $SdkSha256. Nothing was unpacked."
    }

    if (Test-Path $SdkDir) { Remove-Item $SdkDir -Recurse -Force }
    New-Item -ItemType Directory -Force $SdkRoot | Out-Null
    tar -xzf $Archive -C $SdkRoot
    if ($LASTEXITCODE -ne 0) { throw 'Unpacking the SDK failed.' }
    Remove-Item $Archive
    Write-Host "LiveKit C++ SDK $SdkVersion for Linux unpacked to $SdkDir"
}
else {
    Write-Host "LiveKit C++ SDK $SdkVersion for Linux is already at $SdkDir"
}

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Docker is needed to build the Linux bridge.' }

# Built where the oldest system we support is: what is built on Ubuntu 22.04 runs on it and on anything newer.
$Build = "apt-get update -qq > /dev/null && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq cmake g++ make > /dev/null && " +
    "cmake -S /lk/Bridge -B /tmp/build -DCMAKE_BUILD_TYPE=Release -DLIVEKIT_SDK_DIR=/lk/sdk/$SdkName && cmake --build /tmp/build"
docker run --rm -v "$($LiveKitDir):/lk" ubuntu:22.04 bash -c $Build
if ($LASTEXITCODE -ne 0) { throw 'Building the bridge failed.' }

Write-Host ''
Write-Host "Voice for Linux is set up: $(Join-Path $LiveKitDir 'Linux')"
Write-Host 'Next: ReleaseClient.bat -Version <version> -Platform Linux.'
