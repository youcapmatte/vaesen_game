# Puts the NPC director's service keys where the deployed director reads them: the secret
# vaesen-test/npc-director-keys in AWS Secrets Manager (Infra\lib\vaesen-test-stack.ts).
#
#   Scripts\Aws\SetDirectorKeys.ps1                 from NpcDirector\.env.local
#   Scripts\Aws\SetDirectorKeys.ps1 -EnvFile <path>   from another file of NAME=value lines
#
# The keys are DEEPGRAM_API_KEY, ANTHROPIC_API_KEY and ELEVEN_API_KEY. Run it again after changing one, then restart
# the director so it reads the new value:
#   aws ecs update-service --cluster <cluster> --service <director service> --force-new-deployment
# Needs the AWS CLI and "aws sso login --profile vaesen". Nothing is printed but the names and lengths.
[CmdletBinding()]
param(
    [string]$EnvFile = [IO.Path]::Combine((Split-Path (Split-Path $PSScriptRoot -Parent) -Parent), 'NpcDirector', '.env.local'),
    [string]$SecretName = 'vaesen-test/npc-director-keys',
    [string]$Region = 'eu-central-1',
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' })
)
$ErrorActionPreference = 'Stop'
$names = 'DEEPGRAM_API_KEY', 'ANTHROPIC_API_KEY', 'ELEVEN_API_KEY'

$values = [ordered]@{}
foreach ($line in Get-Content $EnvFile) {
    if ($line -match '^\s*([A-Z_]+)\s*=\s*(.*?)\s*$' -and $names -contains $Matches[1]) {
        $values[$Matches[1]] = $Matches[2].Trim('"', "'")
    }
}
$missing = $names | Where-Object { -not $values[$_] }
if ($missing) { throw "Missing in $EnvFile`: $($missing -join ', ')." }

# Through a file: PowerShell mangles quotes in arguments to native programs.
$file = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($file, ($values | ConvertTo-Json -Compress), [Text.UTF8Encoding]::new($false))
    # Listed, not described: describing a secret that is not there writes an error, which stops Windows PowerShell.
    $found = aws secretsmanager list-secrets --filters "Key=name,Values=$SecretName" `
        --query "SecretList[?Name=='$SecretName'] | length(@)" --region $Region --profile $AwsProfile --output text
    if ($LASTEXITCODE -ne 0) { throw 'Could not reach AWS Secrets Manager. Run: aws sso login --profile vaesen' }
    if ("$found".Trim() -eq '1') {
        aws secretsmanager put-secret-value --secret-id $SecretName --secret-string "file://$file" --region $Region --profile $AwsProfile --output json | Out-Null
    }
    else {
        aws secretsmanager create-secret --name $SecretName --secret-string "file://$file" `
            --description "Vaesen test: the NPC director's Deepgram, Anthropic and ElevenLabs keys" `
            --tags 'Key=project,Value=vaesen' 'Key=environment,Value=test' --region $Region --profile $AwsProfile --output json | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw 'Saving the secret failed.' }
}
finally {
    Remove-Item $file -Force
}
foreach ($name in $names) { Write-Host ('{0,-18} {1} characters' -f $name, $values[$name].Length) }
Write-Host "Saved to $SecretName in $Region." -ForegroundColor Green
