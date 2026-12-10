# Hands an account from before sign-in to its player: sets the account's e-mail address, so that whoever signs in
# with that address (and has confirmed it with the mail Auth0 sent) gets this account instead of a new one.
# Run it before that person signs in for the first time.
#
#   LinkAccount.ps1 -Username mattias -Email someone@example.com            the deployed test API
#   LinkAccount.ps1 -Username mattias -Email someone@example.com -Local     the API on this computer
param(
    [Parameter(Mandatory)] [string] $Username,
    [Parameter(Mandatory)] [string] $Email,
    [switch] $Local,
    [string] $ApiUrl
)

$ErrorActionPreference = 'Stop'

# The API's address and access key are the game's own (DefaultGame.ini).
$ini = Get-Content (Join-Path $PSScriptRoot '..\VaesenGame\Config\DefaultGame.ini')
function Get-GameSetting([string] $name) {
    $line = $ini | Where-Object { $_ -match "^$name=" } | Select-Object -First 1
    if ($line) { ($line -replace "^$name=", '').Trim('"') }
}

if (-not $ApiUrl) { $ApiUrl = if ($Local) { Get-GameSetting 'ApiBaseUrl' } else { Get-GameSetting 'LiveApiBaseUrl' } }
$ApiUrl = $ApiUrl.TrimEnd('/')
$headers = @{}
$key = Get-GameSetting 'ApiAccessKey'
if ($key) { $headers['X-Vaesen-Key'] = $key }

try {
    $account = (Invoke-RestMethod -Uri "$ApiUrl/api/accounts/by-username/$([uri]::EscapeDataString($Username))" -Headers $headers).result
    $body = @{ email = $Email } | ConvertTo-Json
    $saved = (Invoke-RestMethod -Method Put -Uri "$ApiUrl/api/accounts/$($account.id)/email" -Headers $headers -ContentType 'application/json' -Body $body).result
}
catch {
    $message = $_.ErrorDetails.Message
    if ($message) { try { $message = ($message | ConvertFrom-Json).errorMessage } catch { } }
    if (-not $message) { $message = $_.Exception.Message }
    throw "Could not set the address of '$Username' at ${ApiUrl}: $message"
}

if ($saved.auth0UserId) {
    Write-Host "'$($saved.username)' already belongs to a sign-in; the address was saved, and nothing else changes."
}
else {
    Write-Host "'$($saved.username)' now waits for whoever signs in with $($saved.email)."
}
