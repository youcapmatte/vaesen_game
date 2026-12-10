using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Middleware;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

public class StoreTests
{
    private const string Store = "/api/store";
    private const string Game = "vaesen";
    private const string Wolf = "vaesen-thursday-wolf";
    private const string WolfMystery = "mystery-fab4b607-d275-460c-bb12-215de2037fae";
    private const string Player = "auth0|buyer-1";

    private static async Task<StoreView> GetStoreAsync(HttpClient client) =>
        (await (await client.GetAsync(Store)).ReadResultAsync<StoreView>()).Result!;

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string productId) =>
        client.PostAsJsonAsync($"{Store}/checkout", new { productId, acceptedTerms = "draft-2" });

    private static async Task<PurchaseView> ConfirmAsync(HttpClient client, string purchaseId) =>
        (await (await client.PostAsync($"{Store}/purchases/{purchaseId}/confirm", null)).ReadResultAsync<PurchaseView>()).Result!;

    /// <summary>Opens a payment page for the product, pays on it, and has the launcher ask about it.</summary>
    private static async Task<PurchaseView> BuyAsync(VaesenApiFactory factory, HttpClient client, string productId)
    {
        var checkout = (await (await CheckoutAsync(client, productId)).ReadResultAsync<CheckoutView>()).Result!;
        factory.Payments.Pay(factory.Payments.LastCheckoutId);
        return await ConfirmAsync(client, checkout.PurchaseId);
    }

    [Fact]
    public async Task Store_ListsEveryProductWithItsPrice_AndNothingOwned_ForSomeoneNew()
    {
        await using var factory = new VaesenApiFactory();

        var store = await GetStoreAsync(factory.CreatePlayerClient(Player));

        Assert.True(store.Open);
        Assert.Equal([Game, "vaesen-yearly", "vaesen-dance-of-dreams", Wolf], store.Products.Where(p => p.GameId == Game).Select(p => p.Id));
        Assert.All(store.Products, p => Assert.False(p.Owned));
        Assert.Equal((2999L, "eur"), (store.Products[0].Amount, store.Products[0].Currency));
        Assert.Equal((999L, "eur"), (store.Products[3].Amount, store.Products[3].Currency));
        Assert.Equal(StoreProductKind.Mystery, store.Products[3].Kind);
        Assert.Equal([Game], store.Products[3].Requires);
    }

    [Fact]
    public async Task AGameThatIsComing_IsShownWithItsPrice_AndCannotBeBought()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);

        var coming = (await GetStoreAsync(client)).Products.Where(p => p.GameId == "valhalla").ToList();

        Assert.Equal((StoreProductKind.Game, 2900L, "eur"), (coming[0].Kind, coming[0].Amount, coming[0].Currency));
        Assert.Equal(5, coming.Count(p => p.Kind == StoreProductKind.Adventure));
        Assert.All(coming, p => Assert.True(p.ComingSoon && !p.Owned));

        foreach (var product in coming)
        {
            Assert.Equal("not_out_yet", (await (await CheckoutAsync(client, product.Id)).ReadResultAsync<CheckoutView>()).ErrorCode);
        }

        Assert.Empty(factory.Payments.Orders);
    }

    [Fact]
    public async Task Store_NeedsSomeoneSignedIn()
    {
        await using var factory = new VaesenApiFactory();

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Store)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CheckoutAsync(factory.CreateClient(), Game)).StatusCode);
    }

    [Fact]
    public async Task Buying_GivesAnAccount_APaymentPage_AndOncePaid_APurchaseOnThatAccount()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);

        var response = await CheckoutAsync(client, Game);
        var checkout = (await response.ReadResultAsync<CheckoutView>()).Result!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://pay.test/cs_test_1", checkout.Url);
        var order = Assert.Single(factory.Payments.Orders);
        Assert.Equal(("price_vaesen", Game, checkout.PurchaseId), (order.PriceId, order.ProductId, order.PurchaseId));
        Assert.Equal("http://localhost/api/store/checkout/return?result=paid", order.SuccessUrl);
        Assert.Equal("http://localhost/api/store/terms/draft-2", order.TermsUrl);

        // The person now has an account, tied to their sign-in.
        var account = (await (await factory.CreateClient().GetAsync($"/api/accounts/by-auth0/{Uri.EscapeDataString(Player)}")).ReadResultAsync<Account>()).Result!;
        Assert.Equal(order.AccountId, account.Id);

        // Not paid yet: nothing is owned.
        Assert.Equal(PurchaseStatus.Pending, (await ConfirmAsync(client, checkout.PurchaseId)).Status);
        Assert.False((await GetStoreAsync(client)).Products[0].Owned);
        Assert.Empty((await (await client.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!);

        factory.Payments.Pay("cs_test_1");
        var paid = await ConfirmAsync(client, checkout.PurchaseId);

        Assert.Equal(PurchaseStatus.Paid, paid.Status);
        Assert.Equal((account.Id, Game, "Vaesen", 2999L, "eur", "stripe", "pi_cs_test_1"),
            (paid.AccountId, paid.ProductId, paid.ProductName, paid.Amount, paid.Currency, paid.Provider, paid.PaymentId));
        Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime, paid.PaidAt);
        Assert.True((await GetStoreAsync(client)).Products[0].Owned);

        var mine = (await (await client.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!;
        Assert.Equal([paid.Id], mine.Select(p => p.Id));
        var backOffice = (await (await factory.CreateClient().GetAsync($"/api/accounts/{account.Id}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!;
        Assert.Equal([paid.Id], backOffice.Select(p => p.Id));

        // Someone else owns nothing, and cannot ask about this purchase.
        var other = factory.CreatePlayerClient("auth0|someone-else");
        Assert.False((await GetStoreAsync(other)).Products[0].Owned);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{Store}/purchases/{paid.Id}/confirm", null)).StatusCode);
    }

    [Fact]
    public async Task TheTerms_AreThereToRead_WithoutSigningIn()
    {
        await using var factory = new VaesenApiFactory();

        var terms = (await (await factory.CreateClient().GetAsync($"{Store}/terms")).ReadResultAsync<StoreTermsView>()).Result!;

        Assert.Equal("draft-2", terms.Version);
        Assert.Contains("Yearly subscription", terms.Text);

        var page = await factory.CreateClient().GetAsync($"{Store}/terms/draft-2");
        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
        Assert.Contains("Yearly subscription", await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync($"{Store}/terms/no-such-version")).StatusCode);
        // An earlier version stays readable: purchases point to it.
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync($"{Store}/terms/draft-1")).StatusCode);
    }

    [Theory]
    [InlineData(null, "Accept the terms of purchase first.")]
    [InlineData("an-older-version", "The terms of purchase have changed. Read and accept the new ones.")]
    public async Task WithoutTheTermsInForce_NoPaymentPageIsOpened(string? acceptedTerms, string message)
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);

        var refused = await client.PostAsJsonAsync($"{Store}/checkout", new { productId = Game, acceptedTerms });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var said = await refused.ReadResultAsync<CheckoutView>();
        Assert.Equal((StoreService.TermsRequired, message), (said.ErrorCode, said.ErrorMessage));
        Assert.Empty(factory.Payments.Orders);
    }

    [Fact]
    public async Task WhatWasAccepted_AndWhen_IsStoredWithThePurchase()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        var checkout = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;
        var first = await ConfirmAsync(client, checkout.PurchaseId);
        Assert.Equal(("draft-2", (DateTime?)factory.Clock.GetUtcNow().UtcDateTime), (first.TermsVersion, first.TermsAcceptedAt));

        // Accepted again for the page that is still open: the purchase is made under the latest.
        factory.Clock.Advance(TimeSpan.FromMinutes(10));
        var accepted = factory.Clock.GetUtcNow().UtcDateTime;
        await CheckoutAsync(client, Game);
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        factory.Payments.Pay("cs_test_1");

        var paid = await ConfirmAsync(client, checkout.PurchaseId);

        Assert.Equal(PurchaseStatus.Paid, paid.Status);
        Assert.Equal(("draft-2", (DateTime?)accepted), (paid.TermsVersion, paid.TermsAcceptedAt));
        var backOffice = (await (await factory.CreateClient().GetAsync($"/api/accounts/{paid.AccountId}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!;
        Assert.Equal((DateTime?)accepted, Assert.Single(backOffice).TermsAcceptedAt);
    }

    [Fact]
    public async Task Buying_UsesTheAccountThePersonAlreadyHas()
    {
        await using var factory = new VaesenApiFactory();
        var existing = (await (await factory.CreateClient().PostAsJsonAsync("/api/accounts", new { username = "Ingrid", auth0UserId = Player })).ReadResultAsync<Account>()).Result!;

        var paid = await BuyAsync(factory, factory.CreatePlayerClient(Player), Game);

        Assert.Equal(existing.Id, paid.AccountId);
    }

    [Fact]
    public async Task AskingAgain_WhileThePageIsOpen_GivesTheSamePage_AndOncePaid_IsRefused()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        var first = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;

        var second = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;

        Assert.Equal((first.PurchaseId, first.Url), (second.PurchaseId, second.Url));
        Assert.Single(factory.Payments.Orders);

        // Paid, but the launcher never asked: asking to buy again finds the payment instead of taking a second one.
        factory.Payments.Pay("cs_test_1");
        var again = await CheckoutAsync(client, Game);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(StoreService.AlreadyOwned, (await again.ReadResultAsync<CheckoutView>()).ErrorCode);
        Assert.Single(factory.Payments.Orders);
        Assert.True((await GetStoreAsync(client)).Products[0].Owned);
    }

    [Fact]
    public async Task APageThatTimedOut_IsExpired_AndBuyingOpensANewOne()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        var first = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;
        factory.Payments.Expire("cs_test_1");

        Assert.Equal(PurchaseStatus.Expired, (await ConfirmAsync(client, first.PurchaseId)).Status);
        var second = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;

        Assert.NotEqual(first.PurchaseId, second.PurchaseId);
        Assert.Equal("https://pay.test/cs_test_2", second.Url);
    }

    [Fact]
    public async Task AMystery_NeedsTheGame_AndOnceBought_IsOnTheAccountWhereTheGameLooks()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);

        var refused = await CheckoutAsync(client, Wolf);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(StoreService.ProductRequired, (await refused.ReadResultAsync<CheckoutView>()).ErrorCode);
        Assert.Empty(factory.Payments.Orders);

        var game = await BuyAsync(factory, client, Game);
        var wolf = await BuyAsync(factory, client, Wolf);

        Assert.Equal(PurchaseStatus.Paid, wolf.Status);
        Assert.Equal(999, wolf.Amount);
        var account = (await (await factory.CreateClient().GetAsync($"/api/accounts/{game.AccountId}")).ReadResultAsync<Account>()).Result!;
        Assert.Equal([WolfMystery], account.OwnedMysteryIds);
        var store = await GetStoreAsync(client);
        Assert.Equal([true, false, false, true], store.Products.Where(p => p.GameId == Game).Select(p => p.Owned));
    }

    [Fact]
    public async Task TheWebhook_RecordsAPayment_Once_AndOnlyWhenSigned()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        var checkout = (await (await CheckoutAsync(client, Game)).ReadResultAsync<CheckoutView>()).Result!;
        factory.Payments.Pay("cs_test_1");
        var anyone = factory.CreateClient();

        HttpRequestMessage Event(string? signature)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{Store}/stripe/webhook")
            {
                Content = new StringContent("""{"type":"checkout.session.completed","checkout":"cs_test_1"}"""),
            };
            if (signature is not null)
            {
                request.Headers.Add("Stripe-Signature", signature);
            }

            return request;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await anyone.SendAsync(Event(null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anyone.SendAsync(Event("forged"))).StatusCode);
        Assert.False((await GetStoreAsync(client)).Products[0].Owned);

        Assert.Equal(HttpStatusCode.OK, (await anyone.SendAsync(Event(FakePaymentProvider.ValidSignature))).StatusCode);
        Assert.True((await GetStoreAsync(client)).Products[0].Owned);

        // Stripe sends an event again when it is unsure it arrived, and the launcher asks too: still one purchase.
        factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(HttpStatusCode.OK, (await anyone.SendAsync(Event(FakePaymentProvider.ValidSignature))).StatusCode);
        var confirmed = await ConfirmAsync(client, checkout.PurchaseId);
        Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(1), confirmed.PaidAt);
        Assert.Single((await (await client.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!);

        // An event about something the store never opened is acknowledged and changes nothing.
        var unknown = new HttpRequestMessage(HttpMethod.Post, $"{Store}/stripe/webhook") { Content = new StringContent("""{"type":"charge.succeeded"}""") };
        unknown.Headers.Add("Stripe-Signature", FakePaymentProvider.ValidSignature);
        Assert.Equal(HttpStatusCode.OK, (await anyone.SendAsync(unknown)).StatusCode);
    }

    [Fact]
    public async Task WithoutAPaymentProvider_TheStoreIsClosed()
    {
        await using var factory = new VaesenApiFactory();
        factory.Payments.IsConfigured = false;
        var client = factory.CreatePlayerClient(Player);

        var store = await GetStoreAsync(client);
        var refused = await CheckoutAsync(client, Game);

        Assert.False(store.Open);
        Assert.Equal(4, store.Products.Count(p => p.GameId == Game));
        Assert.All(store.Products.Where(p => p.GameId == Game), p => Assert.Null(p.Amount));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(StoreService.StoreClosed, (await refused.ReadResultAsync<CheckoutView>()).ErrorCode);
    }

    [Fact]
    public async Task WhenThePaymentProviderCannotBeReached_NothingIsRecorded()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        factory.Payments.Failure = new PaymentException("Could not reach Stripe.");

        var store = await GetStoreAsync(client);
        var refused = await CheckoutAsync(client, Game);

        Assert.False(store.Open);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(StoreService.PaymentFailed, (await refused.ReadResultAsync<CheckoutView>()).ErrorCode);
        factory.Payments.Failure = null;
        Assert.Empty((await (await client.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!);
    }

    [Theory]
    [InlineData("no-such-product", HttpStatusCode.NotFound)]
    [InlineData(null, HttpStatusCode.NotFound)]
    public async Task BuyingSomethingTheStoreDoesNotSell_IsNotFound(string? productId, HttpStatusCode expected)
    {
        await using var factory = new VaesenApiFactory();

        var response = await factory.CreatePlayerClient(Player).PostAsJsonAsync($"{Store}/checkout", new { productId });

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task WithAnAccessKeySet_TheStoreIsOpenToSignedInPeopleWithoutIt_AndTheBackOfficeIsNot()
    {
        await using var factory = new VaesenApiFactory();
        var keyed = factory.WithWebHostBuilder(builder => builder.UseSetting("Access:Key", "test-access-key"));
        var client = keyed.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, Player);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Store)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await keyed.CreateClient().GetAsync(Store)).StatusCode);

        var page = await keyed.CreateClient().GetAsync($"{Store}/checkout/return?result=paid");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
        Assert.Contains("go back to the Norse Games launcher", await page.Content.ReadAsStringAsync());

        var backOffice = await client.GetAsync("/api/accounts/account-00000000-0000-0000-0000-000000000000/purchases");
        Assert.Equal(HttpStatusCode.Unauthorized, backOffice.StatusCode);
        Assert.Equal(AccessKeyMiddleware.ErrorCode, (await backOffice.ReadResultAsync<object>()).ErrorCode);
    }
}
