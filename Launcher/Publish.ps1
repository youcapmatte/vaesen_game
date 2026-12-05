# Builds the launcher as one self-contained file per platform, into Launcher\publish\<runtime>.
# Usage: .\Publish.ps1 [-Runtimes win-x64,linux-x64,osx-arm64,osx-x64]
param(
    [string[]]$Runtimes = @('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64')
)
$ErrorActionPreference = 'Stop'

foreach ($runtime in $Runtimes) {
    $out = Join-Path $PSScriptRoot "publish\$runtime"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    dotnet publish (Join-Path $PSScriptRoot 'Vaesen.Launcher') -c Release -r $runtime --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Publishing $runtime failed." }
    Get-ChildItem $out -Filter *.pdb | Remove-Item
    Get-ChildItem $out | ForEach-Object { '{0,-10} {1,6:N0} MB  {2}' -f $runtime, ($_.Length / 1MB), $_.FullName }
}
