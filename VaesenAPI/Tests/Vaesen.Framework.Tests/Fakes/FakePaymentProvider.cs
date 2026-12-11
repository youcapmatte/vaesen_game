using Newtonsoft.Json.Linq;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>
/// A payment provider with every product priced, whose payment pages are paid or expired by the test, and whose
/// subscriptions are renewed, cancelled or left unpaid by it.
/// A webhook call is "signed" when its signature is <see cref="ValidSignature"/>; its payload is
/// {"type": "...", "checkout": "cs_test_1"} or {"type": "...", "subscriptionPurchase": "purchase-..."}.
/// </summary>
public sealed class FakePaymentProvider : IPaymentProvider
{
    public const string ValidSignature = "signed-by-the-provider";

    private readonly Dictionary<string, Checkout> _checkouts = new(StringComparer.Ordinal);

    public string Name => "stripe";

    public bool IsConfigured { get; set; } = true;

    /// <summary>When set, every call fails with it, as when the provider cannot be reached.</summary>
    public PaymentException? Failure { get; set; }

    public Dictionary<string, ProductPrice> Prices { get; } = new(StringComparer.Ordinal)
    {
        ["vaesen"] = new("price_vaesen", 2999, "eur"),
        ["vaesen-yearly"] = new("price_yearly", 5900, "eur", "year"),
        ["vaesen-catch-up"] = new("price_catch_up", 1000, "eur"),
        ["vaesen-dance-of-dreams"] = new("price_dance", 999, "eur"),
        ["vaesen-thursday-wolf"] = new("price_wolf", 999, "eur"),
    };

    public List<CheckoutOrder> Orders { get; } = [];

    /// <summary>By id: "sub_" and the id of the payment page it was bought on.</summary>
    public Dictionary<string, ProviderSubscription> Subscriptions { get; } = new(StringComparer.Ordinal);

    public List<(string CustomerId, string ReturnUrl)> Portals { get; } = [];

    public Task<IReadOnlyDictionary<string, ProductPrice>> GetPricesAsync(IReadOnlyCollection<string> lookupKeys, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult<IReadOnlyDictionary<string, ProductPrice>>(
            Prices.Where(p => lookupKeys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }

    public Task<Checkout> CreateCheckoutAsync(CheckoutOrder order, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        Orders.Add(order);
        var id = $"cs_test_{Orders.Count}";
        var price = Prices.Values.First(p => p.PriceId == order.PriceId);
        var once = Prices.Values.FirstOrDefault(p => p.PriceId == order.OncePriceId)?.Amount ?? 0;
        var checkout = new Checkout(id, $"https://pay.test/{id}", order.PurchaseId, IsPaid: false, IsExpired: false, PaymentId: null, price.Amount + once, price.Currency);
        _checkouts[id] = checkout;
        return Task.FromResult(checkout);
    }

    public Task<Checkout?> GetCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(_checkouts.GetValueOrDefault(checkoutId));
    }

    public Task ExpireCheckoutAsync(string checkoutId, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        Expire(checkoutId);
        return Task.CompletedTask;
    }

    public Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(Subscriptions.GetValueOrDefault(subscriptionId));
    }

    public Task CancelSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        if (Subscriptions.TryGetValue(subscriptionId, out var subscription))
        {
            Subscriptions[subscriptionId] = subscription with { Running = false, Renews = false };
        }

        return Task.CompletedTask;
    }

    /// <summary>Payments ("pi_...") the buyer got back.</summary>
    public HashSet<string> Refunded { get; } = [];

    public Task<bool> IsRefundedAsync(string paymentId, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(Refunded.Contains(paymentId));
    }

    public Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        Portals.Add((customerId, returnUrl));
        return Task.FromResult("https://portal.test/" + customerId);
    }

    public PaymentEvent? ReadEvent(string payload, string? signature)
    {
        if (signature != ValidSignature)
        {
            return null;
        }

        var json = JObject.Parse(payload);
        return new PaymentEvent(json.Value<string>("type") ?? "", json.Value<string>("checkout") is { } id ? _checkouts.GetValueOrDefault(id) : null, json.Value<string>("subscriptionPurchase"));
    }

    /// <summary>The buyer pays for a subscription on the page: it runs, and its first year is paid.</summary>
    public string Subscribe(string checkoutId, DateTimeOffset now)
    {
        var id = "sub_" + checkoutId;
        _checkouts[checkoutId] = _checkouts[checkoutId] with { IsPaid = true, SubscriptionId = id };
        Subscriptions[id] = new ProviderSubscription(id, "cus_1", Running: true, PastDue: false, Renews: true,
            [new SubscriptionPeriod { Start = now.UtcDateTime, End = now.UtcDateTime.AddYears(1) }]);
        return id;
    }

    /// <summary>The next year is paid for.</summary>
    public void Renew(string subscriptionId)
    {
        var subscription = Subscriptions[subscriptionId];
        var start = subscription.PaidPeriods[^1].End;
        Subscriptions[subscriptionId] = subscription with
        {
            PastDue = false,
            PaidPeriods = [.. subscription.PaidPeriods, new SubscriptionPeriod { Start = start, End = start.AddYears(1) }],
        };
    }

    /// <summary>The buyer pays on the page.</summary>
    public void Pay(string checkoutId) =>
        _checkouts[checkoutId] = _checkouts[checkoutId] with { IsPaid = true, PaymentId = "pi_" + checkoutId };

    /// <summary>The page times out unpaid.</summary>
    public void Expire(string checkoutId) =>
        _checkouts[checkoutId] = _checkouts[checkoutId] with { IsExpired = true, Url = null };

    public string LastCheckoutId => $"cs_test_{Orders.Count}";

    private void ThrowIfFailing()
    {
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}
