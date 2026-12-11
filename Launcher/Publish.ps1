# Builds the launcher as one self-contained file per platform, into Launcher\publish\<runtime>.
#
#   .\Publish.ps1                     build all four runtimes
#   .\Publish.ps1 -Upload             ... and offer them to launchers that are already installed
#   .\Publish.ps1 -Upload -NoBuild    offer what is in Launcher\publish as it is
#
# -Upload puts the files where a running launcher looks for a newer version of itself (LauncherUpdater.cs):
#
#   launcher-updates/<version>/<runtime>/<file>     the launcher files, first
#   launcher-updates/latest.json                    version, and each file's key, size and SHA-256, last
#
# on the games' update host (bucket vaesen-game-builds behind CloudFront), which is public. <version> is <Version>
# in NorseGames.Launcher.csproj: raise it for every release, since launchers only take a version above their own.
# Afterwards it leaves the release's commits in launcher/news-source/launcher/<version>.json (private), from which the
# Nexus has Claude write "What's new in the launcher". Commit before releasing, or the news misses what isn't committed.
# The download site has its own private copy: NexusTable\Infra\publish-launcher.ps1.
# Needs the AWS CLI and "aws sso login --profile vaesen".
param(
    [string[]]$Runtimes = @('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64'),
    [switch]$Upload,
    [switch]$NoBuild,
    # Upload over a version that is already there.
    [switch]$Force,
    [string]$Bucket = 'vaesen-game-builds',
    [string]$Region = 'eu-central-1',
    [string]$AwsProfile = 'vaesen'
)
$ErrorActionPreference = 'Stop'
$Prefix = 'launcher-updates'

if (-not $NoBuild) {
    foreach ($runtime in $Runtimes) {
        $out = Join-Path $PSScriptRoot "publish\$runtime"
        if (Test-Path $out) { Remove-Item -Recurse -Force $out }
        dotnet publish (Join-Path $PSScriptRoot 'NorseGames.Launcher') -c Release -r $runtime --self-contained `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "Publishing $runtime failed." }
        Get-ChildItem $out -Filter *.pdb | Remove-Item
        Get-ChildItem $out | ForEach-Object { '{0,-10} {1,6:N0} MB  {2}' -f $runtime, ($_.Length / 1MB), $_.FullName }
    }
}
if (-not $Upload) { return }

function Invoke-Aws([string]$What, [string[]]$Arguments) {
    $output = & aws @Arguments --profile $AwsProfile --region $Region
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
    $output
}

$project = Join-Path $PSScriptRoot 'NorseGames.Launcher\NorseGames.Launcher.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "<Version> in $project has to be major.minor.patch, not '$version'." }

$existing = Invoke-Aws "Listing $Prefix/$version/" @('s3api', 'list-objects-v2', '--bucket', $Bucket, '--prefix', "$Prefix/$version/", '--max-keys', '1', '--no-paginate', '--query', 'KeyCount', '--output', 'text')
if ($existing -ne '0' -and -not $Force) {
    throw "Launcher $version is already on the update host. Raise <Version> in the csproj and publish again, or pass -Force to replace it."
}

# The version launchers have now, for the news. Read before it is replaced.
$previousVersion = $null
try { $previousVersion = (Invoke-Aws "Reading $Prefix/latest.json" @('s3', 'cp', "s3://$Bucket/$Prefix/latest.json", '-', '--only-show-errors') | Out-String | ConvertFrom-Json).version } catch { }

$files = foreach ($runtime in $Runtimes) {
    $found = @(Get-ChildItem (Join-Path $PSScriptRoot "publish\$runtime") -File -ErrorAction SilentlyContinue)
    if ($found.Count -ne 1) { throw "Launcher\publish\$runtime has $($found.Count) files; there should be exactly one." }
    [pscustomobject]@{
        runtime = $runtime
        key     = "$Prefix/$version/$runtime/$($found[0].Name)"
        size    = $found[0].Length
        sha256  = (Get-FileHash $found[0].FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        path    = $found[0].FullName
    }
}

foreach ($file in $files) {
    Write-Host ('{0,-10} {1,7:N1} MB  ->  s3://{2}/{3}' -f $file.runtime, ($file.size / 1MB), $Bucket, $file.key)
    Invoke-Aws "Uploading $($file.key)" @('s3', 'cp', $file.path, "s3://$Bucket/$($file.key)", '--content-type', 'application/octet-stream', '--only-show-errors') | Out-Null
}

$release = [ordered]@{
    version   = $version
    published = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    files     = @($files | Select-Object runtime, key, size, sha256)
}
$releaseFile = Join-Path ([IO.Path]::GetTempPath()) "norse-games-launcher-update-$([guid]::NewGuid()).json"
try {
    # Without a byte order mark, which Windows PowerShell's Set-Content would add.
    [IO.File]::WriteAllText($releaseFile, ($release | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
    # Last, so no launcher is told about files that aren't there yet.
    Invoke-Aws "Uploading $Prefix/latest.json" @('s3', 'cp', $releaseFile, "s3://$Bucket/$Prefix/latest.json", '--content-type', 'application/json', '--cache-control', 'no-cache', '--only-show-errors') | Out-Null
}
finally {
    Remove-Item $releaseFile -ErrorAction SilentlyContinue
}
Write-Host "Installed launchers now update themselves to $version (s3://$Bucket/$Prefix/latest.json)."

# What's new: the commits since the last release. The release is out, so nothing here may stop it.
try {
    $newsPrefix = 'launcher/news-source/launcher'
    $encoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
    try {
        $commit = (& git -C $PSScriptRoot rev-parse HEAD).Trim()
        $previousCommit = $null
        if ($previousVersion -and $previousVersion -ne $version) {
            # The commit that release was made from; the first time, the one that gave the project its version.
            try { $previousCommit = (& aws s3 cp "s3://$Bucket/$newsPrefix/$previousVersion.json" - --only-show-errors --profile $AwsProfile --region $Region 2>$null | Out-String | ConvertFrom-Json).commit } catch { }
            # One this copy of the repository does not have is no use.
            if ($previousCommit) { try { & git -C $PSScriptRoot cat-file -e "$previousCommit^{commit}" 2>$null; if ($LASTEXITCODE -ne 0) { $previousCommit = $null } } catch { $previousCommit = $null } }
            if (-not $previousCommit) { $previousCommit = & git -C $PSScriptRoot log "-S<Version>$previousVersion</Version>" --format=%H -- $project | Select-Object -Last 1 }
        }
        [string[]]$range = if ($previousCommit) { @("$previousCommit..HEAD") } else { @('-20', 'HEAD') }
        $log = (& git -C $PSScriptRoot log @range --no-merges '--format=%H%x1f%s%x1f%b%x1e' -- $PSScriptRoot) -join "`n"
    }
    finally { [Console]::OutputEncoding = $encoding }
    $commits = @($log -split [char]0x1e | ForEach-Object { $_.Trim() } | Where-Object { $_ } | ForEach-Object {
        $part = $_ -split [char]0x1f
        [ordered]@{ sha = $part[0]; subject = $part[1]; body = $part[2].Trim() }
    })
    if ($commits.Count -eq 0) { throw 'there are no commits since the last release.' }
    $source = [ordered]@{
        gameId = 'launcher'; version = $version; published = $release.published; commit = $commit
        previousCommit = $previousCommit; previousVersion = $previousVersion; commits = $commits
    }
    $sourceFile = Join-Path ([IO.Path]::GetTempPath()) "norse-launcher-news-$([guid]::NewGuid()).json"
    try {
        [IO.File]::WriteAllText($sourceFile, ($source | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
        Invoke-Aws "Uploading $newsPrefix/$version.json" @('s3', 'cp', $sourceFile, "s3://$Bucket/$newsPrefix/$version.json", '--content-type', 'application/json', '--only-show-errors') | Out-Null
    }
    finally { Remove-Item $sourceFile -ErrorAction SilentlyContinue }
    Write-Host "$($commits.Count) commits are ready for `"What's new`"."
}
catch { Write-Warning "The launcher is released, but its news was not prepared: $($_.Exception.Message)" }
