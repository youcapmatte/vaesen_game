using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

/// <summary>The Stripe client against a stand-in for Stripe's REST API: what it sends, and what it makes of the answers.</summary>
public class StripePaymentProviderTests
{
    private const string Secret = "whsec_test_secret";

    private sealed class StubStripe : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Authorization, string? IdempotencyKey, string Body)> Requests { get; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string Answer { get; set; } = "{}";

        /// <summary>Answers for addresses that contain the key, instead of <see cref="Answer"/>.</summary>
        public Dictionary<string, string> Answers { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(StripePaymentProvider.ApiVersion, request.Headers.GetValues("Stripe-Version").Single());
            Requests.Add((
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null,
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(Status) { Content = new StringContent(Answers.FirstOrDefault(a => request.RequestUri!.ToString().Contains(a.Key, StringComparison.Ordinal)).Value ?? Answer) };
        }
    }

    private static (StripePaymentProvider Provider, StubStripe Stripe, TestClock Clock) Create(string? secretKey = "sk_test_123")
    {
        var stripe = new StubStripe();
        var clock = new TestClock();
        var options = Options.Create(new StoreOptions { Stripe = new StripeOptions { SecretKey = secretKey, WebhookSecret = Secret } });
        return (new StripePaymentProvider(new HttpClient(stripe), options, clock), stripe, clock);
    }

    private static string Sign(string payload, DateTimeOffset at, string secret = Secret)
    {
        var t = at.ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexStringLower(hash)}";
    }

    [Fact]
    public async Task Prices_AreAskedForByLookupKey()
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = """
            {"object":"list","data":[
              {"id":"price_1","lookup_key":"vaesen","unit_amount":2999,"currency":"eur"},
              {"id":"price_2","lookup_key":"vaesen-thursday-wolf","unit_amount":999,"currency":"eur"},
              {"id":"price_3","lookup_key":null,"unit_amount":100,"currency":"eur"}]}
            """;

        var prices = await provider.GetPricesAsync(["vaesen", "vaesen-thursday-wolf", "not-there"]);

        var request = Assert.Single(stripe.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.stripe.com/v1/prices?active=true&limit=100&lookup_keys[]=vaesen&lookup_keys[]=vaesen-thursday-wolf&lookup_keys[]=not-there", request.Url);
        Assert.Equal("Bearer sk_test_123", request.Authorization);
        Assert.Equal(new ProductPrice("price_1", 2999, "eur"), prices["vaesen"]);
        Assert.Equal(new ProductPrice("price_2", 999, "eur"), prices["vaesen-thursday-wolf"]);
        Assert.Equal(2, prices.Count);
    }

    [Theory]
    [InlineData("""{"id":"pi_1","latest_charge":{"refunded":true,"disputed":false}}""", true)]
    [InlineData("""{"id":"pi_1","latest_charge":{"refunded":false,"disputed":true}}""", true)]
    [InlineData("""{"id":"pi_1","latest_charge":{"refunded":false,"disputed":false,"amount_refunded":100}}""", false)]
    [InlineData("""{"id":"pi_1","latest_charge":null}""", false)]
    public async Task APayment_IsRefunded_WhenAllOfItWas(string answer, bool expected)
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = answer;

        Assert.Equal(expected, await provider.IsRefundedAsync("pi_1"));

        Assert.Equal("https://api.stripe.com/v1/payment_intents/pi_1?expand[]=latest_charge", Assert.Single(stripe.Requests).Url);
    }

    [Fact]
    public async Task ASubscription_IsEndedAtOnce_AndOneThatHasEndedIsLeft()
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = """{"id":"sub_1","status":"active","customer":"cus_1","items":{"data":[]}}""";
        stripe.Answers["invoices"] = """{"data":[]}""";
        await provider.CancelSubscriptionAsync("sub_1");
        Assert.Equal((HttpMethod.Delete, "https://api.stripe.com/v1/subscriptions/sub_1"), (stripe.Requests[^1].Method, stripe.Requests[^1].Url));

        stripe.Requests.Clear();
        stripe.Answer = """{"id":"sub_1","status":"canceled","customer":"cus_1","items":{"data":[]}}""";
        await provider.CancelSubscriptionAsync("sub_1");
        Assert.DoesNotContain(stripe.Requests, r => r.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task ACheckout_IsAOneTimePaymentForOneProduct_ThatNamesThePurchase()
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = """
            {"id":"cs_test_a1","url":"https://checkout.stripe.com/c/pay/cs_test_a1","status":"open","payment_status":"unpaid",
             "payment_intent":null,"amount_total":2999,"currency":"eur","metadata":{"purchase_id":"purchase-1"}}
            """;

        var checkout = await provider.CreateCheckoutAsync(new CheckoutOrder(
            "purchase-1", "account-1", "vaesen", "price_1", "https://api.example/return?result=paid", "https://api.example/return?result=cancelled", TermsUrl: "https://api.example/terms/1"));

        var request = Assert.Single(stripe.Requests);
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions", "purchase-1"), (request.Method, request.Url, request.IdempotencyKey));
        var form = request.Body.Split('&').Select(pair => pair.Split('=')).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));
        Assert.Equal("payment", form["mode"]);
        Assert.Equal(("card", "never"), (form["allowed_payment_method_types[0]"], form["wallet_options[link][display]"]));
        Assert.False(form.ContainsKey("allowed_payment_method_types[1]"));
        Assert.Equal("By paying you agree to the [terms of purchase](https://api.example/terms/1).", form["custom_text[submit][message]"].Replace('+', ' '));
        Assert.Equal("price_1", form["line_items[0][price]"]);
        Assert.Equal("1", form["line_items[0][quantity]"]);
        Assert.Equal("https://api.example/return?result=paid", form["success_url"]);
        Assert.Equal("https://api.example/return?result=cancelled", form["cancel_url"]);
        Assert.Equal("account-1", form["client_reference_id"]);
        Assert.Equal(("purchase-1", "account-1", "vaesen"), (form["metadata[purchase_id]"], form["metadata[account_id]"], form["metadata[product_id]"]));
        Assert.Equal(new Checkout("cs_test_a1", "https://checkout.stripe.com/c/pay/cs_test_a1", "purchase-1", false, false, null, 2999, "eur"), checkout);
    }

    [Fact]
    public async Task ACheckoutThatWasPaid_OrTimedOut_IsReadAsSuch_AndOneStripeDoesNotKnowIsNull()
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = """{"id":"cs_1","url":null,"status":"complete","payment_status":"paid","payment_intent":"pi_9","amount_total":999,"currency":"eur","metadata":{"purchase_id":"purchase-2"}}""";
        var paid = await provider.GetCheckoutAsync("cs_1");
        stripe.Answer = """{"id":"cs_2","url":null,"status":"expired","payment_status":"unpaid","payment_intent":null,"amount_total":999,"currency":"eur","metadata":{}}""";
        var expired = await provider.GetCheckoutAsync("cs_2");
        stripe.Status = HttpStatusCode.NotFound;
        stripe.Answer = """{"error":{"message":"No such checkout.session: cs_3"}}""";
        var unknown = await provider.GetCheckoutAsync("cs_3");

        Assert.Equal("https://api.stripe.com/v1/checkout/sessions/cs_1", stripe.Requests[0].Url);
        Assert.Equal(new Checkout("cs_1", null, "purchase-2", true, false, "pi_9", 999, "eur"), paid);
        Assert.True(expired is { IsExpired: true, IsPaid: false, PurchaseId: null });
        Assert.Null(unknown);
    }

    [Fact]
    public async Task ASubscription_IsACheckoutOfItsOwnKind_ThatNamesThePurchaseForItsLaterEvents()
    {
        var (provider, stripe, _) = Create();
        stripe.Answers["/v1/prices"] = """{"data":[{"id":"price_y","lookup_key":"vaesen-yearly","unit_amount":5900,"currency":"eur","recurring":{"interval":"year"}}]}""";
        stripe.Answer = """
            {"id":"cs_1","url":null,"status":"complete","payment_status":"paid","payment_intent":null,"subscription":"sub_1",
             "amount_total":5900,"currency":"eur","metadata":{"purchase_id":"purchase-1"}}
            """;

        Assert.Equal(new ProductPrice("price_y", 5900, "eur", "year"), (await provider.GetPricesAsync(["vaesen-yearly"]))["vaesen-yearly"]);
        var checkout = await provider.CreateCheckoutAsync(new CheckoutOrder("purchase-1", "account-1", "vaesen-yearly", "price_y", "https://a/ok", "https://a/no", IsSubscription: true, OncePriceId: "price_once"));

        var form = Form(stripe.Requests[1].Body);
        Assert.Equal(("subscription", "purchase-1", "account-1"), (form["mode"], form["subscription_data[metadata][purchase_id]"], form["subscription_data[metadata][account_id]"]));
        Assert.Equal(("price_y", "price_once", "1"), (form["line_items[0][price]"], form["line_items[1][price]"], form["line_items[1][quantity]"]));
        Assert.True(checkout is { IsPaid: true, SubscriptionId: "sub_1", PaymentId: null });

        await provider.ExpireCheckoutAsync("cs_1");
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions/cs_1/expire"), (stripe.Requests[^1].Method, stripe.Requests[^1].Url));
    }

    [Theory]
    [InlineData("active", "false", "null", true, false, true)]
    [InlineData("active", "true", "null", true, false, false)]
    [InlineData("active", "false", "1830000000", true, false, false)]
    [InlineData("past_due", "false", "null", true, true, true)]
    [InlineData("canceled", "false", "null", false, false, false)]
    [InlineData("unpaid", "false", "null", false, false, false)]
    public async Task HowASubscriptionStands_ComesFromItsStatus_AndWhatIsPaidFromItsPaidInvoices(
        string status, string atPeriodEnd, string cancelAt, bool running, bool pastDue, bool renews)
    {
        var (provider, stripe, _) = Create();
        stripe.Answers["/v1/invoices"] = """
            {"data":[
              {"id":"in_2","lines":{"data":[{"period":{"start":1831536000,"end":1863158400}}]}},
              {"id":"in_1","lines":{"data":[{"period":{"start":1800000000,"end":1831536000}},{"period":{"start":1800000000,"end":1831536000}}]}}]}
            """;
        stripe.Answers["/v1/subscriptions"] = $$"""{"id":"sub_1","customer":"cus_9","status":"{{status}}","cancel_at_period_end":{{atPeriodEnd}},"cancel_at":{{cancelAt}}}""";

        var subscription = (await provider.GetSubscriptionAsync("sub_1"))!;

        Assert.Equal(["https://api.stripe.com/v1/subscriptions/sub_1", "https://api.stripe.com/v1/invoices?status=paid&limit=100&subscription=sub_1"], stripe.Requests.Select(r => r.Url));
        Assert.Equal(("sub_1", "cus_9", running, pastDue, renews), (subscription.Id, subscription.CustomerId, subscription.Running, subscription.PastDue, subscription.Renews));
        Assert.Equal([1800000000L, 1831536000L], subscription.PaidPeriods.Select(p => new DateTimeOffset(p.Start).ToUnixTimeSeconds()));
        Assert.Equal(1863158400L, new DateTimeOffset(subscription.PaidPeriods[1].End).ToUnixTimeSeconds());
    }

    [Fact]
    public async Task TheCustomerPortal_IsOpenedForTheCustomer()
    {
        var (provider, stripe, _) = Create();
        stripe.Answer = """{"id":"bps_1","url":"https://billing.stripe.com/p/session/test_1"}""";

        Assert.Equal("https://billing.stripe.com/p/session/test_1", await provider.CreatePortalAsync("cus_9", "https://api.example/back"));

        var form = Form(stripe.Requests[0].Body);
        Assert.Equal("https://api.stripe.com/v1/billing_portal/sessions", stripe.Requests[0].Url);
        Assert.Equal(("cus_9", "https://api.example/back", false), (form["customer"], form["return_url"], form.ContainsKey("configuration")));
    }

    [Theory]
    [InlineData("""{"type":"customer.subscription.updated","data":{"object":{"id":"sub_1","metadata":{"purchase_id":"purchase-1"}}}}""", "purchase-1")]
    [InlineData("""{"type":"invoice.paid","data":{"object":{"id":"in_1","parent":{"subscription_details":{"metadata":{"purchase_id":"purchase-1"}}}}}}""", "purchase-1")]
    [InlineData("""{"type":"invoice.paid","data":{"object":{"id":"in_1","subscription_details":{"metadata":{"purchase_id":"purchase-1"}}}}}""", "purchase-1")]
    [InlineData("""{"type":"invoice.paid","data":{"object":{"id":"in_1","parent":null}}}""", null)]
    public void AnEventAboutASubscription_NamesItsPurchase(string payload, string? purchaseId)
    {
        var (provider, _, clock) = Create();

        var read = provider.ReadEvent(payload, Sign(payload, clock.GetUtcNow()))!;

        Assert.Null(read.Checkout);
        Assert.Equal(purchaseId, read.SubscriptionPurchaseId);
    }

    private static Dictionary<string, string> Form(string body) =>
        body.Split('&').Select(pair => pair.Split('=')).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));

    [Fact]
    public async Task ARefusalFromStripe_OrNoKey_IsAPaymentException()
    {
        var (provider, stripe, _) = Create();
        stripe.Status = HttpStatusCode.Unauthorized;
        stripe.Answer = """{"error":{"message":"Invalid API Key provided"}}""";

        var refused = await Assert.ThrowsAsync<PaymentException>(() => provider.GetPricesAsync(["vaesen"]));
        Assert.Contains("Invalid API Key provided", refused.Message);

        var (keyless, untouched, _) = Create(secretKey: "");
        Assert.False(keyless.IsConfigured);
        await Assert.ThrowsAsync<PaymentException>(() => keyless.GetPricesAsync(["vaesen"]));
        Assert.Empty(untouched.Requests);
    }

    [Fact]
    public void AnEvent_IsReadOnlyWithStripesSignature_OverTheBodyAsSent_AndNotLongAfter()
    {
        var (provider, _, clock) = Create();
        const string Payload = """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_1","status":"complete","payment_status":"paid","payment_intent":"pi_9","amount_total":2999,"currency":"eur","metadata":{"purchase_id":"purchase-1"}}}}""";
        var now = clock.GetUtcNow();

        var read = provider.ReadEvent(Payload, Sign(Payload, now));

        Assert.Equal("checkout.session.completed", read!.Type);
        Assert.Equal(new Checkout("cs_1", null, "purchase-1", true, false, "pi_9", 2999, "eur"), read.Checkout);

        // Two signatures while a secret is being rolled: one good one is enough.
        Assert.NotNull(provider.ReadEvent(Payload, Sign(Payload, now, "whsec_old") + "," + Sign(Payload, now).Split(',')[1]));

        Assert.Null(provider.ReadEvent(Payload, null));
        Assert.Null(provider.ReadEvent(Payload, "t=abc,v1=zz"));
        Assert.Null(provider.ReadEvent(Payload, Sign(Payload, now, "whsec_someone_else")));
        Assert.Null(provider.ReadEvent(Payload.Replace("purchase-1", "purchase-2"), Sign(Payload, now)));
        Assert.Null(provider.ReadEvent(Payload, Sign(Payload, now - TimeSpan.FromMinutes(6))));

        // An event the store has no use for is still Stripe's, with no checkout in it.
        const string Other = """{"id":"evt_2","type":"charge.succeeded","data":{"object":{"id":"ch_1"}}}""";
        Assert.True(provider.ReadEvent(Other, Sign(Other, now)) is { Type: "charge.succeeded", Checkout: null });
    }
}
