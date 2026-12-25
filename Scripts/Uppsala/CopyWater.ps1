# Copies the ripples and the froth of Uppsala's water out of a pack downloaded from Fab. Not in git, as the other packs'
# files are not. Run it once on a computer, then CreateUppsalaGreybox.bat (or RemakeWater.bat).
# Download first, with the Epic launcher: Water Materials by tharlevfx. Its licence (CC BY) asks that the game's
# credits name it: "Water Materials" by tharlevfx, CC BY 4.0.
param([string[]]$Vault = @("$env:ProgramData\Epic\EpicGamesLauncher\VaultCache", "F:\Program Files\Epic Games\Launcher\VaultCache"))
$ErrorActionPreference = "Stop"
$content = (Resolve-Path "$PSScriptRoot\..\..\VaesenGame\Content").Path
$to = "$content\WaterMaterials\Textures"

$from = $Vault | ForEach-Object { Get-Item "$_\*\data\Content\WaterMaterials\Textures" -ErrorAction SilentlyContinue } | Select-Object -First 1
if (-not $from) { throw "Water Materials is in none of: $($Vault -join ', ')" }
New-Item -ItemType Directory -Force $to | Out-Null
foreach ($name in "T_River_Waves01_Normals", "T_Lake_Waves01_Normals", "T_Ocean_Foam") { Copy-Item "$($from.FullName)\$name.uasset" $to; "copied $name" }
