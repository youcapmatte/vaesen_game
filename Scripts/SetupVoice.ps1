# Sets up in-game voice for building: fetches LiveKit's C++ SDK and builds our bridge DLL against it.
# Run once per PC (and again after changing the bridge or the SDK version), then BuildEditor.bat.
#
#   SetupVoice.bat           fetch the SDK if it's missing, build the bridge
#   SetupVoice.bat -Force    fetch the SDK again even if it's there
#
# Nothing of this is in git. The result is VaesenGame/Plugins/VaesenVoice/Source/ThirdParty/LiveKit/Win64, which
# VaesenVoice.Build.cs looks for; without it the game builds without voice.
param([switch]$Force)

$ErrorActionPreference = 'Stop'

# The SDK release the bridge is written against, and the SHA-256 GitHub publishes for its Windows archive.
$SdkVersion = '1.13.1'
$SdkSha256 = '6696ee87c78b958bdbf70e5eb39bf85e1c7528ca2a707e6c13b042c8e4360b9d'
$SdkName = "livekit-sdk-windows-x64-$SdkVersion"
$SdkUrl = "https://github.com/livekit/client-sdk-cpp/releases/download/v$SdkVersion/$SdkName.zip"

$LiveKitDir = Join-Path $PSScriptRoot '..\VaesenGame\Plugins\VaesenVoice\Source\ThirdParty\LiveKit' | Resolve-Path
$SdkDir = Join-Path $LiveKitDir "sdk\$SdkName"
$BuildDir = Join-Path $LiveKitDir 'build'

if ($Force -or -not (Test-Path (Join-Path $SdkDir 'lib\livekit.lib'))) {
    $Zip = Join-Path $LiveKitDir "$SdkName.zip"
    Write-Host "Downloading $SdkUrl"
    Invoke-WebRequest -Uri $SdkUrl -OutFile $Zip -UseBasicParsing

    $Actual = (Get-FileHash -Path $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($Actual -ne $SdkSha256) {
        Remove-Item $Zip
        throw "The download's SHA-256 is $Actual, expected $SdkSha256. Nothing was unpacked."
    }

    $SdkRoot = Join-Path $LiveKitDir 'sdk'
    if (Test-Path $SdkRoot) { Remove-Item $SdkRoot -Recurse -Force }
    Expand-Archive -Path $Zip -DestinationPath $SdkRoot
    Remove-Item $Zip
    Write-Host "LiveKit C++ SDK $SdkVersion unpacked to $SdkDir"
}
else {
    Write-Host "LiveKit C++ SDK $SdkVersion is already at $SdkDir"
}

$CMake = (Get-Command cmake -ErrorAction SilentlyContinue).Source
if (-not $CMake) { $CMake = 'C:\Program Files\CMake\bin\cmake.exe' }
if (-not (Test-Path $CMake)) { throw 'CMake 3.21 or later is needed (https://cmake.org/download/).' }

# Release only: the SDK is built against the release C runtime, and the bridge must match it.
& $CMake -S (Join-Path $LiveKitDir 'Bridge') -B $BuildDir -G 'Visual Studio 17 2022' -A x64 "-DLIVEKIT_SDK_DIR=$($SdkDir -replace '\\', '/')"
if ($LASTEXITCODE -ne 0) { throw 'Configuring the bridge failed.' }
& $CMake --build $BuildDir --config Release
if ($LASTEXITCODE -ne 0) { throw 'Building the bridge failed.' }

Write-Host ''
Write-Host "Voice is set up: $(Join-Path $LiveKitDir 'Win64')"
Write-Host 'Next: BuildEditor.bat. To check the bridge against the local voice server: TestVoiceBridge.bat.'
