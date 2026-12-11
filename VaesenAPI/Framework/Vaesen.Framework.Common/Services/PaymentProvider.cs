using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Vaesen.Framework.Common.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// A price at the payment provider. <paramref name="Amount"/> is in the currency's smallest unit;
/// <paramref name="Interval"/> is how often it is charged ("year"), null when once.
/// </summary>
public sealed record ProductPrice(string PriceId, long Amount, string Currency, string? Interval = null);

/// <summary>What a checkout is to be for.</summary>
/// <param name="OncePriceId">For a subscription: a one-time price charged on top, with the first payment only.</param>
/// <param name="TermsUrl">The terms of purchase the buyer accepted, linked from the payment page. Null: no link.</param>
public sealed record CheckoutOrder(string PurchaseId, string AccountId, string ProductId, string PriceId, string SuccessUrl, string CancelUrl, bool IsSubscription = false, string? TermsUrl = null, string? OncePriceId = null);

/// <summary>A payment page at the provider, and what has happened on it.</summary>
public sealed record Checkout(string Id, string? Url, string? PurchaseId, bool IsPaid, bool IsExpired, string? PaymentId, long Amount, string Currency, string? SubscriptionId = null);

/// <summary>A subscription at the provider: whether it still runs, and the periods that were paid for.</summary>
public sealed record ProviderSubscription(string Id, string? CustomerId, bool Running, bool PastDue, bool Renews, IReadOnlyList<SubscriptionPeriod> PaidPeriods);

/// <summary>
/// Something the provider reports to the webhook: about a payment page, or about a subscription the store sold
/// (<see cref="SubscriptionPurchaseId"/> names its purchase). Neither is set for events the store has no use for.
/// </summary>
public sealed record PaymentEvent(string Type, Checkout? Checkout, string? SubscriptionPurchaseId = null);

public sealed class PaymentException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The payment provider as the store needs it. Stripe in production, a fake in tests.</summary>
public interface IPaymentProvider
{
    /// <summary>The name stored on purchases made through it, e.g. "stripe".</summary>
    string Name { get; }

    /// <summary>False when the provider has no key: nothing can be bought.</summary>
    bool IsConfigured { get; }

    /// <summary>The active prices with these lookup keys, by lookup key. A key without a price is left out.</summary>
    Task<IReadOnlyDictionary<string, ProductPrice>> GetPricesAsync(IReadOnlyCollection<string> lookupKeys, CancellationToken cancellationToken = default);

    Task<Checkout> CreateCheckoutAsync(CheckoutOrder order, CancellationToken cancellationToken = default);

    /// <summary>Null when the provider has no such checkout.</summary>
    Task<Checkout?> GetCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default);

    /// <summary>Closes a payment page that has not been paid, so that it cannot be any more.</summary>
    Task ExpireCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default);

    /// <summary>Null when the provider has no such subscription.</summary>
    Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default);

    /// <summary>Ends a subscription at once. One that has ended, or is not there, is fine.</summary>
    Task CancelSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default);

    /// <summary>The whole payment was paid back, or the buyer's bank has taken it back.</summary>
    Task<bool> IsRefundedAsync(string paymentId, CancellationToken cancellationToken = default);

    /// <summary>Opens a page where the subscriber cancels, changes card or sees receipts. Gives its address.</summary>
    Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken cancellationToken = default);

    /// <summary>Reads a webhook call. Null when its signature is not the provider's.</summary>
    PaymentEvent? ReadEvent(string payload, string? signature);
}

/// <summary>
/// Stripe, through its REST API: one-time payments and subscriptions with Stripe Checkout, and Stripe's customer
/// portal for cancelling. The buyer pays on Stripe's own page; the API never sees a card.
/// </summary>
public sealed class StripePaymentProvider(HttpClient http, IOptions<StoreOptions> options, TimeProvider timeProvider) : IPaymentProvider
{
    /// <summary>How old a webhook call may be. Stripe's own libraries use the same five minutes.</summary>
    private static readonly TimeSpan SignatureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The version of Stripe's API this was written against and tried with. Sent with every request, so that a newer
    /// default on the Stripe account changes nothing here. Webhook events have the version of their endpoint.
    /// </summary>
    public const string ApiVersion = "2026-11-18.endive";

    private StripeOptions Stripe => options.Value.Stripe;

    public string Name => "stripe";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Stripe.SecretKey);

    public async Task<IReadOnlyDictionary<string, ProductPrice>> GetPricesAsync(IReadOnlyCollection<string> lookupKeys, CancellationToken cancellationToken = default)
    {
        var prices = new Dictionary<string, ProductPrice>(StringComparer.Ordinal);
        if (lookupKeys.Count == 0)
        {
            return prices;
        }

        var query = string.Join("&", lookupKeys.Select(key => "lookup_keys[]=" + Uri.EscapeDataString(key)));
        var response = await SendAsync(HttpMethod.Get, $"v1/prices?active=true&limit=100&{query}", null, null, cancellationToken).ConfigureAwait(false);
        foreach (var price in response["data"] as JArray ?? [])
        {
            if (price.Value<string>("lookup_key") is { Length: > 0 } key && price.Value<string>("id") is { } id)
            {
                prices[key] = new ProductPrice(id, price.Value<long?>("unit_amount") ?? 0, price.Value<string>("currency") ?? "", (price["recurring"] as JObject)?.Value<string>("interval"));
            }
        }

        return prices;
    }

    public async Task<Checkout> CreateCheckoutAsync(CheckoutOrder order, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string>
        {
            ["mode"] = order.IsSubscription ? "subscription" : "payment",
            ["line_items[0][price]"] = order.PriceId,
            ["line_items[0][quantity]"] = "1",
            ["success_url"] = order.SuccessUrl,
            ["cancel_url"] = order.CancelUrl,
            ["client_reference_id"] = order.AccountId,
            ["metadata[purchase_id]"] = order.PurchaseId,
            ["metadata[account_id]"] = order.AccountId,
            ["metadata[product_id]"] = order.ProductId,
        };

        // "card" includes Apple Pay and Google Pay, which Stripe shows where the buyer's device has them. Naming it turns
        // off every other method, whatever the account has on; Link is a wallet of its own and is turned off apart.
        form["allowed_payment_method_types[0]"] = "card";
        form["wallet_options[link][display]"] = "never";

        if (order.TermsUrl is not null)
        {
            form["custom_text[submit][message]"] = $"By paying you agree to the [terms of purchase]({order.TermsUrl}).";
        }

        if (order.OncePriceId is not null)
        {
            form["line_items[1][price]"] = order.OncePriceId;
            form["line_items[1][quantity]"] = "1";
        }

        if (order.IsSubscription)
        {
            // On the subscription too: its later events (a renewal, a cancellation) say nothing about the payment page.
            form["subscription_data[metadata][purchase_id]"] = order.PurchaseId;
            form["subscription_data[metadata][account_id]"] = order.AccountId;
        }

        // The purchase id as idempotency key: a request sent twice opens one payment page, not two.
        var response = await SendAsync(HttpMethod.Post, "v1/checkout/sessions", form, order.PurchaseId, cancellationToken).ConfigureAwait(false);
        return ToCheckout(response);
    }

    public async Task<Checkout?> GetCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default)
    {
        try
        {
            return ToCheckout(await SendAsync(HttpMethod.Get, "v1/checkout/sessions/" + Uri.EscapeDataString(checkoutId), null, null, cancellationToken).ConfigureAwait(false));
        }
        catch (PaymentException e) when (e.Data["status"] is 404)
        {
            return null;
        }
    }

    public Task ExpireCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"v1/checkout/sessions/{Uri.EscapeDataString(checkoutId)}/expire", [], null, cancellationToken);

    public async Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        JObject subscription;
        try
        {
            subscription = await SendAsync(HttpMethod.Get, "v1/subscriptions/" + Uri.EscapeDataString(subscriptionId), null, null, cancellationToken).ConfigureAwait(false);
        }
        catch (PaymentException e) when (e.Data["status"] is 404)
        {
            return null;
        }

        // What was paid for is read from the paid invoices, not from the subscription's current period: that one
        // moves on at renewal before the renewal is paid, and forgets the years before it.
        var invoices = await SendAsync(HttpMethod.Get, $"v1/invoices?status=paid&limit=100&subscription={Uri.EscapeDataString(subscriptionId)}", null, null, cancellationToken).ConfigureAwait(false);
        var periods = new List<SubscriptionPeriod>();
        foreach (var line in (invoices["data"] as JArray ?? []).SelectMany(invoice => invoice["lines"]?["data"] as JArray ?? []))
        {
            if (line["period"] is JObject period && period.Value<long?>("start") is { } start && period.Value<long?>("end") is { } end && end > start)
            {
                periods.Add(new SubscriptionPeriod
                {
                    Start = DateTimeOffset.FromUnixTimeSeconds(start).UtcDateTime,
                    End = DateTimeOffset.FromUnixTimeSeconds(end).UtcDateTime,
                });
            }
        }

        var status = subscription.Value<string>("status");
        var running = status is "active" or "trialing" or "past_due" or "incomplete" or "paused";
        return new ProviderSubscription(
            subscription.Value<string>("id") ?? subscriptionId,
            IdOf(subscription["customer"]),
            running,
            PastDue: status is "past_due" or "incomplete" or "paused",
            // Cancelled on the portal is "at period end" or a date, depending on how the account bills.
            Renews: running && subscription.Value<bool?>("cancel_at_period_end") != true && subscription.Value<long?>("cancel_at") is null,
            // The catch-up fee is a line of its own over the same year.
            periods.DistinctBy(p => (p.Start, p.End)).OrderBy(p => p.Start).ToList());
    }

    public async Task CancelSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        var known = await GetSubscriptionAsync(subscriptionId, cancellationToken).ConfigureAwait(false);
        if (known is { Running: true })
        {
            await SendAsync(HttpMethod.Delete, "v1/subscriptions/" + Uri.EscapeDataString(subscriptionId), null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<bool> IsRefundedAsync(string paymentId, CancellationToken cancellationToken = default)
    {
        var payment = await SendAsync(HttpMethod.Get, $"v1/payment_intents/{Uri.EscapeDataString(paymentId)}?expand[]=latest_charge", null, null, cancellationToken).ConfigureAwait(false);
        return payment["latest_charge"] is JObject charge
            && (charge.Value<bool?>("refunded") == true || charge.Value<bool?>("disputed") == true);
    }

    public async Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string> { ["customer"] = customerId, ["return_url"] = returnUrl };
        if (!string.IsNullOrWhiteSpace(Stripe.PortalConfiguration))
        {
            form["configuration"] = Stripe.PortalConfiguration;
        }

        var portal = await SendAsync(HttpMethod.Post, "v1/billing_portal/sessions", form, null, cancellationToken).ConfigureAwait(false);
        return portal.Value<string>("url") ?? throw new PaymentException("Stripe sent a customer portal without an address.");
    }

    public PaymentEvent? ReadEvent(string payload, string? signature)
    {
        if (string.IsNullOrWhiteSpace(Stripe.WebhookSecret) || !IsSignedByStripe(payload, signature, Stripe.WebhookSecret))
        {
            return null;
        }

        var json = JObject.Parse(payload);
        var type = json.Value<string>("type") ?? "";
        if (json["data"]?["object"] is not JObject about)
        {
            return new PaymentEvent(type, null);
        }

        if (type.StartsWith("checkout.session.", StringComparison.Ordinal))
        {
            return new PaymentEvent(type, ToCheckout(about));
        }

        if (type.StartsWith("customer.subscription.", StringComparison.Ordinal))
        {
            return new PaymentEvent(type, null, (about["metadata"] as JObject)?.Value<string>("purchase_id"));
        }

        if (type.StartsWith("invoice.", StringComparison.Ordinal))
        {
            // An invoice carries its subscription's metadata; newer versions of Stripe's API keep it under "parent".
            var details = about["parent"] is JObject parent ? parent["subscription_details"] as JObject : about["subscription_details"] as JObject;
            return new PaymentEvent(type, null, (details?["metadata"] as JObject)?.Value<string>("purchase_id"));
        }

        return new PaymentEvent(type, null);
    }

    /// <summary>"Stripe-Signature: t={unix seconds},v1={hex HMAC-SHA256 of "{t}.{payload}"}", possibly with more than one v1.</summary>
    private bool IsSignedByStripe(string payload, string? header, string secret)
    {
        string? timestamp = null;
        var signatures = new List<string>();
        foreach (var part in (header ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0] == "t")
            {
                timestamp = pair[1];
            }
            else if (pair.Length == 2 && pair[0] == "v1")
            {
                signatures.Add(pair[1]);
            }
        }

        if (timestamp is null || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        var age = timeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (age.Duration() > SignatureTolerance)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return signatures.Any(candidate =>
        {
            try
            {
                return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(candidate), expected);
            }
            catch (FormatException)
            {
                return false;
            }
        });
    }

    private static Checkout ToCheckout(JObject session) => new(
        Id: session.Value<string>("id") ?? throw new PaymentException("Stripe sent a checkout without an id."),
        Url: session.Value<string>("url"),
        PurchaseId: session["metadata"]?.Value<string>("purchase_id"),
        IsPaid: session.Value<string>("payment_status") is "paid" or "no_payment_required",
        IsExpired: session.Value<string>("status") == "expired",
        PaymentId: IdOf(session["payment_intent"]),
        Amount: session.Value<long?>("amount_total") ?? 0,
        Currency: session.Value<string>("currency") ?? "",
        SubscriptionId: IdOf(session["subscription"]));

    /// <summary>Stripe refers to another object by its id, or by the object itself.</summary>
    private static string? IdOf(JToken? reference) => reference switch
    {
        JValue { Type: JTokenType.String } id => id.Value<string>(),
        JObject expanded => expanded.Value<string>("id"),
        _ => null,
    };

    private async Task<JObject> SendAsync(HttpMethod method, string path, Dictionary<string, string>? form, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new PaymentException("Stripe has no secret key (Store:Stripe:SecretKey).");
        }

        using var request = new HttpRequestMessage(method, new Uri(new Uri(Stripe.ApiUrl.TrimEnd('/') + "/"), path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Stripe.SecretKey);
        request.Headers.Add("Stripe-Version", ApiVersion);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (form is not null)
        {
            request.Content = new FormUrlEncodedContent(form);
        }

        string body;
        int status;
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new PaymentException("Could not reach Stripe.", e);
        }

        JObject json;
        try
        {
            json = JObject.Parse(body);
        }
        catch (Newtonsoft.Json.JsonException e)
        {
            throw new PaymentException($"Stripe answered {status} with something that is not JSON.", e);
        }

        if (status is < 200 or >= 300)
        {
            var failure = new PaymentException($"Stripe refused ({status}): {json["error"]?.Value<string>("message") ?? "no reason given"}");
            failure.Data["status"] = status;
            throw failure;
        }

        return json;
    }
}
