# Lets the API look after its players' sign-ins in Auth0 (changing the e-mail address, two-step sign-in, signing out
# everywhere, deleting the account), and saves its access in AWS Secrets Manager.
#
#   Scripts\Aws\SetupAuth0Accounts.ps1                        shows what is there and what would change; changes nothing
#   Scripts\Aws\SetupAuth0Accounts.ps1 -Apply                 does it
#   Scripts\Aws\SetupAuth0Accounts.ps1 -Apply -SkipTwoStep    all but two-step sign-in, which Auth0's free plan lacks
#
# It asks for a token for Auth0's Management API, taken from the clipboard: Auth0 dashboard > Applications > APIs >
# Auth0 Management API > API Explorer > copy the token. It is valid for a day, is not kept and not shown.
#
# What it changes in the tenant:
#   1. A new application "Vaesen API accounts" (Machine to Machine; grants: client credentials, password), which may
#      pass on a player's own IP address, so that Auth0 counts wrong passwords per player and not for the whole API.
#   2. Its rights in the Management API:
#        read:users  update:users  update:users_app_metadata  delete:users  delete:authentication_methods
#        read:device_credentials  delete:device_credentials
#   3. The player database (Username-Password-Authentication) is switched on for it, so it can check a password.
#   And for two-step sign-in, unless -SkipTwoStep:
#   4. The factor "one-time password" (an authenticator app) is switched on. Auth0 refuses that on the free plan.
#   5. The tenant's MFA policy is set to "never": only the Action below asks, and only those who chose it.
#   6. The launcher's application may use the MFA grants: the game's login screen needs them.
#   7. The Action "Vaesen two-step sign-in" (Auth0\TwoStepSignIn.js) is made, deployed and added last in the
#      post-login flow. Actions that are there stay, in their order.
# And in AWS: the secret vaesen-test/auth0-management, with its ARN in Infra\cdk.json as "auth0ManagementSecretArn".
#
# Run it again at any time: what is right already is left alone. Then deploy (Infra\README.md).
# To undo it: take "auth0ManagementSecretArn" out of cdk.json, deploy, and delete the application and the Action in Auth0.
# Needs the AWS CLI and "aws sso login --profile vaesen".
[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$SkipTwoStep,
    [string]$Tenant = 'dev-re8bixoo5abz4icf.us.auth0.com',
    # The launcher's application: public, as in Launcher\NorseGames.Launcher.Core\Account.cs.
    [string]$LauncherClientId = 'c5JRYy66NGkt9yNiEZ4T3Zj9QPmLJbYg',
    [string]$Connection = 'Username-Password-Authentication',
    [string]$ApplicationName = 'Vaesen API accounts',
    [string]$ActionName = 'Vaesen two-step sign-in',
    [string]$SecretName = 'vaesen-test/auth0-management',
    [string]$Region = 'eu-central-1',
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' })
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$cdkJson = Join-Path $repoRoot 'Infra\cdk.json'

$scopes = 'read:users', 'update:users', 'update:users_app_metadata', 'delete:users', 'delete:authentication_methods',
    'read:device_credentials', 'delete:device_credentials'
$passwordGrant = 'http://auth0.com/oauth/grant-type/password-realm'
$mfaGrants = 'http://auth0.com/oauth/grant-type/mfa-otp', 'http://auth0.com/oauth/grant-type/mfa-recovery-code'

if ($Apply) {
    # Before anything is made in Auth0: its secret has to have somewhere to go.
    $found = aws secretsmanager list-secrets --filters "Key=name,Values=$SecretName" `
        --query "SecretList[?Name=='$SecretName'] | length(@)" --region $Region --profile $AwsProfile --output text
    if ($LASTEXITCODE -ne 0) { throw 'Could not reach AWS Secrets Manager. Run: aws sso login --profile vaesen' }
}

Read-Host 'Copy the Management API token (API Explorer) to the clipboard, then press Enter' | Out-Null
$token = "$(Get-Clipboard -Raw)".Trim()
if ($token -notmatch '^[\w-]+\.[\w-]+\.[\w-]+$') { throw 'The clipboard does not hold a token.' }
Set-Clipboard -Value ' '
$headers = @{ Authorization = "Bearer $token" }
$token = $null

function Invoke-Auth0([string]$Method, [string]$Path, $Body) {
    $request = @{ Method = $Method; Uri = "https://$Tenant/api/v2/$Path"; Headers = $headers }
    if ($null -ne $Body) {
        $request.ContentType = 'application/json'
        $request.Body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Body -Depth 10 -Compress))
    }
    try { Invoke-RestMethod @request }
    catch {
        $said = $_.ErrorDetails.Message
        if ($said) { try { $said = ($said | ConvertFrom-Json).message } catch { } }
        throw "Auth0 refused $Method $($Path -replace '\?.*$'): $(if ($said) { $said } else { $_.Exception.Message })"
    }
}

# Everything in a list that comes in pages.
function Get-Auth0List([string]$Path) {
    $join = if ($Path.Contains('?')) { '&' } else { '?' }
    for ($page = 0; ; $page++) {
        $items = @(Invoke-Auth0 Get "$Path${join}per_page=50&page=$page" | ForEach-Object { $_ })
        $items
        if ($items.Count -lt 50) { break }
    }
}

# Says what is so already, or does the change (with -Apply), or says that it would.
function Step([string]$What, [bool]$IsSo, [scriptblock]$Do) {
    if ($IsSo) { Write-Host "  is so     $What"; return }
    if (-not $Apply) { Write-Host "  WOULD DO  $What" -ForegroundColor Yellow; return }
    . $Do
    Write-Host "  done      $What" -ForegroundColor Green
}

function Test-HasAll($Have, $Wanted) { -not ($Wanted | Where-Object { @($Have) -notcontains $_ }) }

Write-Host "Tenant $Tenant"
$launcher = Invoke-Auth0 Get "clients/${LauncherClientId}?fields=client_id,name,grant_types&include_fields=true"

# 1. The application.
$script:app = Get-Auth0List 'clients?fields=client_id,name,grant_types,is_token_endpoint_ip_header_trusted&include_fields=true' |
    Where-Object { $_.name -eq $ApplicationName } | Select-Object -First 1
$wantedApp = @{
    grant_types = @('client_credentials', $passwordGrant)
    token_endpoint_auth_method = 'client_secret_post'
    is_token_endpoint_ip_header_trusted = $true
}
Step "application `"$ApplicationName`"" ($app -and (Test-HasAll $app.grant_types $wantedApp.grant_types) -and $app.is_token_endpoint_ip_header_trusted) {
    $script:app = if ($app) { Invoke-Auth0 Patch "clients/$($app.client_id)" $wantedApp }
    else {
        Invoke-Auth0 Post 'clients' ($wantedApp + @{
            name = $ApplicationName; app_type = 'non_interactive'; is_first_party = $true; oidc_conformant = $true
            description = 'Vaesen.Api: changes what a player asks for on the account page of the launcher.'
        })
    }
}

# 2. Its rights.
$audience = "https://$Tenant/api/v2/"
$grant = if ($app) { @(Invoke-Auth0 Get "client-grants?client_id=$($app.client_id)&audience=$([uri]::EscapeDataString($audience))" | ForEach-Object { $_ }) | Select-Object -First 1 }
$same = $grant -and (Test-HasAll $grant.scope $scopes) -and @($grant.scope).Count -eq $scopes.Count
Step "its rights in the Management API: $($scopes -join ' ')" $same {
    if ($grant) { Invoke-Auth0 Patch "client-grants/$($grant.id)" @{ scope = $scopes } | Out-Null }
    else { Invoke-Auth0 Post 'client-grants' @{ client_id = $app.client_id; audience = $audience; scope = $scopes } | Out-Null }
}

# 3. The player database.
$database = Get-Auth0List 'connections?strategy=auth0&fields=id,name,enabled_clients&include_fields=true' | Where-Object { $_.name -eq $Connection } | Select-Object -First 1
if (-not $database) { throw "The tenant has no database called $Connection." }
Step "the database $Connection is on for it" ($app -and @($database.enabled_clients) -contains $app.client_id) {
    Invoke-Auth0 Patch "connections/$($database.id)/clients" @(@{ client_id = $app.client_id; status = $true }) | Out-Null
}

# 4-7. Two-step sign-in.
$twoStep = $false
if ($SkipTwoStep) { Write-Host '  left out  two-step sign-in: the launcher says that it is not available' }
else {
    $otp = Invoke-Auth0 Get 'guardian/factors' | ForEach-Object { $_ } | Where-Object { $_.name -eq 'otp' }
    Step 'the factor "one-time password" is on' ([bool]$otp.enabled) {
        try { Invoke-Auth0 Put 'guardian/factors/otp' @{ enabled = $true } | Out-Null }
        catch { throw "$($_.Exception.Message)`nTwo-step sign-in needs a paid Auth0 plan. Run again with -SkipTwoStep to set up the rest." }
    }

    $policies = @(Invoke-Auth0 Get 'guardian/policies' | ForEach-Object { $_ })
    Step "the tenant's own MFA policy is `"never`" (now: $(if ($policies) { $policies -join ', ' } else { 'never' }))" ($policies.Count -eq 0) {
        Invoke-Auth0 Put 'guardian/policies' @() | Out-Null
    }

    Step "`"$($launcher.name)`" may use the MFA grants" (Test-HasAll $launcher.grant_types $mfaGrants) {
        Invoke-Auth0 Patch "clients/$LauncherClientId" @{ grant_types = @(@($launcher.grant_types) + $mfaGrants | Select-Object -Unique) } | Out-Null
    }

    $code = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Auth0\TwoStepSignIn.js')).Replace("`r`n", "`n")
    $script:action = (Invoke-Auth0 Get "actions/actions?triggerId=post-login&actionName=$([uri]::EscapeDataString($ActionName))").actions |
        Where-Object { $_.name -eq $ActionName } | Select-Object -First 1
    Step "the Action `"$ActionName`" is deployed" ($action -and $action.all_changes_deployed -and $action.code -eq $code) {
        $script:action = if ($action) { Invoke-Auth0 Patch "actions/actions/$($action.id)" @{ code = $code } }
        else { Invoke-Auth0 Post 'actions/actions' @{ name = $ActionName; code = $code; supported_triggers = @(@{ id = 'post-login'; version = 'v3' }) } }

        # Auth0 builds it first, which takes a few seconds.
        for ($try = 0; $try -lt 30 -and $action.status -ne 'built'; $try++) {
            if ($action.status -eq 'failed') { throw 'Auth0 could not build the Action.' }
            Start-Sleep -Seconds 1
            $script:action = Invoke-Auth0 Get "actions/actions/$($action.id)"
        }
        Invoke-Auth0 Post "actions/actions/$($action.id)/deploy" | Out-Null
    }

    $bindings = @((Invoke-Auth0 Get 'actions/triggers/post-login/bindings?per_page=50').bindings | Where-Object { $_ })
    Step 'it runs after every sign-in' ($action -and @($bindings | ForEach-Object { $_.action.id }) -contains $action.id) {
        $all = @($bindings | ForEach-Object { @{ ref = @{ type = 'binding_id'; value = $_.id }; display_name = $_.display_name } })
        $all += @{ ref = @{ type = 'action_id'; value = $action.id }; display_name = $ActionName }
        Invoke-Auth0 Patch 'actions/triggers/post-login/bindings' @{ bindings = $all } | Out-Null
    }
    $twoStep = $true
}

if (-not $Apply) {
    Write-Host "  WOULD DO  the secret $SecretName in AWS ($Region), and its ARN in Infra\cdk.json" -ForegroundColor Yellow
    Write-Host 'Nothing was changed. Run again with -Apply to do it.'
    return
}

# The secret. twoStep tells the API whether it can be turned on at all.
$clientSecret = (Invoke-Auth0 Get "clients/$($app.client_id)?fields=client_secret&include_fields=true").client_secret
$headers = $null
if (-not $clientSecret) { throw 'Auth0 did not give the secret of the application: the token lacks read:client_keys.' }
$values = [ordered]@{ clientId = $app.client_id; clientSecret = $clientSecret; twoStep = "$twoStep".ToLowerInvariant() }
$clientSecret = $null

# Through a file: PowerShell mangles quotes in arguments to native programs.
$file = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($file, ($values | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    if ("$found".Trim() -eq '1') {
        aws secretsmanager put-secret-value --secret-id $SecretName --secret-string "file://$file" --region $Region --profile $AwsProfile --output json | Out-Null
    }
    else {
        aws secretsmanager create-secret --name $SecretName --secret-string "file://$file" `
            --description 'Vaesen test: what the API uses to look after players'' sign-ins in Auth0' `
            --tags 'Key=project,Value=vaesen' 'Key=environment,Value=test' --region $Region --profile $AwsProfile --output json | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw 'Saving the secret failed. Run this again: what is done in Auth0 is left alone.' }
}
finally {
    Remove-Item $file -Force
    $values = $null
}

$arn = "$(aws secretsmanager describe-secret --secret-id $SecretName --query ARN --region $Region --profile $AwsProfile --output text)".Trim()
if ($LASTEXITCODE -ne 0 -or -not $arn.StartsWith('arn:')) { throw 'The secret was saved, but its ARN could not be read.' }

# The ARN goes into cdk.json as text, so the rest of the file keeps its layout.
$json = [IO.File]::ReadAllText($cdkJson)
if ($json -match '"auth0ManagementSecretArn"\s*:\s*"[^"]*"') {
    $json = [regex]::Replace($json, '"auth0ManagementSecretArn"\s*:\s*"[^"]*"', "`"auth0ManagementSecretArn`": `"$arn`"")
}
else {
    $json = [regex]::Replace($json, '("context"\s*:\s*\{\r?\n)', "`$1    `"auth0ManagementSecretArn`": `"$arn`",`n", 1)
}
[IO.File]::WriteAllText($cdkJson, $json, [Text.UTF8Encoding]::new($false))
Write-Host "Saved to $SecretName in $Region; its ARN is in Infra\cdk.json. Deploy to use it: Infra\README.md." -ForegroundColor Green
