# Releases a client build to players: package, publish to the update host (S3 behind CloudFront), and record the
# release in Vaesen.Api (Config<GameVersion>, per platform).
#
#   ReleaseClient.bat -Version 0.4.0                         package Win64 Shipping and release it
#   ReleaseClient.bat -Version 0.4.0 -Required               ... and turn away clients older than 0.4.0
#   ReleaseClient.bat -Version 0.4.0 -Platform Linux         cross-compiled; run SetupLinuxToolchain.bat once first
#   pwsh Scripts/ReleaseClient.ps1 -Version 0.4.0 -Platform Mac        on a Mac: packages with PackageClient.sh
#   ReleaseClient.bat -Version 0.4.0 -Platform Mac -BuildDir <folder>   release a build that was packaged elsewhere
#   ReleaseClient.bat -Version 0.5.0 -ReleaseDate 2027-01-15T18:00Z     upload now, go live later with -Promote
#   ReleaseClient.bat -Version 0.5.0 -Promote                make an uploaded version the one players get (also: roll back)
#
# What it does, in order:
#   1. Writes the version to ProjectVersion in VaesenGame\Config\DefaultGame.ini (the client reports it to the API).
#   2. Packages the client (PackageClient.bat), unless -BuildDir points at a packaged build.
#   3. Turns the build into manifest + objects in Builds\Publish (Launcher\NorseGames.Launcher.Publisher).
#   4. Uploads new objects, then the manifest, to the bucket. Only changed files are uploaded.
#   5. Records the release in the API: POST /api/game-version/{platform}/releases.
#
# Settings come from parameters or the environment (set them in Scripts\Config.local.bat):
#   VAESEN_RELEASE_BUCKET   the S3 bucket behind the update address (default vaesen-game-builds, served by
#                           CloudFront at https://d1hhrw115qinj1.cloudfront.net)
#   VAESEN_API_URL          the API to record the release in (default http://localhost:5230; the deployed test API
#                           is https://vaesen-api.norsegamingstudio.com, the one Shipping clients talk to)
#   VAESEN_ADMIN_TOKEN      access token with the vaesen:admin scope (not needed against a Development API)
#   AWS_PROFILE             AWS CLI profile (default vaesen); run "aws sso login" first
#
# On macOS and Linux run it with PowerShell 7 (pwsh); it needs the .NET SDK and the AWS CLI there too.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+(\.\d+){0,2}$')][string]$Version,
    [ValidateSet('Win64', 'Mac', 'Linux')][string]$Platform = 'Win64',
    [ValidateSet('Shipping', 'Development')][string]$Config = 'Shipping',
    [string]$BuildDir,
    [string]$Executable,
    [switch]$Required,
    [string]$Notes = '',
    [datetime]$ReleaseDate,
    [switch]$Promote,
    [string]$Channel = 'live',
    [string]$Bucket = $(if ($env:VAESEN_RELEASE_BUCKET) { $env:VAESEN_RELEASE_BUCKET } else { 'vaesen-game-builds' }),
    [string]$ApiUrl = $(if ($env:VAESEN_API_URL) { $env:VAESEN_API_URL } else { 'http://localhost:5230' }),
    [string]$AdminToken = $env:VAESEN_ADMIN_TOKEN,
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' }),
    [string]$PublishDir,
    [switch]$SkipUpload,
    [switch]$SkipRegister
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
if (-not $PublishDir) { $PublishDir = [IO.Path]::Combine($Root, 'Builds', 'Publish') }
$ApiUrl = $ApiUrl.TrimEnd('/')
$Scheduled = $PSBoundParameters.ContainsKey('ReleaseDate') -and $ReleaseDate.ToUniversalTime() -gt [datetime]::UtcNow
# The deployed test API asks every caller for the key the game sends (ApiAccessKey in DefaultGame.ini); a local API ignores it.
$AccessKey = if ([IO.File]::ReadAllText([IO.Path]::Combine($Root, 'VaesenGame', 'Config', 'DefaultGame.ini')) -match '(?m)^ApiAccessKey=(.+)$') { $Matches[1].Trim() }

function Step([string]$Text) { Write-Host "`n== $Text" -ForegroundColor Cyan }

function Invoke-Aws {
    aws @args --profile $AwsProfile
    if ($LASTEXITCODE -ne 0) { throw "aws $($args[0]) $($args[1]) failed." }
}

function Invoke-Api([string]$Method, [string]$Path, $Body) {
    $request = @{ Method = $Method; Uri = "$ApiUrl$Path"; ContentType = 'application/json'; Headers = @{} }
    if ($AdminToken) { $request.Headers.Authorization = "Bearer $AdminToken" }
    if ($AccessKey) { $request.Headers.'X-Vaesen-Key' = $AccessKey }
    if ($null -ne $Body) { $request.Body = ($Body | ConvertTo-Json) }
    try {
        return (Invoke-RestMethod @request).result
    }
    catch {
        # The API answers { success, errorMessage, errorCode } also on failures.
        $message = $_.ErrorDetails.Message
        try { $message = ($message | ConvertFrom-Json).errorMessage } catch { }
        if (-not $message) { $message = $_.Exception.Message }
        throw "$Method $ApiUrl$Path failed: $message"
    }
}

if (-not $SkipUpload -and -not $Bucket) {
    throw 'No bucket: pass -Bucket or set VAESEN_RELEASE_BUCKET (Scripts\Config.local.bat). Use -SkipUpload to stop before uploading.'
}
if (-not $BuildDir -and -not $Promote -and $Platform -eq 'Mac' -and $env:OS -eq 'Windows_NT') {
    throw 'A Mac build has to be packaged on a Mac: run this script there (pwsh Scripts/ReleaseClient.ps1 ...), or package there and pass -BuildDir.'
}
$ManifestKey = "$Channel/$Platform/manifest.json"
$VersionKey = "$Channel/$Platform/versions/$Version/manifest.json"

# ---- Promote: make an already uploaded version the current one -------------------------------------------------
if ($Promote) {
    Step "Making $Platform $Version the build players get"
    Invoke-Aws s3 cp "s3://$Bucket/$VersionKey" "s3://$Bucket/$ManifestKey" --cache-control 'no-cache' --content-type 'application/json'
    Write-Host "Done. Launchers now install $Version on $Platform."
    Write-Host "If this is a rollback, also withdraw the newer release so it stops counting as latest or required:"
    Write-Host "  PUT $ApiUrl/api/game-version/$Platform/releases/<newer version>   { `"withdrawn`": true }"
    return
}

# ---- Before the long part: is this version free? --------------------------------------------------------------
if (-not $SkipRegister) {
    Step "Checking $ApiUrl"
    $current = Invoke-Api GET "/api/game-version/$Platform"
    if ($current.releases | Where-Object { $_.version -eq $Version }) {
        throw "Version $Version is already released on $Platform. Pick a new version number."
    }
    Write-Host "$Platform is at $(if ($current.latest) { $current.latest } else { '(nothing released)' }); releasing $Version."
}

# ---- 1. ProjectVersion -----------------------------------------------------------------------------------------
if (-not $BuildDir) {
    Step "Setting ProjectVersion=$Version"
    $iniPath = [IO.Path]::Combine($Root, 'VaesenGame', 'Config', 'DefaultGame.ini')
    $ini = [IO.File]::ReadAllText($iniPath)
    $section = '[/Script/EngineSettings.GeneralProjectSettings]'
    if ($ini -match '(?m)^ProjectVersion=.*$') {
        $ini = $ini -replace '(?m)^ProjectVersion=.*$', "ProjectVersion=$Version"
    }
    elseif ($ini.Contains($section)) {
        $ini = $ini.Replace($section, "$section`nProjectVersion=$Version")
    }
    else {
        $ini = "$section`nProjectVersion=$Version`n`n" + $ini.TrimStart()
    }
    [IO.File]::WriteAllText($iniPath, $ini, [Text.UTF8Encoding]::new($false))
    Write-Host 'DefaultGame.ini changed: commit it with the release.'

    # ---- 2. Package --------------------------------------------------------------------------------------------
    Step "Packaging $Platform $Config"
    if ($env:OS -eq 'Windows_NT') {
        & (Join-Path $PSScriptRoot 'PackageClient.bat') $Config $Platform
    }
    else {
        & bash (Join-Path $PSScriptRoot 'PackageClient.sh') $Config $Platform
    }
    if ($LASTEXITCODE -ne 0) { throw 'Packaging failed.' }
    $BuildDir = [IO.Path]::Combine($Root, 'Builds', 'Client', $Platform, $Config)
}

# UAT archives into a platform folder (WindowsClient, LinuxClient, MacClient) under the folder it was given.
$BuildDir = (Resolve-Path $BuildDir).Path
$uatFolder = Join-Path $BuildDir (@{ Win64 = 'WindowsClient'; Linux = 'LinuxClient'; Mac = 'MacClient' }[$Platform])
if (Test-Path $uatFolder) { $BuildDir = $uatFolder }

if (-not $Executable) {
    $Executable = switch ($Platform) {
        'Win64' { 'VaesenGameClient.exe' }
        'Linux' { 'VaesenGameClient.sh' }
        'Mac' {
            $binary = Get-ChildItem -Path $BuildDir -Recurse -File |
                Where-Object { $_.FullName -match '\.app[\\/]Contents[\\/]MacOS[\\/][^\\/]+$' } | Select-Object -First 1
            if (-not $binary) { throw "No .app bundle found in $BuildDir. Pass -Executable." }
            $binary.FullName.Substring($BuildDir.Length + 1).Replace('\', '/')
        }
    }
}
if (-not (Test-Path (Join-Path $BuildDir $Executable))) {
    throw "The executable '$Executable' is not in $BuildDir. Pass -Executable <path relative to the build folder>."
}

# ---- 3. Manifest + objects -------------------------------------------------------------------------------------
Step "Publishing $BuildDir to $PublishDir"
dotnet run --project ([IO.Path]::Combine($Root, 'Launcher', 'NorseGames.Launcher.Publisher')) -c Release -- `
    --catalog ([IO.Path]::Combine($Root, 'Launcher', 'Catalog', "$Channel.json")) --game vaesen --build $BuildDir --out $PublishDir --version $Version --platform $Platform --channel $Channel --executable $Executable
if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }

$manifest = Get-Content (Join-Path $PublishDir $VersionKey) -Raw | ConvertFrom-Json
$sizeBytes = ($manifest.files | Measure-Object -Property size -Sum).Sum
$fileCount = @($manifest.files).Count

# ---- 4. Upload: objects first, the manifest players read last ---------------------------------------------------
if ($SkipUpload) {
    Write-Host "`nSkipping upload (-SkipUpload). The update host's files are in $PublishDir."
}
else {
    Step "Uploading to s3://$Bucket"
    # Objects are named by their content, so an object that is there is never different: compare by size only.
    Invoke-Aws s3 sync (Join-Path $PublishDir 'objects') "s3://$Bucket/objects" --size-only --no-progress `
        --cache-control 'public,max-age=31536000,immutable'
    Invoke-Aws s3 cp (Join-Path $PublishDir $VersionKey) "s3://$Bucket/$VersionKey" --cache-control 'no-cache' --content-type 'application/json'
    if ($Scheduled) {
        Write-Host "Scheduled for $($ReleaseDate.ToUniversalTime().ToString('u')): the build is uploaded but launchers do not get it yet."
        Write-Host "When it is time: ReleaseClient.bat -Version $Version -Platform $Platform -Promote"
    }
    else {
        Invoke-Aws s3 cp (Join-Path $PublishDir $ManifestKey) "s3://$Bucket/$ManifestKey" --cache-control 'no-cache' --content-type 'application/json'
    }
    # The list of games the launcher shows (Launcher\Catalog\<channel>.json).
    Invoke-Aws s3 cp (Join-Path $PublishDir "catalog/$Channel.json") "s3://$Bucket/catalog/$Channel.json" --cache-control 'no-cache' --content-type 'application/json'
}

# ---- 5. Record the release --------------------------------------------------------------------------------------
if ($SkipRegister) {
    Write-Host "`nSkipping the API (-SkipRegister)."
}
else {
    Step "Recording the release in $ApiUrl"
    $body = @{ version = $Version; required = [bool]$Required; notes = $Notes; sizeBytes = $sizeBytes; fileCount = $fileCount }
    if ($PSBoundParameters.ContainsKey('ReleaseDate')) { $body.releaseDate = $ReleaseDate.ToUniversalTime().ToString('o') }
    $result = Invoke-Api POST "/api/game-version/$Platform/releases" $body
    Write-Host "$Platform`: latest $($result.latest), minimum $(if ($result.minimum) { $result.minimum } else { '(none)' }), $(@($result.releases).Count) release(s) in the history."
}

Write-Host "`nReleased $Platform $Version ($fileCount files, $([math]::Round($sizeBytes / 1MB)) MB)." -ForegroundColor Green
