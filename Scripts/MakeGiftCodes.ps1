# Makes codes that give a product without payment, for testers and campaigns, and shows who has used them.
#
#   MakeGiftCodes.ps1 -Campaign testers-2027 -Count 20                  20 codes for the game, on this computer's API
#   MakeGiftCodes.ps1 -Campaign testers-2027 -Count 20 -Live            on the deployed API
#   MakeGiftCodes.ps1 -Campaign press -Count 5 -Product vaesen-dance-of-dreams -Live -OutFile codes.csv
#   MakeGiftCodes.ps1 -Campaign testers-2027 -List -Live                the campaign's codes and who used them
#
# A player uses one in the launcher (Shop > Redeem a code). Anyone who has a code can use it, once.
# A mystery's code gives the mystery alone: the game comes with a code of its own.
param(
    [Parameter(Mandatory)] [string] $Campaign,
    [int] $Count = 1,
    [string] $Product = 'vaesen',
    [switch] $List,
    [switch] $Live,
    [string] $OutFile,
    [string] $ApiUrl
)

$ErrorActionPreference = 'Stop'

# The API's address and access key are the game's own (DefaultGame.ini).
$ini = Get-Content (Join-Path $PSScriptRoot '..\VaesenGame\Config\DefaultGame.ini')
function Get-GameSetting([string] $name) {
    $line = $ini | Where-Object { $_ -match "^$name=" } | Select-Object -First 1
    if ($line) { ($line -replace "^$name=", '').Trim('"') }
}

if (-not $ApiUrl) { $ApiUrl = if ($Live) { Get-GameSetting 'LiveApiBaseUrl' } else { Get-GameSetting 'ApiBaseUrl' } }
$ApiUrl = $ApiUrl.TrimEnd('/')
$headers = @{}
$key = Get-GameSetting 'ApiAccessKey'
if ($key) { $headers['X-Vaesen-Key'] = $key }

try {
    $answer = if ($List) { Invoke-RestMethod -Uri "$ApiUrl/api/gift-codes/$([uri]::EscapeDataString($Campaign))" -Headers $headers }
    else {
        $body = @{ productId = $Product; count = $Count; campaign = $Campaign } | ConvertTo-Json
        Invoke-RestMethod -Method Post -Uri "$ApiUrl/api/gift-codes" -Headers $headers -ContentType 'application/json' -Body $body
    }
}
catch {
    $message = $_.ErrorDetails.Message
    if ($message) { try { $message = ($message | ConvertFrom-Json).errorMessage } catch { } }
    if (-not $message) { $message = $_.Exception.Message }
    throw "The API at $ApiUrl said no: $message"
}

$codes = @($answer.result.gifts | Select-Object code, productName, state, usedBy)
if ($OutFile) {
    $codes | Export-Csv -Path $OutFile -NoTypeInformation -Encoding UTF8
    Write-Host "$($codes.Count) codes of '$Campaign' in $OutFile."
}
else {
    $codes | Format-Table -AutoSize | Out-Host
    Write-Host "$($codes.Count) codes of '$Campaign' at $ApiUrl."
}
