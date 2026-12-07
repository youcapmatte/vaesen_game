# Installs Epic's Linux cross-compile toolchain, so this Windows PC can package the Linux client.
# Run once per PC (and again after an engine upgrade that asks for a newer toolchain).
#
#   SetupLinuxToolchain.bat                       install the version the engine asks for, if it is missing
#   SetupLinuxToolchain.bat -InstallRoot D:\Tc    ... somewhere else than <engine drive>:\UnrealToolchains
#
# The version comes from the engine (Engine\Config\Linux\Linux_SDK.json). The installer (about 1 GB) is downloaded
# from Epic's CDN, checked to be signed by Epic Games, and run; Windows asks for administrator rights because the
# installer sets the LINUX_MULTIARCH_ROOT environment variable for the whole PC.
#
# Afterwards: close the editor, run BuildEditor.bat (the editor only gets its Linux cooking support when it is
# built with the toolchain present), then PackageClient.bat Shipping Linux.
param(
    [Parameter(Mandatory)][string]$UeRoot,
    [string]$InstallRoot = $env:LINUX_TOOLCHAIN_DIR
)

$ErrorActionPreference = 'Stop'

$sdk = Get-Content (Join-Path $UeRoot 'Engine\Config\Linux\Linux_SDK.json') -Raw | ConvertFrom-Json
$version = $sdk.MainVersion
if (-not $InstallRoot) { $InstallRoot = Join-Path ([IO.Path]::GetPathRoot($UeRoot)) 'UnrealToolchains' }
$installDir = Join-Path $InstallRoot $version
$compiler = Join-Path $installDir 'x86_64-unknown-linux-gnu\bin\clang++.exe'

if (Test-Path $compiler) {
    Write-Host "Linux toolchain $version is already installed in $installDir."
    exit 0
}

New-Item -ItemType Directory -Force $InstallRoot | Out-Null
$installer = Join-Path $InstallRoot "$version.exe"
$url = "https://cdn.unrealengine.com/CrossToolchain_Linux/$version.exe"

Write-Host "Downloading $url"
# curl.exe ships with Windows; -C - carries on with a partial download.
curl.exe --fail --location --continue-at - --output $installer $url
if ($LASTEXITCODE -ne 0) { throw "Download failed. If the engine wants a toolchain Epic has not published under this name, see Epic's 'Linux Development Requirements' page." }

$signature = Get-AuthenticodeSignature $installer
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Epic Games') {
    throw "The installer is not signed by Epic Games (status: $($signature.Status)). Not running it; delete $installer."
}

Write-Host "Installing to $installDir (Windows will ask for administrator rights)"
# /S = silent; /D= must come last and must not be quoted (NSIS). The installer refuses paths with spaces.
if ($installDir -match '\s') { throw "The install folder must not contain spaces: $installDir" }
$process = Start-Process -FilePath $installer -ArgumentList '/S', "/D=$installDir" -Verb RunAs -Wait -PassThru
if ($process.ExitCode -ne 0 -or -not (Test-Path $compiler)) {
    throw "The installer did not finish (exit code $($process.ExitCode)); $compiler is missing."
}

Remove-Item $installer
Write-Host ''
Write-Host "Linux toolchain $version installed in $installDir." -ForegroundColor Green
Write-Host 'Next: close the editor, run Scripts\BuildEditor.bat, then Scripts\PackageClient.bat Shipping Linux.'
