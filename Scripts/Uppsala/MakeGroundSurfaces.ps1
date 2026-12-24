# Makes the four surfaces of Uppsala's ground (fieldstone, setts, earth, grass) from packs downloaded from Fab, and
# writes them to VaesenGame\Data\Uppsala\surfaces, where CreateUppsalaGreybox.py picks them up. Run it once on a computer.
#
# The packs' licence lets the game use them, not this repository hand them on: neither what this writes nor the textures
# made of it (Content\Vaesen\Maps\Uppsala\Surfaces) are in git. Download these with the Epic launcher first:
#   European Alleys            https://www.fab.com/listings/7587af2d-3c9c-46c7-b0f6-a87fcb3ff180
#   Cobblestone (Megascans)    texture set, 2K
#
# Each surface becomes two pictures of 2048 x 2048, 4 bytes a pixel (blue, green, red, alpha):
#   <name>_c.bgra   colour, and how high each point is in alpha
#   <name>_n.bgra   the normal's x and y in red and green, roughness in blue
param(
    [string]$Vault = "$env:ProgramData\Epic\EpicGamesLauncher\VaultCache",
    [string]$Engine = $(if ($env:UE_ROOT) { $env:UE_ROOT } else { "F:\UE_SOURCE\UE5_8" })
)
$ErrorActionPreference = "Stop"
$game = (Resolve-Path "$PSScriptRoot\..\..\VaesenGame").Path
$out = "$game\Data\Uppsala\surfaces"
$work = "$game\Intermediate\GroundSurfaces"

$first = Get-ChildItem "$Vault\*\data\Content\EuropeanAlleys\Textures\T_CobblesA_BC.uasset" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $first) { throw "European Alleys is not in $Vault" }
$alleys = $first.DirectoryName
$first = Get-ChildItem "$Vault\FabLibrary\Cobblestone-*\*\*\*\Cobblestone_*_BaseColor.jpg" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $first) { throw "Megascans Cobblestone is not in $Vault\FabLibrary" }
$cobble = $first.FullName -replace "_BaseColor\.jpg$", ""

New-Item -ItemType Directory -Force "$work\Content\EuropeanAlleys\Textures", "$work\png", $out | Out-Null

# A pack's textures are Unreal assets: a project of their own opens them and writes them out as pictures.
$parts = foreach ($s in "CobblesA", "GroundDirt", "GroundGrass") { foreach ($m in "BC", "N", "R", "DP") { "${s}_$m" } }
if ($parts | Where-Object { -not (Test-Path "$work\png\$_.png") }) {
    foreach ($part in $parts) { Copy-Item "$alleys\T_$part.uasset" "$work\Content\EuropeanAlleys\Textures" }
    '{"FileVersion":3,"Plugins":[{"Name":"PythonScriptPlugin","Enabled":true}]}' | Set-Content "$work\Extract.uproject" -Encoding ascii
    @"
import unreal
for part in "$($parts -join ' ')".split():
    task = unreal.AssetExportTask()
    task.object = unreal.load_asset("/Game/EuropeanAlleys/Textures/T_" + part)
    task.filename = r"$work\png\%s.png" % part
    task.automated, task.prompt, task.replace_identical, task.exporter = True, False, True, unreal.TextureExporterPNG()
    if not unreal.Exporter.run_asset_export_task(task):
        raise RuntimeError("Could not write out " + part)
"@ | Set-Content "$work\extract.py" -Encoding ascii
    & "$Engine\Engine\Binaries\Win64\UnrealEditor-Cmd.exe" "$work\Extract.uproject" -run=pythonscript "-script=$work\extract.py" -unattended -nosplash | Out-Null
    foreach ($part in $parts) { if (-not (Test-Path "$work\png\$part.png")) { throw "The editor did not write $part.png (see $work\Saved\Logs)" } }
}

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Runtime.InteropServices;
public static class Surface {
    const int N = 2048;
    // A picture as N x N x 3 numbers (blue, green, red), made smaller by averaging whole pixels so that it still tiles.
    static float[] Read(string file) {
        using (var b = new Bitmap(file)) {
            int k = b.Width / N;
            if (b.Width != b.Height || b.Width != k * N) throw new Exception(file + " is " + b.Width + " x " + b.Height);
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var raw = new byte[d.Stride * d.Height]; Marshal.Copy(d.Scan0, raw, 0, raw.Length); b.UnlockBits(d);
            var p = new float[N * N * 3];
            for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) for (int c = 0; c < 3; c++) {
                int sum = 0;
                for (int j = 0; j < k; j++) for (int i = 0; i < k; i++) sum += raw[(y * k + j) * d.Stride + (x * k + i) * 4 + c];
                p[(y * N + x) * 3 + c] = sum / (float)(k * k);
            }
            return p;
        }
    }
    static byte Clip(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v))); }
    // Returns the surface's average colour, in light (linear), red green blue.
    public static double[] Make(string bc, string n, string r, string dp, double even, string to) {
        const int Cells = 16, Side = N / Cells;
        float[] col = Read(bc), nor = Read(n), rou = Read(r), hig = Read(dp);
        // Big blots would show as a pattern across a field: most of the difference between one part and another is taken out.
        var cell = new double[Cells * Cells * 3]; var mean = new double[3];
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) for (int c = 0; c < 3; c++) {
            double v = col[(y * N + x) * 3 + c]; cell[(y / Side * Cells + x / Side) * 3 + c] += v / (Side * Side); mean[c] += v / ((double)N * N);
        }
        var many = new int[256];
        for (int i = 0; i < N * N; i++) many[(int)hig[i * 3 + 1]]++;
        int low = 0, high = 255;
        for (int s = 0; low < 254 && (s += many[low]) < N * N / 50; ) low++;
        for (int s = 0; high > low + 1 && (s += many[high]) < N * N / 50; ) high--;
        var cb = new byte[N * N * 4]; var nb = new byte[N * N * 4]; var light = new double[3];
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) {
            int i = y * N + x;
            double fy = (y + 0.5) / Side - 0.5 + Cells, fx = (x + 0.5) / Side - 0.5 + Cells;
            int y0 = (int)fy, x0 = (int)fx; double ty = fy - y0, tx = fx - x0;
            for (int c = 0; c < 3; c++) {
                double here = 0;
                for (int j = 0; j < 2; j++) for (int k = 0; k < 2; k++)
                    here += cell[((y0 + j) % Cells * Cells + (x0 + k) % Cells) * 3 + c] * (j == 0 ? 1 - ty : ty) * (k == 0 ? 1 - tx : tx);
                cb[i * 4 + c] = Clip(col[i * 3 + c] * Math.Pow(mean[c] / Math.Max(1.0, here), even));
                light[2 - c] += Math.Pow(cb[i * 4 + c] / 255.0, 2.2) / ((double)N * N);
            }
            cb[i * 4 + 3] = Clip(255.0 * (hig[i * 3 + 1] - low) / (high - low));
            nb[i * 4 + 2] = Clip(nor[i * 3 + 2]); nb[i * 4 + 1] = Clip(nor[i * 3 + 1]); nb[i * 4] = Clip(rou[i * 3 + 1]); nb[i * 4 + 3] = 255;
        }
        File.WriteAllBytes(to + "_c.bgra", cb); File.WriteAllBytes(to + "_n.bgra", nb);
        return light;
    }
}
"@

$png = "$work\png"
# metres: how much ground one picture covers. even: how much of its blots is taken out, 0 to 1.
$surfaces = [ordered]@{
    fieldstone = @{ metres = 2.0; even = 0.4; files = "${cobble}_BaseColor.jpg", "${cobble}_Normal.jpg", "${cobble}_Roughness.jpg", "${cobble}_Displacement.jpg" }
    setts      = @{ metres = 2.0; even = 0.4; files = "$png\CobblesA_BC.png", "$png\CobblesA_N.png", "$png\CobblesA_R.png", "$png\CobblesA_DP.png" }
    earth      = @{ metres = 3.5; even = 0.8; files = "$png\GroundDirt_BC.png", "$png\GroundDirt_N.png", "$png\GroundDirt_R.png", "$png\GroundDirt_DP.png" }
    grass      = @{ metres = 3.0; even = 0.8; files = "$png\GroundGrass_BC.png", "$png\GroundGrass_N.png", "$png\GroundGrass_R.png", "$png\GroundGrass_DP.png" }
}
$told = [ordered]@{}
foreach ($name in $surfaces.Keys) {
    $s = $surfaces[$name]; $f = $s.files
    $light = [Surface]::Make($f[0], $f[1], $f[2], $f[3], $s.even, "$out\$name")
    $told[$name] = [ordered]@{ size = 2048; metres = $s.metres; light = @($light | ForEach-Object { [math]::Round($_, 4) }) }
    "$name  light $($told[$name].light -join ' ')"
}
[IO.File]::WriteAllText("$out\surfaces.json", ($told | ConvertTo-Json -Depth 4))
"wrote $out"
