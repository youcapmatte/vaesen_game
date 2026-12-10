# Sets up the yearly subscription in the store's Stripe account: the product and its yearly price, the events the
# webhook needs for it, and the page where subscribers cancel or change card (Stripe's customer portal).
#
#   Scripts\Aws\SetupStripeSubscription.ps1                  EUR 59.00 a year
#   Scripts\Aws\SetupStripeSubscription.ps1 -Amount 4900     EUR 49.00 a year
#   Scripts\Aws\SetupStripeSubscription.ps1 -CatchUpAmount 1500   EUR 15.00 once, for those who lack earlier mysteries
#
# Run it again after changing the price: Stripe's prices cannot be changed, so a new one takes over the lookup key
# that the API asks for. People who already subscribe keep the price they signed up for.
# Uses the key that SetStripeKeys.ps1 saved, which is never shown. Needs "aws sso login --profile vaesen".
[CmdletBinding()]
param(
    # In cents.
    [int]$Amount = 5900,
    # The one-time fee that brings a new subscriber the earlier mysteries, in cents.
    [int]$CatchUpAmount = 1000,
    [string]$CatchUpLookupKey = 'vaesen-catch-up',
    [string]$CatchUpName = 'Catch up on earlier mysteries',
    [string]$Currency = 'eur',
    [string]$LookupKey = 'vaesen-yearly',
    [string]$Name = 'Vaesen Yearly',
    [string]$WebhookPath = '/api/store/stripe/webhook',
    [string]$SecretName = 'vaesen-test/stripe-keys',
    [string]$Region = 'eu-central-1',
    [string]$AwsProfile = $(if ($env:AWS_PROFILE) { $env:AWS_PROFILE } else { 'vaesen' }),
    # The account the store belongs to: a key from another one is refused.
    [string]$Account = 'acct_1UkrKGAIOoFNPaz5',
    [switch]$AllowLive
)
$ErrorActionPreference = 'Stop'

$secret = aws secretsmanager get-secret-value --secret-id $SecretName --region $Region --profile $AwsProfile --query SecretString --output text
if ($LASTEXITCODE -ne 0) { throw 'Could not read the Stripe key. Run: aws sso login --profile vaesen' }
$key = ($secret | ConvertFrom-Json).secretKey
$secret = $null
if (-not $key.StartsWith('sk_test_') -and -not $AllowLive) { throw 'That is not a sandbox key. For the live account, give -AllowLive.' }
$headers = @{ Authorization = "Bearer $key" }
$key = $null

function Invoke-Stripe([string]$Method, [string]$Path, [hashtable]$Body) {
    Invoke-RestMethod -Method $Method -Uri "https://api.stripe.com/v1/$Path" -Headers $headers -Body $Body
}

$found = (Invoke-Stripe Get 'account').id
if ($found -ne $Account) { throw "The saved key belongs to $found, not to $Account." }

# The product and its price.
$price = (Invoke-Stripe Get "prices?active=true&lookup_keys[]=$LookupKey").data | Select-Object -First 1
if ($price -and $price.unit_amount -eq $Amount -and $price.currency -eq $Currency -and $price.recurring.interval -eq 'year') {
    Write-Host "price     $LookupKey is there already ($($price.id))"
}
else {
    $product = if ($price) { $price.product } else { (Invoke-Stripe Post 'products' @{ name = $Name }).id }
    $price = Invoke-Stripe Post 'prices' @{
        product = $product; unit_amount = $Amount; currency = $Currency; 'recurring[interval]' = 'year'
        lookup_key = $LookupKey; transfer_lookup_key = 'true'
    }
    Write-Host "price     $LookupKey is now $($Amount / 100) $Currency a year ($($price.id))"
}

# The catch-up fee, paid once with the first year.
$once = (Invoke-Stripe Get "prices?active=true&lookup_keys[]=$CatchUpLookupKey").data | Select-Object -First 1
if ($once -and $once.unit_amount -eq $CatchUpAmount -and $once.currency -eq $Currency -and -not $once.recurring) {
    Write-Host "catch-up  $CatchUpLookupKey is there already ($($once.id))"
}
else {
    $product = if ($once) { $once.product } else { (Invoke-Stripe Post 'products' @{ name = $CatchUpName }).id }
    $once = Invoke-Stripe Post 'prices' @{
        product = $product; unit_amount = $CatchUpAmount; currency = $Currency
        lookup_key = $CatchUpLookupKey; transfer_lookup_key = 'true'
    }
    Write-Host "catch-up  $CatchUpLookupKey is now $($CatchUpAmount / 100) $Currency once ($($once.id))"
}

# The webhook: what it already listens to, and the subscription's events.
$wanted = 'customer.subscription.updated', 'customer.subscription.deleted', 'invoice.paid', 'invoice.payment_failed'
$hook = (Invoke-Stripe Get 'webhook_endpoints?limit=100').data | Where-Object { $_.url.EndsWith($WebhookPath) } | Select-Object -First 1
if (-not $hook) {
    Write-Warning "No webhook endpoint ends in $WebhookPath. The store works without it, but hears of renewals only when the subscriber signs in."
}
elseif ($hook.enabled_events -contains '*' -or -not ($wanted | Where-Object { $hook.enabled_events -notcontains $_ })) {
    Write-Host "webhook   $($hook.id) has the events already"
}
else {
    $body = @{}
    $i = 0
    foreach ($name in (@($hook.enabled_events) + $wanted | Select-Object -Unique)) { $body["enabled_events[$i]"] = $name; $i++ }
    Invoke-Stripe Post "webhook_endpoints/$($hook.id)" $body | Out-Null
    Write-Host "webhook   $($hook.id) now also gets: $($wanted -join ', ')"
}

# The customer portal: cancel at the end of the paid year, change card, see receipts.
$portal = (Invoke-Stripe Get 'billing_portal/configurations?active=true&limit=100').data | Where-Object { $_.metadata.store -eq 'vaesen' } | Select-Object -First 1
if (-not $portal) {
    $portal = Invoke-Stripe Post 'billing_portal/configurations' @{
        'features[subscription_cancel][enabled]' = 'true'; 'features[subscription_cancel][mode]' = 'at_period_end'
        'features[payment_method_update][enabled]' = 'true'; 'features[invoice_history][enabled]' = 'true'
        'metadata[store]' = 'vaesen'
    }
}
$headers = $null
Write-Host "portal    $($portal.id)"
Write-Host "In the API's settings, Store:Stripe:PortalConfiguration is to be `"$($portal.id)`"." -ForegroundColor Green
