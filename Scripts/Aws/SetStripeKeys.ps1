# Puts the store's Stripe keys where the deployed API reads them: the secret vaesen-test/stripe-keys in AWS Secrets
# Manager, and its ARN in Infra\cdk.json as "stripeKeysSecretArn" (Infra\lib\vaesen-test-stack.ts).
#
#   Scripts\Aws\SetStripeKeys.ps1
#
# It asks for two things, each taken from the clipboard so that neither is typed, shown or kept in a file:
#   1. the secret key of the Stripe sandbox (Developers > API keys, "sk_test_...")
#   2. the signing secret of the webhook endpoint (Developers > Webhooks > the endpoint, "whsec_..."); Enter alone
#      leaves it out: the store then works from the launcher's own asking, without the webhook.
# Run it again after changing either, then deploy (Infra\README.md) so the API reads the new values.
# Needs the AWS CLI and "aws sso login --profile vaesen". Nothing is printed but the kinds and lengths.
[CmdletBinding()]
param(
    [string]$SecretName = 'vaesen-test/stripe-keys',
    [string]$Region = 'eu-central-1',
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' }),
    # A live key ("sk_live_...") is refused unless this is given: the test environment is for the sandbox.
    [switch]$AllowLive
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$cdkJson = Join-Path $repoRoot 'Infra\cdk.json'

function Read-FromClipboard([string]$What, [string]$Prefix, [switch]$Optional) {
    while ($true) {
        $skip = if ($Optional) { ' (or type "skip")' } else { '' }
        $answer = Read-Host "Copy $What to the clipboard, then press Enter$skip"
        if ($Optional -and $answer.Trim() -eq 'skip') { return $null }
        $value = "$(Get-Clipboard -Raw)".Trim()
        if ($value.StartsWith($Prefix) -and $value -notmatch '\s') { return $value }
        Write-Host "The clipboard does not hold something that starts with $Prefix. Try again." -ForegroundColor Yellow
    }
}

$found = aws secretsmanager list-secrets --filters "Key=name,Values=$SecretName" `
    --query "SecretList[?Name=='$SecretName'] | length(@)" --region $Region --profile $AwsProfile --output text
if ($LASTEXITCODE -ne 0) { throw 'Could not reach AWS Secrets Manager. Run: aws sso login --profile vaesen' }

$secretKey = Read-FromClipboard 'the sandbox secret key (sk_test_...)' 'sk_'
if ($secretKey.StartsWith('sk_live_') -and -not $AllowLive) {
    throw 'That is a live key. The test environment takes the sandbox key (sk_test_...).'
}
$webhookSecret = Read-FromClipboard 'the webhook signing secret (whsec_...)' 'whsec_' -Optional
Set-Clipboard -Value ' '

# Both names are always there: the API's container does not start when one it is told to read is missing.
$values = [ordered]@{ secretKey = $secretKey; webhookSecret = $(if ($webhookSecret) { $webhookSecret } else { 'not-set' }) }

# Through a file: PowerShell mangles quotes in arguments to native programs.
$file = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($file, ($values | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    if ("$found".Trim() -eq '1') {
        aws secretsmanager put-secret-value --secret-id $SecretName --secret-string "file://$file" --region $Region --profile $AwsProfile --output json | Out-Null
    }
    else {
        aws secretsmanager create-secret --name $SecretName --secret-string "file://$file" `
            --description 'Vaesen test: the Stripe sandbox secret key and webhook signing secret of the store' `
            --tags 'Key=project,Value=vaesen' 'Key=environment,Value=test' --region $Region --profile $AwsProfile --output json | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw 'Saving the secret failed.' }
}
finally {
    Remove-Item $file -Force
}

$arn = "$(aws secretsmanager describe-secret --secret-id $SecretName --query ARN --region $Region --profile $AwsProfile --output text)".Trim()
if ($LASTEXITCODE -ne 0 -or -not $arn.StartsWith('arn:')) { throw 'The secret was saved, but its ARN could not be read.' }

# The ARN goes into cdk.json as text, so the rest of the file keeps its layout.
$json = [IO.File]::ReadAllText($cdkJson)
if ($json -match '"stripeKeysSecretArn"\s*:\s*"[^"]*"') {
    $json = [regex]::Replace($json, '"stripeKeysSecretArn"\s*:\s*"[^"]*"', "`"stripeKeysSecretArn`": `"$arn`"")
}
else {
    $json = [regex]::Replace($json, '("context"\s*:\s*\{\r?\n)', "`$1    `"stripeKeysSecretArn`": `"$arn`",`n", 1)
}
[IO.File]::WriteAllText($cdkJson, $json, [Text.UTF8Encoding]::new($false))

Write-Host ('secretKey       {0} key, {1} characters' -f $(if ($secretKey.StartsWith('sk_test_')) { 'sandbox' } else { 'LIVE' }), $secretKey.Length)
Write-Host ('webhookSecret   {0}' -f $(if ($webhookSecret) { "$($webhookSecret.Length) characters" } else { 'left out' }))
Write-Host "Saved to $SecretName in $Region; its ARN is in Infra\cdk.json. Deploy to use it: Infra\README.md." -ForegroundColor Green
