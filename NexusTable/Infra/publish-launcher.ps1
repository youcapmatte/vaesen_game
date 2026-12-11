<#
.SYNOPSIS
    Uploads the launcher that Launcher\Publish.ps1 built, and makes it the one the download site offers.

.DESCRIPTION
    Reads <PublishDir>\<runtime>\ (win-x64, osx-arm64, osx-x64, linux-x64; one file each) and uploads to the game
    builds' bucket:

        launcher/<version>/<runtime>/<file>     the launcher files, first
        launcher/<version>/release.json         what was uploaded: version, date, and each file's key, size and SHA-256
        launcher/latest.json                    the same, last: the download page (/download in NexusTable/Web) reads this

    The files are private. The web app hands signed-in visitors links to them that work for five minutes.

    To go back to an earlier launcher, run this again with that -Version and -Promote: nothing is uploaded but latest.json.

    Needs the AWS CLI with the profile signed in: aws sso login --profile vaesen

.EXAMPLE
    ..\..\Launcher\Publish.ps1; .\publish-launcher.ps1
    Builds the launcher and uploads it under the version in Launcher\NorseGames.Launcher\NorseGames.Launcher.csproj.

.EXAMPLE
    .\publish-launcher.ps1 -Version 0.1.0 -Promote
    Offers 0.1.0 again, from the files already in the bucket.
#>
param(
    # Default: <Version> in Launcher\NorseGames.Launcher\NorseGames.Launcher.csproj.
    [string]$Version,
    # Default: Launcher\publish in this repository.
    [string]$PublishDir,
    [string]$Bucket = "vaesen-game-builds",
    [string]$Prefix = "launcher",
    [string]$Region = "eu-central-1",
    [string]$AwsProfile = "vaesen",
    # Offer a version that is already in the bucket, without uploading.
    [switch]$Promote,
    # Upload over a version that is already in the bucket.
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$Runtimes = @("win-x64", "osx-arm64", "osx-x64", "linux-x64")
$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$Prefix = $Prefix.Trim("/")

function Invoke-Aws([string]$What, [string[]]$Arguments) {
    $output = & aws @Arguments --profile $AwsProfile --region $Region
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
    $output
}

if (-not $Version) {
    $project = Join-Path $RepositoryRoot "Launcher\NorseGames.Launcher\NorseGames.Launcher.csproj"
    if (-not (Test-Path $project)) { throw "Pass -Version: there is no $project to read it from." }
    $Version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    if (-not $Version) { throw "Pass -Version: $project has no <Version>." }
}
# The version is a folder name in the bucket and part of the downloaded file's name.
if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z.+_-]{0,63}$' -or $Version.Contains("..")) {
    throw "'$Version' can't be used as a version: letters, digits, '.', '+', '_' and '-' only."
}

aws sts get-caller-identity --profile $AwsProfile --query Account --output text | Out-Null
if ($LASTEXITCODE -ne 0) { throw "The AWS profile '$AwsProfile' isn't signed in. Run: aws sso login --profile $AwsProfile" }

$versionPrefix = "$Prefix/$Version"
$releaseKey = "$versionPrefix/release.json"
$releaseFile = Join-Path ([IO.Path]::GetTempPath()) "vaesen-launcher-release-$([guid]::NewGuid()).json"

try {
    $existing = Invoke-Aws "Listing s3://$Bucket/$versionPrefix/" @("s3api", "list-objects-v2", "--bucket", $Bucket, "--prefix", "$versionPrefix/", "--max-keys", "1", "--no-paginate", "--query", "KeyCount", "--output", "text")

    if ($Promote) {
        if ($existing -eq "0") { throw "Version $Version isn't in s3://$Bucket/$Prefix/." }
        Invoke-Aws "Reading $releaseKey" @("s3", "cp", "s3://$Bucket/$releaseKey", $releaseFile, "--only-show-errors") | Out-Null
    }
    else {
        if ($existing -ne "0" -and -not $Force) {
            throw "Version $Version is already in s3://$Bucket/$Prefix/. Raise <Version> in the launcher's csproj and publish again, or pass -Force to replace it, or -Promote to offer it as it is."
        }
        if (-not $PublishDir) { $PublishDir = Join-Path $RepositoryRoot "Launcher\publish" }
        if (-not (Test-Path $PublishDir)) { throw "There is no $PublishDir. Run Launcher\Publish.ps1 first, or pass -PublishDir." }

        $files = foreach ($runtime in $Runtimes) {
            $folder = Join-Path $PublishDir $runtime
            $found = @(Get-ChildItem $folder -File -ErrorAction SilentlyContinue)
            if ($found.Count -eq 0) { Write-Warning "No $runtime build in $PublishDir; the download page will leave it out."; continue }
            if ($found.Count -gt 1) { throw "$folder has $($found.Count) files; Publish.ps1 leaves exactly one." }
            [pscustomobject]@{
                runtime = $runtime
                key     = "$versionPrefix/$runtime/$($found[0].Name)"
                size    = $found[0].Length
                sha256  = (Get-FileHash $found[0].FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                path    = $found[0].FullName
            }
        }
        if (-not $files) { throw "Nothing to upload: $PublishDir has no runtime folders with a file in them." }

        foreach ($file in $files) {
            Write-Host ("{0,-10} {1,7:N1} MB  ->  s3://{2}/{3}" -f $file.runtime, ($file.size / 1MB), $Bucket, $file.key)
            Invoke-Aws "Uploading $($file.key)" @("s3", "cp", $file.path, "s3://$Bucket/$($file.key)", "--content-type", "application/octet-stream", "--only-show-errors") | Out-Null
        }

        $release = [ordered]@{
            version   = $Version
            published = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
            files     = @($files | Select-Object runtime, key, size, sha256)
        }
        # Without a byte order mark, which Windows PowerShell's Set-Content would add.
        [IO.File]::WriteAllText($releaseFile, ($release | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
        Invoke-Aws "Uploading $releaseKey" @("s3", "cp", $releaseFile, "s3://$Bucket/$releaseKey", "--content-type", "application/json", "--only-show-errors") | Out-Null
    }

    # Last, so the page never offers files that aren't there yet.
    Invoke-Aws "Uploading $Prefix/latest.json" @("s3", "cp", $releaseFile, "s3://$Bucket/$Prefix/latest.json", "--content-type", "application/json", "--cache-control", "no-cache", "--only-show-errors") | Out-Null
    Write-Host "The download site now offers launcher $Version (s3://$Bucket/$Prefix/latest.json)."
}
finally {
    Remove-Item $releaseFile -ErrorAction SilentlyContinue
}
