# Copies the plants that Uppsala uses out of packs downloaded from Fab, to the folders in VaesenGame\Content that their
# files name. They are not in git: the repository is public, and the packs' licence lets the game use them, not the
# repository hand them on. What grows where is in town_plants.py and uppsala_1880.json ("plants"), and as grass in
# CreateUppsalaGreybox.py (GROWS). Run it once on a computer, then CreateUppsalaGreybox.bat (or RemakePlants.bat).
# Download first, with the Epic launcher: Megascans - Meadow Pack, A Boy and His Kite (Open World Demo Collection),
# European Alleys, Meadow - Environment Set and Environment Set. Vault: the folders the launcher may have put them in.
param([string[]]$Vault = @("$env:ProgramData\Epic\EpicGamesLauncher\VaultCache", "F:\Program Files\Epic Games\Launcher\VaultCache"))
$ErrorActionPreference = "Stop"
$content = (Resolve-Path "$PSScriptRoot\..\..\VaesenGame\Content").Path

$packs = @(
    @{ Name = "Megascans - Meadow Pack"; Has = "MegascansMeadowPack\Grass_01"; Take = @("MegascansMeadowPack") },
    @{ Name = "A Boy and His Kite"; Has = "KiteDemo\Environments\Foliage"; Take = @("KiteDemo\Environments\Foliage", "KiteDemo\Environments\Textures", "KiteDemo\Material\WorldCoords-XY.uasset") },
    @{ Name = "European Alleys"; Has = "EuropeanAlleys\Meshes\SM_FoliageA.uasset"; Take = @("EuropeanAlleys\Meshes\SM_Foliage?.uasset", "EuropeanAlleys\Materials\M_Foliage.uasset", "EuropeanAlleys\Textures\T_Foliage_*.uasset") },
    @{ Name = "Meadow - Environment Set"; Has = "Meadow_Environment_Set\Environment\Foliage"; Take = @("Meadow_Environment_Set\Environment\Foliage") },
    @{ Name = "Environment Set"; Has = "Environment_Set\Environment\Foliage"; Take = @("Environment_Set\Environment\Foliage") }
)
foreach ($pack in $packs) {
    $found = $Vault | ForEach-Object { Get-Item "$_\*\data\Content\$($pack.Has)" -ErrorAction SilentlyContinue } | Select-Object -First 1
    if (-not $found -and (Test-Path "$content\$($pack.Has)")) { "$($pack.Name): already here"; continue }
    if (-not $found) { throw "$($pack.Name) is in none of: $($Vault -join ', ')" }
    $from = $found.FullName.Substring(0, $found.FullName.Length - $pack.Has.Length)
    $files = $pack.Take | ForEach-Object { Get-ChildItem "$from$_" -Recurse -File -Filter "*.uasset" }
    foreach ($file in $files) {
        $to = Join-Path $content $file.FullName.Substring($from.Length)
        if ((Test-Path $to)) { continue }       # already here, and perhaps mended by CreateUppsalaGreybox.py
        New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
        Copy-Item -LiteralPath $file.FullName $to
    }
    "$($pack.Name): $(@($files).Count) files"
}
