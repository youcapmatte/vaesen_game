# Copies the trees that Uppsala uses out of packs downloaded from Fab, to the folders in VaesenGame\Content that their
# files name. They are not in git: the repository is public, and the packs' licence lets the game use them, not the
# repository hand them on. Which tree stands where is in uppsala_1880.json ("trees"). Run it once on a computer, then
# CreateUppsalaGreybox.bat. Download first, with the Epic launcher:
#   European Alleys    https://www.fab.com/listings/7587af2d-3c9c-46c7-b0f6-a87fcb3ff180
param([string]$Vault = "$env:ProgramData\Epic\EpicGamesLauncher\VaultCache")
$ErrorActionPreference = "Stop"
$content = (Resolve-Path "$PSScriptRoot\..\..\VaesenGame\Content").Path

$first = Get-ChildItem "$Vault\*\data\Content\EuropeanAlleys\Meshes\SM_TreeA.uasset" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $first) { throw "European Alleys is not in $Vault" }
$pack = $first.Directory.Parent.FullName
$files = Get-ChildItem "$pack\Meshes\SM_Tree?.uasset", "$pack\Materials\M_Tree*.uasset", "$pack\Textures\T_Tree*.uasset", "$pack\Textures\T_Noise_BC.uasset"
foreach ($file in $files) {
    $to = $file.FullName.Replace($pack, "$content\EuropeanAlleys")
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Copy-Item $file.FullName $to
}
"copied $($files.Count) files to $content\EuropeanAlleys"
