# Publishes terms for playing: the next version of one agreement, in force at once. Everyone it is for has to accept it
# on the game's login screen before they play again. A published version can't be changed, only followed by another.
#
#   PublishPlayTerms.ps1 -Terms game -Local                        the text in Terms\game.txt, on this computer's API
#   PublishPlayTerms.ps1 -Terms game -Live                         the same on the deployed API (asks first)
#   PublishPlayTerms.ps1 -List -Live                               what has been published
#   PublishPlayTerms.ps1 -Account mattias -Live                    what a player has accepted, and what is waiting
#
# -Terms is who it is for, and the name of the file in Scripts\Terms:
#   game                    everyone who plays; covers the whole game with its updates so far
#   mysteries               everyone who has a mystery; one agreement for all mysteries
#   subscription            subscribers
#   vaesen-thursday-wolf    (or another product's store id) those who own it, when it needs rules of its own
# The first line of the file is the title; the rest is the text.
[CmdletBinding(DefaultParameterSetName = 'Publish')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Publish')] [string] $Terms,
    [Parameter(Mandatory, ParameterSetName = 'List')] [switch] $List,
    [Parameter(Mandatory, ParameterSetName = 'Account')] [string] $Account,
    [Parameter(ParameterSetName = 'Publish')] [switch] $Yes,
    [switch] $Local,
    [switch] $Live,
    [string] $ApiUrl
)

$ErrorActionPreference = 'Stop'

# The API's address and access key are the game's own (DefaultGame.ini).
$ini = Get-Content (Join-Path $PSScriptRoot '..\VaesenGame\Config\DefaultGame.ini')
function Get-GameSetting([string] $name) {
    $line = $ini | Where-Object { $_ -match "^$name=" } | Select-Object -First 1
    if ($line) { ($line -replace "^$name=", '').Trim('"') }
}

if (-not $ApiUrl) {
    if ([bool] $Local -eq [bool] $Live) { throw 'Say which API: -Local (this computer) or -Live (the deployed one).' }
    $ApiUrl = if ($Local) { Get-GameSetting 'ApiBaseUrl' } else { Get-GameSetting 'LiveApiBaseUrl' }
}
$ApiUrl = $ApiUrl.TrimEnd('/')
$headers = @{}
$key = Get-GameSetting 'ApiAccessKey'
if ($key) { $headers['X-Vaesen-Key'] = $key }

function Invoke-Api([string] $method, [string] $path, $body) {
    $request = @{ Method = $method; Uri = "$ApiUrl$path"; Headers = $headers }
    if ($body) {
        # As bytes: Windows PowerShell would otherwise not send it as UTF-8.
        $request.Body = [Text.Encoding]::UTF8.GetBytes(($body | ConvertTo-Json))
        $request.ContentType = 'application/json; charset=utf-8'
    }
    try { (Invoke-RestMethod @request).result }
    catch {
        $message = $_.ErrorDetails.Message
        if ($message) { try { $message = ($message | ConvertFrom-Json).errorMessage } catch { } }
        if (-not $message) { $message = $_.Exception.Message }
        throw "${ApiUrl}: $message"
    }
}

if ($List) {
    Invoke-Api Get '/api/play-terms' | Format-Table key, number, title, publishedAt, id -AutoSize
    return
}

if ($Account) {
    $found = Invoke-Api Get "/api/accounts/by-username/$([uri]::EscapeDataString($Account))"
    $state = Invoke-Api Get "/api/play-terms/accounts/$($found.id)"
    Write-Host "Accepted by $($found.username):"
    $state.accepted | Format-Table key, number, @{ Name = 'acceptedAt'; Expression = { $_.createdAt } }, termsId -AutoSize
    Write-Host "Waiting for $($found.username):"
    $state.pending | Format-Table key, number, title, id -AutoSize
    return
}

$file = Join-Path $PSScriptRoot "Terms\$Terms.txt"
if (-not (Test-Path $file)) { throw "There is no $file." }
$content = [IO.File]::ReadAllText($file).Replace("`r`n", "`n").Trim()
$title, $text = $content -split "`n", 2
if (-not "$text".Trim()) { throw "$file needs a title on the first line and the text below it." }

if ($Live -and -not $Yes) {
    Write-Host "'$title' ($($text.Trim().Length) characters) to $ApiUrl."
    Write-Host 'Players can only accept it in a version of the game that has the terms dialog: release that first.'
    if ((Read-Host 'Everyone it is for has to accept it before they play again. Publish? (y/n)') -ne 'y') { return }
}

$published = Invoke-Api Post '/api/play-terms' @{ key = $Terms; title = $title.Trim(); text = $text.Trim() }
Write-Host "Published '$($published.title)', version $($published.number)."
