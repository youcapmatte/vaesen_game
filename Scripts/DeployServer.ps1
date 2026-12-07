# Puts a packaged Linux dedicated server on a GameLift managed fleet and points the test environment at it.
#
#   PackageServer.bat Linux Development        first: package the server
#   DeployServer.bat                           upload it, start a fleet, repoint the alias, remove the old fleet
#   DeployServer.bat -BuildId build-...          start a fleet from a build that is already uploaded
#   DeployServer.bat -KeepOldFleet             ... but leave the fleet the alias pointed at running
#   DeployServer.bat -OldFleetFirst            remove the old fleet before starting the new one: for an account that
#                                              may have only one fleet. No one can play for about 25 minutes.
#   DeployServer.bat -Restart                  start the current fleet's servers again with today's settings (the NPC
#                                              director's address and key), without a new build or fleet
#   DeployServer.bat -Stop                     scale the current fleet to no instances (nothing to pay for; no one can play)
#   DeployServer.bat -Start                    ... and back to one
#
# What it does, in order:
#   1. Copies the build without debug symbols and adds install.sh to it (GameLift runs it on every new instance: the upload loses the executable bits).
#   2. Uploads the build (aws gamelift upload-build).
#   3. Creates a fleet that runs -Processes server processes per instance, each on its own port from 7777.
#      A process hosts one world instance at a time (a guild's hub, a town...), so that is how many can run at once.
#   4. Waits for the fleet to become active (about 20 minutes), then points the alias "vaesen-test" at it.
#      Vaesen.Api creates its game sessions on that alias (Infra/), so from then on players land on the new build.
#   5. Deletes the fleet the alias pointed at before.
#
# The servers are told which API to talk to on their command line (-ApiBaseUrl=, default LiveApiBaseUrl in
# DefaultGame.ini), and where the NPC director is (-DirectorUrl; its key is read from the secret Infra made,
# vaesen-test/director-key). Without that secret the servers start with no director and NPCs stay mute. Needs the AWS CLI and "aws sso login --profile vaesen".
[CmdletBinding()]
param(
    [string]$BuildDir,
    [string]$BuildId,
    [string]$Config = 'Development',
    [string]$InstanceType = 'c5.large',
    [ValidateRange(1, 10)][int]$Processes = 3,
    [string]$ApiUrl,
    [string]$AliasName = 'vaesen-test',
    [string]$DirectorUrl = 'https://vaesen-npc.norsegamingstudio.com',
    [string]$DirectorKeySecret = 'vaesen-test/director-key',
    [string]$Region = $(if ($env:GAMELIFT_REGION) { $env:GAMELIFT_REGION } else { 'eu-central-1' }),
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' }),
    [switch]$KeepOldFleet,
    [switch]$OldFleetFirst,
    [switch]$Restart,
    [switch]$Stop,
    [switch]$Start
)

$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$FirstPort = 7777
# The version of the GameLift server SDK in VaesenGame\Plugins\GameLiftServerSDK (sdkVersion in GameLiftServerAPI.cpp).
$ServerSdkVersion = '5.6.0'

function Step([string]$Text) { Write-Host "`n== $Text" -ForegroundColor Cyan }

# Runs the AWS CLI and returns its JSON output as objects.
function Invoke-Aws {
    $output = aws @args --region $Region --profile $AwsProfile --output json
    if ($LASTEXITCODE -ne 0) { throw "aws $($args[0]) $($args[1]) failed." }
    if ($output) { return ($output -join "`n") | ConvertFrom-Json }
}

# Arguments holding JSON go through a file: PowerShell mangles quotes in arguments to native programs.
function New-JsonFile($Value) {
    $file = [IO.Path]::GetTempFileName()
    [IO.File]::WriteAllText($file, (ConvertTo-Json $Value -Depth 6 -Compress), [Text.UTF8Encoding]::new($false))
    return "file://$file"
}

# What a fleet runs: one server per port, told which API and which NPC director to talk to.
function Get-RuntimeConfiguration([string]$LaunchPath, [string]$Api) {
    # The director's key is not in the build: it is made with the director (Infra) and handed over here. These are
    # settings of UVaesenNpcSubsystem, overridden on the command line (possible in a Development server).
    $director = ''
    $key = aws secretsmanager get-secret-value --secret-id $DirectorKeySecret --query SecretString --output text --region $Region --profile $AwsProfile 2>$null
    if ($LASTEXITCODE -eq 0 -and $key -and $DirectorUrl) {
        $section = '[/Script/VaesenGame.VaesenNpcSubsystem]'
        $director = " -ini:Game:$section`:DirectorUrl=$DirectorUrl,$section`:DirectorKey=$key"
        Write-Host "NPC director: $DirectorUrl"
    }
    else {
        Write-Host "No NPC director: the secret $DirectorKeySecret is not there. NPCs stay mute." -ForegroundColor Yellow
    }
    $lastPort = $FirstPort + $Processes - 1
    return @{
        # A world's map has to load before its session counts as started.
        GameSessionActivationTimeoutSeconds = 300
        MaxConcurrentGameSessionActivations = $Processes
        ServerProcesses                     = @($FirstPort..$lastPort | ForEach-Object {
                @{
                    LaunchPath           = $LaunchPath
                    Parameters           = "VaesenGame -port=$_ -log -ApiBaseUrl=$Api$director"
                    ConcurrentExecutions = 1
                }
            })
    }
}

$alias = (Invoke-Aws gamelift list-aliases --name $AliasName).Aliases | Select-Object -First 1
if (-not $alias) { throw "There is no GameLift alias '$AliasName' in $Region. Deploy Infra first (cdk deploy)." }
$oldFleetId = $alias.RoutingStrategy.FleetId

# ---- Restart: the current fleet's servers again, with today's settings ------------------------------------------
if ($Restart) {
    if (-not $oldFleetId) { throw "The alias '$AliasName' doesn't point at a fleet yet." }
    $current = (Invoke-Aws gamelift describe-runtime-configuration --fleet-id $oldFleetId).RuntimeConfiguration
    $Processes = @($current.ServerProcesses).Count
    if (-not $ApiUrl -and $current.ServerProcesses[0].Parameters -match '-ApiBaseUrl=(\S+)') { $ApiUrl = $Matches[1] }
    if (-not $ApiUrl) { throw 'No API address: pass -ApiUrl.' }
    Step "Restarting the servers of fleet $oldFleetId"
    $runtime = Get-RuntimeConfiguration $current.ServerProcesses[0].LaunchPath $ApiUrl
    Invoke-Aws gamelift update-runtime-configuration --fleet-id $oldFleetId --runtime-configuration (New-JsonFile $runtime) | Out-Null
    # Running servers keep the settings they started with: replace the instance. Worlds that are running end.
    Invoke-Aws gamelift update-fleet-capacity --fleet-id $oldFleetId --desired-instances 0 --min-size 0 --max-size 1 | Out-Null
    do {
        Start-Sleep -Seconds 15
        $counts = (Invoke-Aws gamelift describe-fleet-capacity --fleet-ids $oldFleetId).FleetCapacity[0].InstanceCounts
    } while ($counts.ACTIVE + $counts.PENDING + $counts.TERMINATING -gt 0)
    Invoke-Aws gamelift update-fleet-capacity --fleet-id $oldFleetId --desired-instances 1 --min-size 0 --max-size 1 | Out-Null
    do {
        Start-Sleep -Seconds 15
        $counts = (Invoke-Aws gamelift describe-fleet-capacity --fleet-ids $oldFleetId).FleetCapacity[0].InstanceCounts
    } while ($counts.ACTIVE -lt 1)
    Write-Host "The servers are up again with the new settings." -ForegroundColor Green
    return
}

# ---- Stop / Start: scale the current fleet ----------------------------------------------------------------------
if ($Stop -or $Start) {
    if (-not $oldFleetId) { throw "The alias '$AliasName' doesn't point at a fleet yet." }
    $count = if ($Start) { 1 } else { 0 }
    Invoke-Aws gamelift update-fleet-capacity --fleet-id $oldFleetId --desired-instances $count --min-size 0 --max-size 1 | Out-Null
    Write-Host "Fleet $oldFleetId now wants $count instance(s). $(if ($Start) { 'It takes a few minutes before worlds can start.' } else { 'Running worlds end when the instance stops.' })"
    return
}

# ---- 1. The build ------------------------------------------------------------------------------------------------
if (-not $BuildDir) { $BuildDir = [IO.Path]::Combine($Root, 'Builds', 'Server', 'Linux', $Config) }
$BuildDir = (Resolve-Path $BuildDir).Path
$uatFolder = Join-Path $BuildDir 'LinuxServer'
if (Test-Path $uatFolder) { $BuildDir = $uatFolder }

$binary = Get-ChildItem (Join-Path $BuildDir 'VaesenGame\Binaries\Linux') -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^VaesenGameServer(-Linux-\w+)?$' } | Select-Object -First 1
if (-not $binary) { throw "No Linux server in $BuildDir. Run PackageServer.bat Linux $Config first." }
$launchPath = "/local/game/VaesenGame/Binaries/Linux/$($binary.Name)"

$ini = [IO.File]::ReadAllText([IO.Path]::Combine($Root, 'VaesenGame', 'Config', 'DefaultGame.ini'))
if (-not $ApiUrl -and $ini -match '(?m)^LiveApiBaseUrl="?([^"\r\n]+)"?') { $ApiUrl = $Matches[1] }
if (-not $ApiUrl) { throw 'No API address: pass -ApiUrl or set LiveApiBaseUrl in DefaultGame.ini.' }
$version = if ($ini -match '(?m)^ProjectVersion=(.+)$') { $Matches[1].Trim() } else { '0.0.0' }
$label = "$version-$(Get-Date -Format 'yyyyMMdd-HHmm')"

if ($BuildId) {
    $build = (Invoke-Aws gamelift describe-build --build-id $BuildId).Build
    $label = $build.Version
}
else {
    Step "Preparing $BuildDir"
    # Upload a copy without the debug symbols: they are more than half of the build and the servers don't use them.
    $uploadDir = "$($BuildDir.TrimEnd('\'))-Upload"
    robocopy $BuildDir $uploadDir /MIR /XF *.debug *.sym Manifest_*.txt install.sh /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the build to $uploadDir failed (robocopy $LASTEXITCODE)." }
    $BuildDir = $uploadDir
    # GameLift runs install.sh on each new instance, after unpacking the build to /local/game. Not as root: hence sudo.
    $install = @(
        '#!/bin/bash'
        '# Written by Scripts/DeployServer.ps1. Uploading from Windows loses the executable bits, and the server'
        '# (which runs as gl-user-server) has to be able to write its logs.'
        "sudo chmod +x $launchPath || exit 1"
        'sudo mkdir -p /local/game/VaesenGame/Saved || exit 1'
        'sudo chmod -R a+rwX /local/game/VaesenGame/Saved || exit 1'
    ) -join "`n"
    [IO.File]::WriteAllText((Join-Path $BuildDir 'install.sh'), "$install`n", [Text.UTF8Encoding]::new($false))
    Write-Host "Server $($binary.Name), API $ApiUrl"

    # ---- 2. Upload ---------------------------------------------------------------------------------------------------
    Step "Uploading build $label"
    aws gamelift upload-build --name vaesen-server --build-version $label --build-root $BuildDir `
        --operating-system AMAZON_LINUX_2023 --server-sdk-version $ServerSdkVersion --region $Region --profile $AwsProfile | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'aws gamelift upload-build failed.' }
    $build = (Invoke-Aws gamelift list-builds).Builds | Where-Object { $_.Version -eq $label } | Select-Object -First 1
}
if (-not $build) { throw "The uploaded build $label is not in the build list." }
while ($build.Status -eq 'INITIALIZED') {
    Start-Sleep -Seconds 5
    $build = (Invoke-Aws gamelift describe-build --build-id $build.BuildId).Build
}
if ($build.Status -ne 'READY') { throw "Build $($build.BuildId) is $($build.Status)." }
Write-Host "Build $($build.BuildId) is ready ($([math]::Round($build.SizeOnDisk / 1MB)) MB)."

# ---- The old fleet first, where the account's limit leaves no room for two --------------------------------------
if ($OldFleetFirst -and $oldFleetId) {
    Step "Deleting the old fleet $oldFleetId first: no one can play until the new one is up"
    Invoke-Aws gamelift update-fleet-capacity --fleet-id $oldFleetId --desired-instances 0 --min-size 0 --max-size 0 | Out-Null
    Invoke-Aws gamelift delete-fleet --fleet-id $oldFleetId | Out-Null
    # It counts against the limit until it is gone.
    while ((Invoke-Aws gamelift list-fleets).FleetIds -contains $oldFleetId) { Start-Sleep -Seconds 15 }
    Write-Host 'The old fleet is gone.'
    $oldFleetId = $null
}

# ---- 3. Fleet ----------------------------------------------------------------------------------------------------
Step "Creating a fleet: $InstanceType, $Processes server process(es)"
$lastPort = $FirstPort + $Processes - 1
$runtime = Get-RuntimeConfiguration $launchPath $ApiUrl
$inbound = @(@{ FromPort = $FirstPort; ToPort = $lastPort; IpRange = '0.0.0.0/0'; Protocol = 'UDP' })
$fleet = (Invoke-Aws gamelift create-fleet --name "vaesen-test-$label" --description "Vaesen test servers, build $label" `
        --build-id $build.BuildId --ec2-instance-type $InstanceType --fleet-type ON_DEMAND --compute-type EC2 `
        --runtime-configuration (New-JsonFile $runtime) --ec2-inbound-permissions (New-JsonFile $inbound) `
        --new-game-session-protection-policy NoProtection `
        --tags 'Key=project,Value=vaesen' 'Key=environment,Value=test').FleetAttributes
Write-Host "Fleet $($fleet.FleetId). Waiting for it to become active; this takes about 20 minutes."

$seen = @{}
while ($true) {
    Start-Sleep -Seconds 30
    foreach ($event in (Invoke-Aws gamelift describe-fleet-events --fleet-id $fleet.FleetId).Events | Sort-Object EventTime) {
        if (-not $seen.ContainsKey($event.EventId)) {
            $seen[$event.EventId] = $true
            Write-Host "  $($event.EventCode)  $($event.Message)"
        }
    }
    $status = (Invoke-Aws gamelift describe-fleet-attributes --fleet-ids $fleet.FleetId).FleetAttributes[0].Status
    if ($status -eq 'ACTIVE') { break }
    if ($status -eq 'ERROR') {
        throw "Fleet $($fleet.FleetId) failed to start; see the events above. It is left in place for its logs: delete it with 'aws gamelift delete-fleet --fleet-id $($fleet.FleetId)'."
    }
}
# One instance is enough for testing; -Stop takes it to none.
Invoke-Aws gamelift update-fleet-capacity --fleet-id $fleet.FleetId --desired-instances 1 --min-size 0 --max-size 1 | Out-Null

# ---- 4. Alias ----------------------------------------------------------------------------------------------------
Step "Pointing the alias $AliasName at the new fleet"
Invoke-Aws gamelift update-alias --alias-id $alias.AliasId --routing-strategy "Type=SIMPLE,FleetId=$($fleet.FleetId)" | Out-Null

# ---- 5. The old fleet --------------------------------------------------------------------------------------------
if ($oldFleetId -and $oldFleetId -ne $fleet.FleetId) {
    if ($KeepOldFleet) {
        Write-Host "The old fleet $oldFleetId is still running (-KeepOldFleet)."
    }
    else {
        Step "Deleting the old fleet $oldFleetId"
        Invoke-Aws gamelift update-fleet-capacity --fleet-id $oldFleetId --desired-instances 0 --min-size 0 --max-size 0 | Out-Null
        Invoke-Aws gamelift delete-fleet --fleet-id $oldFleetId | Out-Null
    }
}

Write-Host "`nServers for build $label are up: fleet $($fleet.FleetId), alias $($alias.AliasId)." -ForegroundColor Green
