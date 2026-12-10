using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

/// <summary>The yearly subscription, what it gives, and mysteries that need other mysteries.</summary>
public class SubscriptionTests
{
    private const string Store = "/api/store";
    private const string Game = "vaesen";
    private const string Yearly = "vaesen-yearly";
    private const string Wolf = "vaesen-thursday-wolf";
    private const string Player = "auth0|subscriber-1";

    private static List<StoreProduct> Products(VaesenApiFactory factory) =>
        factory.Services.GetRequiredService<IOptions<StoreOptions>>().Value.Products;

    /// <summary>Puts a mystery in the store that is released this many days from now.</summary>
    private static StoreProduct AddMystery(VaesenApiFactory factory, string name, double? releasedInDays, params string[] requires)
    {
        var product = new StoreProduct
        {
            Id = "vaesen-" + name.ToLowerInvariant(),
            Name = name,
            Kind = StoreProductKind.Mystery,
            GameId = "vaesen",
            MysteryId = $"mystery-{Guid.NewGuid():D}",
            PriceLookupKey = "vaesen-" + name.ToLowerInvariant(),
            Requires = [Game, .. requires],
            ReleasedAt = releasedInDays is { } days ? factory.Clock.GetUtcNow().AddDays(days) : null,
        };
        Products(factory).Add(product);
        factory.Payments.Prices[product.PriceLookupKey] = new ProductPrice("price_" + product.Id, 999, "eur");
        return product;
    }

    private static async Task<StoreView> GetStoreAsync(HttpClient client) =>
        (await (await client.GetAsync(Store)).ReadResultAsync<StoreView>()).Result!;

    private static async Task<StoreProductView?> FindAsync(HttpClient client, string productId) =>
        (await GetStoreAsync(client)).Products.FirstOrDefault(p => p.Id == productId);

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string productId) =>
        client.PostAsJsonAsync($"{Store}/checkout", new { productId, acceptedTerms = "draft-2" });

    private static async Task<PurchaseView> ConfirmAsync(HttpClient client, string purchaseId) =>
        (await (await client.PostAsync($"{Store}/purchases/{purchaseId}/confirm", null)).ReadResultAsync<PurchaseView>()).Result!;

    private static async Task<PurchaseView> BuyAsync(VaesenApiFactory factory, HttpClient client, string productId)
    {
        var checkout = (await (await CheckoutAsync(client, productId)).ReadResultAsync<CheckoutView>()).Result!;
        factory.Payments.Pay(factory.Payments.LastCheckoutId);
        return await ConfirmAsync(client, checkout.PurchaseId);
    }

    /// <summary>Pays for the subscription and has the launcher ask about it. Gives the purchase and the provider's id.</summary>
    private static async Task<(PurchaseView Purchase, string SubscriptionId)> SubscribeAsync(VaesenApiFactory factory, HttpClient client)
    {
        var checkout = (await (await CheckoutAsync(client, Yearly)).ReadResultAsync<CheckoutView>()).Result!;
        var id = factory.Payments.Subscribe(factory.Payments.LastCheckoutId, factory.Clock.GetUtcNow());
        return (await ConfirmAsync(client, checkout.PurchaseId), id);
    }

    /// <summary>A player who has the game. The store has no mysteries but those the test adds, unless it wants the real ones.</summary>
    private static async Task<(VaesenApiFactory Factory, HttpClient Client)> WithTheGameAsync(bool realMysteries = false)
    {
        var factory = new VaesenApiFactory();
        if (!realMysteries)
        {
            Products(factory).RemoveAll(p => p.Kind == StoreProductKind.Mystery);
        }

        var client = factory.CreatePlayerClient(Player);
        Assert.Equal(PurchaseStatus.Paid, (await BuyAsync(factory, client, Game)).Status);
        return (factory, client);
    }

    private static async Task<HttpStatusCode> SendEventAsync(VaesenApiFactory factory, string purchaseId, string type)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Store}/stripe/webhook")
        {
            Content = new StringContent($$"""{"type":"{{type}}","subscriptionPurchase":"{{purchaseId}}"}"""),
        };
        request.Headers.Add("Stripe-Signature", FakePaymentProvider.ValidSignature);
        return (await factory.CreateClient().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task Subscribing_NeedsTheGame_AndIsThenActiveForAYear_AndCannotBeDoneTwice()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreatePlayerClient(Player);
        var offered = (await FindAsync(client, Yearly))!;
        Assert.Equal((StoreProductKind.Subscription, 5900L, "year", false), (offered.Kind, offered.Amount, offered.Interval, offered.Owned));
        Assert.Null(offered.Subscription);
        Assert.Equal(StoreService.ProductRequired, (await (await CheckoutAsync(client, Yearly)).ReadResultAsync<CheckoutView>()).ErrorCode);

        await BuyAsync(factory, client, Game);
        Assert.False(factory.Payments.Orders[^1].IsSubscription);
        var start = factory.Clock.GetUtcNow().UtcDateTime;
        await SubscribeAsync(factory, client);

        Assert.True(factory.Payments.Orders[^1].IsSubscription);
        var mine = (await FindAsync(client, Yearly))!;
        Assert.True(mine.Owned);
        Assert.Equal((SubscriptionState.Active, true, (DateTime?)start.AddYears(1)), (mine.Subscription!.State, mine.Subscription.Renews, mine.Subscription.PaidUntil));
        var again = await CheckoutAsync(client, Yearly);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(StoreService.AlreadyOwned, (await again.ReadResultAsync<CheckoutView>()).ErrorCode);
    }

    [Fact]
    public async Task ASubscriber_GetsWhatIsReleasedDuringTheYear_ToKeep_AndNothingElse()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var before = AddMystery(factory, "Before", -1);
        var during = AddMystery(factory, "During", 40);
        var lastDay = AddMystery(factory, "Lastday", 364);
        var after = AddMystery(factory, "After", 370);
        var (_, subscriptionId) = await SubscribeAsync(factory, client);

        // On the day: nothing. The one that was out before is too new to be included yet.
        Assert.Equal([Game, Yearly], (await GetStoreAsync(client)).Products.Where(p => p.Owned).Select(p => p.Id));

        factory.Clock.Advance(TimeSpan.FromDays(41));
        Assert.Equal([Game, Yearly, during.Id], (await GetStoreAsync(client)).Products.Where(p => p.Owned).Select(p => p.Id));
        var given = (await (await client.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Result!.Single(p => p.ProductId == during.Id);
        Assert.Equal((StoreService.SubscriptionProvider, 0L, PurchaseStatus.Paid), (given.Provider, given.Amount, given.Status));
        Assert.Null(given.TermsVersion);

        // Cancelled, and not looked at again until long after the year: what came in it is still theirs, the last one
        // and the one from before, which became old enough.
        factory.Payments.Subscriptions[subscriptionId] = factory.Payments.Subscriptions[subscriptionId] with { Running = false, Renews = false };
        factory.Clock.Advance(TimeSpan.FromDays(500));
        var store = await GetStoreAsync(client);
        Assert.Equal([Game, before.Id, during.Id, lastDay.Id], store.Products.Where(p => p.Owned).Select(p => p.Id));
        Assert.Contains(store.Products, p => p.Id == after.Id);

        var account = (await (await factory.CreateClient().GetAsync($"/api/accounts/{given.AccountId}")).ReadResultAsync<Account>()).Result!;
        Assert.Equal([during.MysteryId!, before.MysteryId!, lastDay.MysteryId!], account.OwnedMysteryIds);
    }

    [Fact]
    public async Task TheOffer_SaysWhatIsIncluded_AndTheCatchUpFeeIsPaidOnce()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var launch = AddMystery(factory, "Launch", null);
        var old = AddMystery(factory, "Old", -200);
        var fresh = AddMystery(factory, "Fresh", -7);
        AddMystery(factory, "Unreleased", 5);
        await BuyAsync(factory, client, old.Id);

        var offer = (await FindAsync(client, Yearly))!.Offer!;
        Assert.Equal((1000L, 3), (offer.CatchUpAmount!.Value, offer.CatchUpAfterMonths));
        Assert.Equal([(launch.Id, OfferedMysteryState.Included), (old.Id, OfferedMysteryState.Owned), (fresh.Id, OfferedMysteryState.Later)],
            offer.Mysteries.Select(m => (m.ProductId, m.State)));
        var joins = fresh.ReleasedAt!.Value.UtcDateTime.AddMonths(3);
        Assert.Equal([null, null, joins], offer.Mysteries.Select(m => m.IncludedFrom));
        Assert.Equal(fresh.ReleasedAt.Value.UtcDateTime, offer.Mysteries[2].ReleasedAt);

        var (purchase, _) = await SubscribeAsync(factory, client);

        Assert.Equal(("price_yearly", "price_catch_up"), (factory.Payments.Orders[^1].PriceId, factory.Payments.Orders[^1].OncePriceId));
        Assert.Equal((true, 6900L), (purchase.CatchUp, purchase.Amount));
        Assert.Null((await FindAsync(client, Yearly))!.Offer);
        Assert.True((await FindAsync(client, launch.Id))!.Owned);
        var waiting = (await FindAsync(client, fresh.Id))!;
        Assert.Equal((false, (DateTime?)joins), (waiting.Owned, waiting.IncludedFrom));

        factory.Clock.Advance(joins - factory.Clock.GetUtcNow().UtcDateTime);
        waiting = (await FindAsync(client, fresh.Id))!;
        Assert.Equal((true, null), (waiting.Owned, waiting.IncludedFrom));
    }

    [Fact]
    public async Task WhoLacksNothing_PaysNoCatchUpFee_AndAPageOpenedWithItIsClosed()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "Old", -200);
        var before = (await (await CheckoutAsync(client, Yearly)).ReadResultAsync<CheckoutView>()).Result!;
        var page = factory.Payments.LastCheckoutId;
        Assert.Equal("price_catch_up", factory.Payments.Orders[^1].OncePriceId);

        await BuyAsync(factory, client, mystery.Id);
        Assert.Null((await FindAsync(client, Yearly))!.Offer!.CatchUpAmount);
        var (purchase, _) = await SubscribeAsync(factory, client);

        Assert.Null(factory.Payments.Orders[^1].OncePriceId);
        Assert.Equal((false, 5900L), (purchase.CatchUp, purchase.Amount));
        Assert.NotEqual(before.PurchaseId, purchase.Id);
        Assert.True((await factory.Payments.GetCheckoutAsync(page))!.IsExpired);
        Assert.Equal(PurchaseStatus.Expired, (await ConfirmAsync(client, before.PurchaseId)).Status);
    }

    [Fact]
    public async Task AMysteryReleasedWhileThePaymentPageIsOpen_IsIncluded()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "Meanwhile", 0.01);
        var checkout = (await (await CheckoutAsync(client, Yearly)).ReadResultAsync<CheckoutView>()).Result!;
        factory.Clock.Advance(TimeSpan.FromHours(1));
        factory.Payments.Subscribe(factory.Payments.LastCheckoutId, factory.Clock.GetUtcNow());

        Assert.False((await ConfirmAsync(client, checkout.PurchaseId)).CatchUp);

        Assert.True((await FindAsync(client, mystery.Id))!.Owned);
    }

    [Fact]
    public async Task AFollowUpReleasedDuringTheYear_BringsTheMysteryItNeeds_EvenIfThatOneIsTooNew()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var first = AddMystery(factory, "First", -7);
        var second = AddMystery(factory, "Second", 10, first.Id);
        await SubscribeAsync(factory, client);
        Assert.False((await FindAsync(client, first.Id))!.Owned);

        factory.Clock.Advance(TimeSpan.FromDays(11));

        Assert.Equal([Game, Yearly, first.Id, second.Id], (await GetStoreAsync(client)).Products.Where(p => p.Owned).Select(p => p.Id));
    }

    [Fact]
    public async Task SigningInToTheGame_BringsWhatWasReleasedSince()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "During", 40);
        await SubscribeAsync(factory, client);
        factory.Clock.Advance(TimeSpan.FromDays(41));

        var account = (await (await client.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!;

        Assert.Equal([mystery.MysteryId!], account.OwnedMysteryIds);
    }

    [Fact]
    public async Task ARenewalThatIsNotPaid_GivesNothing_UntilItIs_AndThenEverythingSince()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "Second", 380);
        var (purchase, subscriptionId) = await SubscribeAsync(factory, client);

        factory.Clock.Advance(TimeSpan.FromDays(381));
        factory.Payments.Subscriptions[subscriptionId] = factory.Payments.Subscriptions[subscriptionId] with { PastDue = true };
        Assert.Equal(HttpStatusCode.OK, await SendEventAsync(factory, purchase.Id, "invoice.payment_failed"));
        Assert.Equal(SubscriptionState.PastDue, (await FindAsync(client, Yearly))!.Subscription!.State);
        Assert.False((await FindAsync(client, mystery.Id))!.Owned);

        // A second subscription is not the way out: the card is changed on the one there is.
        var refused = await (await CheckoutAsync(client, Yearly)).ReadResultAsync<CheckoutView>();
        Assert.Equal(StoreService.AlreadyOwned, refused.ErrorCode);
        Assert.Contains("waiting for a payment", refused.ErrorMessage);

        factory.Payments.Renew(subscriptionId);
        Assert.Equal(HttpStatusCode.OK, await SendEventAsync(factory, purchase.Id, "invoice.paid"));
        var account = (await (await factory.CreateClient().GetAsync($"/api/accounts/{purchase.AccountId}")).ReadResultAsync<Account>()).Result!;
        Assert.Equal([mystery.MysteryId!], account.OwnedMysteryIds);
        Assert.Equal(SubscriptionState.Active, (await FindAsync(client, Yearly))!.Subscription!.State);
    }

    [Fact]
    public async Task ACancelledSubscription_RunsOut_AndCanThenBeBoughtAgain()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var (first, subscriptionId) = await SubscribeAsync(factory, client);

        factory.Payments.Subscriptions[subscriptionId] = factory.Payments.Subscriptions[subscriptionId] with { Renews = false };
        var mine = (await FindAsync(client, Yearly))!;
        Assert.Equal((true, SubscriptionState.Active, false), (mine.Owned, mine.Subscription!.State, mine.Subscription.Renews));

        factory.Payments.Subscriptions[subscriptionId] = factory.Payments.Subscriptions[subscriptionId] with { Running = false };
        factory.Clock.Advance(TimeSpan.FromDays(367));
        mine = (await FindAsync(client, Yearly))!;
        Assert.False(mine.Owned);
        Assert.Null(mine.Subscription);

        var (second, _) = await SubscribeAsync(factory, client);
        Assert.NotEqual(first.Id, second.Id);
        Assert.True((await FindAsync(client, Yearly))!.Owned);
    }

    [Fact]
    public async Task WhenTheProviderCannotBeReached_WhatIsKnownStillHolds()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "During", 40);
        await SubscribeAsync(factory, client);
        factory.Clock.Advance(TimeSpan.FromDays(41));
        factory.Payments.Failure = new PaymentException("Could not reach Stripe.");

        var store = await GetStoreAsync(client);

        Assert.Equal([Game, Yearly, mystery.Id], store.Products.Where(p => p.Owned).Select(p => p.Id));
    }

    [Fact]
    public async Task Managing_OpensTheProvidersPage_ForSubscribersOnly()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{Store}/subscription/portal", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsync($"{Store}/subscription/portal", null)).StatusCode);

        await SubscribeAsync(factory, client);
        var portal = (await (await client.PostAsync($"{Store}/subscription/portal", null)).ReadResultAsync<SubscriptionPortalView>()).Result!;

        Assert.Equal("https://portal.test/cus_1", portal.Url);
        Assert.Equal(("cus_1", "http://localhost/api/store/checkout/return?result=managed"), Assert.Single(factory.Payments.Portals));
    }

    [Fact]
    public async Task AFollowUp_NeedsEveryMysteryItContinues()
    {
        var (factory, client) = await WithTheGameAsync(realMysteries: true);
        await using var _ = factory;
        var second = AddMystery(factory, "Second", null);
        var third = AddMystery(factory, "Third", null, Wolf, second.Id);
        Assert.Equal([Game, Wolf, second.Id], (await FindAsync(client, third.Id))!.Requires);

        var refused = await CheckoutAsync(client, third.Id);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var said = await refused.ReadResultAsync<CheckoutView>();
        Assert.Equal((StoreService.ProductRequired, "Third needs The Thursday Wolf of Gruvbo and Second. Buy those first."), (said.ErrorCode, said.ErrorMessage));

        await BuyAsync(factory, client, Wolf);
        Assert.Equal("Third needs Second. Buy that first.", (await (await CheckoutAsync(client, third.Id)).ReadResultAsync<CheckoutView>()).ErrorMessage);

        await BuyAsync(factory, client, second.Id);
        Assert.Equal(PurchaseStatus.Paid, (await BuyAsync(factory, client, third.Id)).Status);
    }

    [Fact]
    public async Task AMysteryThatIsNotReleasedYet_IsNotInTheStore()
    {
        var (factory, client) = await WithTheGameAsync();
        await using var _ = factory;
        var mystery = AddMystery(factory, "Later", 10);

        Assert.Null(await FindAsync(client, mystery.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await CheckoutAsync(client, mystery.Id)).StatusCode);

        factory.Clock.Advance(TimeSpan.FromDays(10));
        Assert.False((await FindAsync(client, mystery.Id))!.Owned);
        Assert.Equal(PurchaseStatus.Paid, (await BuyAsync(factory, client, mystery.Id)).Status);
    }
}
