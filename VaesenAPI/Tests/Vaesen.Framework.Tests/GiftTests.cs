using System.Net;
using System.Net.Http.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests;

/// <summary>Buying for someone else, codes, and using them.</summary>
public sealed class GiftTests : IAsyncLifetime
{
    private const string Store = "/api/store";
    private const string Game = "vaesen";
    private const string Wolf = "vaesen-thursday-wolf";
    private const string WolfMystery = "mystery-fab4b607-d275-460c-bb12-215de2037fae";

    private readonly VaesenApiFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpClient Client, string Id)> PersonAsync(string name)
    {
        _factory.Profiles.Set("auth0|" + name, name + "@example.test");
        var client = _factory.CreatePlayerClient("auth0|" + name);
        client.DefaultRequestHeaders.Add("X-Norse-Launcher", "0.10.0");
        return (client, (await AccountAsync(client)).Id);
    }

    private static async Task<Account> AccountAsync(HttpClient client) =>
        (await (await client.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!;

    private static async Task MakeFriendsAsync(HttpClient one, string oneId, HttpClient other, string otherName)
    {
        await one.PostAsJsonAsync("/api/friends/requests", new { norseId = otherName });
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsync($"/api/friends/{oneId}/accept", null)).StatusCode);
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string productId, string? friendAccountId = null) =>
        client.PostAsJsonAsync($"{Store}/gifts/checkout", new { productId, termsVersion = "draft-2", friendAccountId });

    /// <summary>Buys and pays; the launcher then asks about it, which makes the gift.</summary>
    private async Task<GiftView> GiveAsync(HttpClient buyer, string productId, string? friendAccountId = null)
    {
        var checkout = (await (await CheckoutAsync(buyer, productId, friendAccountId)).ReadResultAsync<CheckoutView>()).Result!;
        _factory.Payments.Pay(_factory.Payments.LastCheckoutId);
        var paid = (await (await buyer.PostAsync($"{Store}/purchases/{checkout.PurchaseId}/confirm", null)).ReadResultAsync<PurchaseView>()).Result!;
        Assert.Equal((PurchaseStatus.Paid, true), (paid.Status, paid.IsGift));
        return (await GiftsAsync(buyer))[0];
    }

    private static async Task<List<GiftView>> GiftsAsync(HttpClient client) =>
        (await (await client.GetAsync($"{Store}/gifts")).ReadResultAsync<List<GiftView>>()).Result!;

    private static Task<HttpResponseMessage> RedeemAsync(HttpClient client, string? code) => client.PostAsJsonAsync($"{Store}/codes/redeem", new { code });

    private static async Task<string?> CodeAsync(HttpResponseMessage response) => (await response.ReadResultAsync<object>()).ErrorCode;

    private static async Task<bool> OwnsAsync(HttpClient client, string productId) =>
        (await (await client.GetAsync(Store)).ReadResultAsync<StoreView>()).Result!.Products.Single(p => p.Id == productId).Owned;

    [Fact]
    public async Task AGiftToAFriend_IsTheirsOncePaid_NotTheBuyers_AndTheyAreTold()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");

        var gift = await GiveAsync(elsa, Wolf, nilsId);

        Assert.Equal((Wolf, null, "nils", GiftState.Given, null), (gift.ProductId, gift.Code, gift.To, gift.State, gift.UsedBy));
        Assert.True(await OwnsAsync(nils, Wolf));
        Assert.Contains(WolfMystery, (await AccountAsync(nils)).OwnedMysteryIds);
        Assert.False(await OwnsAsync(elsa, Wolf));
        Assert.DoesNotContain(WolfMystery, (await AccountAsync(elsa)).OwnedMysteryIds);
        var view = (await (await nils.PostAsJsonAsync("/api/friends/sync", new { })).ReadResultAsync<FriendsView>()).Result!;
        Assert.Equal((NotificationKind.Gift, "elsa"), (view.Notifications[0].Kind, view.Notifications[0].NorseId));
        Assert.NotNull(view.Notifications[0].ProductName);

        // Once more from the webhook or the launcher: still one gift.
        Assert.Single(await GiftsAsync(elsa));
        Assert.Equal("friend_owns_it", await CodeAsync(await CheckoutAsync(elsa, Wolf, nilsId)));
    }

    [Fact]
    public async Task ALauncherThatDoesNotKnowTheNewNotifications_DoesNotGetThem()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");
        await GiveAsync(nils, Wolf, elsaId);
        await nils.PostAsJsonAsync($"/api/friends/{elsaId}/invite", new { gameId = "vaesen" });

        var old = _factory.CreatePlayerClient("auth0|elsa");
        var seen = (await (await old.PostAsJsonAsync("/api/friends/sync", new { })).ReadResultAsync<FriendsView>()).Result!;

        Assert.Equal([NotificationKind.FriendAccepted], seen.Notifications.Select(n => n.Kind));
        Assert.Equal(3, (await (await elsa.PostAsJsonAsync("/api/friends/sync", new { })).ReadResultAsync<FriendsView>()).Result!.Notifications.Count);
    }

    [Fact]
    public async Task AGift_IsForFriends_AndOnlyGamesAndMysteries()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var (_, nilsId) = await PersonAsync("nils");

        Assert.Equal("not_friends", await CodeAsync(await CheckoutAsync(elsa, Game, nilsId)));
        Assert.Equal("not_giftable", await CodeAsync(await CheckoutAsync(elsa, "vaesen-yearly")));
        Assert.Equal("not_found", await CodeAsync(await CheckoutAsync(elsa, "nothing")));
        Assert.Equal("terms_required", await CodeAsync(await elsa.PostAsJsonAsync($"{Store}/gifts/checkout", new { productId = Game, termsVersion = "draft-1" })));
        Assert.Empty(_factory.Payments.Orders);
    }

    [Fact]
    public async Task ACode_GivesItsProductOnce_HoweverItIsTyped()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var (nils, _) = await PersonAsync("nils");
        var (olle, _) = await PersonAsync("olle");
        var gift = await GiveAsync(elsa, Game);
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){3}[0-9A-HJKMNP-TV-Z]{4}$", gift.Code);
        Assert.Equal(GiftState.Unused, gift.State);

        // The buyer's own page for the game is another one than the gift's.
        Assert.False(await OwnsAsync(elsa, Game));

        var typed = " " + gift.Code!.ToLowerInvariant().Replace('-', ' ').Replace('0', 'o').Replace('1', 'l') + " ";
        var got = (await (await RedeemAsync(nils, typed)).ReadResultAsync<RedeemedView>()).Result!;

        Assert.Equal(Game, got.ProductId);
        Assert.True(await OwnsAsync(nils, Game));
        Assert.Equal("code_used", await CodeAsync(await RedeemAsync(olle, gift.Code)));
        Assert.False(await OwnsAsync(olle, Game));
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(nils, gift.Code)).StatusCode);
        var seen = (await GiftsAsync(elsa)).Single();
        Assert.Equal((GiftState.Used, "nils"), (seen.State, seen.UsedBy));
    }

    [Fact]
    public async Task ManyAtOnce_WithOneCode_GiveOneOfThemTheProduct()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var gift = await GiveAsync(elsa, Wolf);
        var people = new List<HttpClient>();
        for (var i = 0; i < 8; i++)
        {
            people.Add((await PersonAsync("racer" + i)).Client);
        }

        var answers = await Task.WhenAll(people.Select(p => Task.Run(() => RedeemAsync(p, gift.Code))));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        var owners = 0;
        foreach (var person in people)
        {
            owners += await OwnsAsync(person, Wolf) ? 1 : 0;
        }

        Assert.Equal(1, owners);
    }

    [Fact]
    public async Task ACode_IsNotSpent_OnSomeoneWhoHasTheProduct()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var (nils, _) = await PersonAsync("nils");
        var first = await GiveAsync(elsa, Game);
        await RedeemAsync(nils, first.Code);
        var second = await GiveAsync(elsa, Game);
        Assert.NotEqual(first.Code, second.Code);

        Assert.Equal("already_owned", await CodeAsync(await RedeemAsync(nils, second.Code)));

        Assert.Equal(GiftState.Unused, (await GiftsAsync(elsa)).Single(g => g.Id == second.Id).State);
    }

    [Fact]
    public async Task AFriendWhoGotItMeanwhile_LeavesTheBuyerWithACode()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");
        var checkout = (await (await CheckoutAsync(elsa, Game, nilsId)).ReadResultAsync<CheckoutView>()).Result!;
        var page = _factory.Payments.LastCheckoutId;
        await nils.PostAsJsonAsync($"{Store}/checkout", new { productId = Game, acceptedTerms = "draft-2" });
        _factory.Payments.Pay(_factory.Payments.LastCheckoutId);
        Assert.True((await (await nils.GetAsync($"{Store}/purchases")).ReadResultAsync<List<PurchaseView>>()).Success);
        await nils.PostAsJsonAsync($"{Store}/checkout", new { productId = Game, acceptedTerms = "draft-2" });

        _factory.Payments.Pay(page);
        await elsa.PostAsync($"{Store}/purchases/{checkout.PurchaseId}/confirm", null);

        var gift = (await GiftsAsync(elsa)).Single();
        Assert.Equal((GiftState.Unused, null), (gift.State, gift.To));
        Assert.NotNull(gift.Code);
    }

    [Fact]
    public async Task ARefundedGift_GivesNothing_AndOneThatWasUsedStays()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var (nils, _) = await PersonAsync("nils");
        var refunded = await GiveAsync(elsa, Game);
        _factory.Payments.Refunded.Add("pi_" + _factory.Payments.LastCheckoutId);

        Assert.Equal("code_used", await CodeAsync(await RedeemAsync(nils, refunded.Code)));
        Assert.False(await OwnsAsync(nils, Game));
        Assert.Equal(GiftState.Refunded, (await GiftsAsync(elsa)).Single().State);

        var used = await GiveAsync(elsa, Game);
        await RedeemAsync(nils, used.Code);
        _factory.Payments.Refunded.Add("pi_" + _factory.Payments.LastCheckoutId);
        Assert.Equal(GiftState.Used, (await GiftsAsync(elsa)).Single(g => g.Id == used.Id).State);
    }

    [Fact]
    public async Task ACode_IsNotSpent_WhenItsPaymentCannotBeChecked()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var (nils, _) = await PersonAsync("nils");
        var gift = await GiveAsync(elsa, Game);
        _factory.Payments.Failure = new PaymentException("Down.");

        Assert.Equal("payment_failed", await CodeAsync(await RedeemAsync(nils, gift.Code)));

        _factory.Payments.Failure = null;
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(nils, gift.Code)).StatusCode);
    }

    [Fact]
    public async Task CodesCannotBeFoundByTrying()
    {
        var (elsa, _) = await PersonAsync("elsa");
        Assert.Equal("code_unknown", await CodeAsync(await RedeemAsync(elsa, null)));
        for (var i = 1; i < AccountLimits.CodesPerWindow; i++)
        {
            Assert.Equal("code_unknown", await CodeAsync(await RedeemAsync(elsa, GiftCodes.Create())));
        }

        var refused = await RedeemAsync(elsa, GiftCodes.Create());

        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_tries"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task CodesForACampaign_AreMadeAndListedByTheBackOffice()
    {
        var admin = _factory.CreateClient();
        var (nils, _) = await PersonAsync("nils");

        var made = (await (await admin.PostAsJsonAsync("/api/gift-codes", new { productId = Wolf, count = 3, campaign = "testers-2027" })).ReadResultAsync<GiftCampaignView>()).Result!;

        Assert.Equal(3, made.Gifts.Select(g => g.Code).Distinct().Count());
        Assert.Equal(HttpStatusCode.OK, (await RedeemAsync(nils, made.Gifts[1].Code)).StatusCode);
        Assert.Contains(WolfMystery, (await AccountAsync(nils)).OwnedMysteryIds);
        var listed = (await (await admin.GetAsync("/api/gift-codes/testers-2027")).ReadResultAsync<GiftCampaignView>()).Result!;
        Assert.Equal("nils", listed.Gifts.Single(g => g.State == GiftState.Used).UsedBy);
        Assert.Equal("invalid", await CodeAsync(await admin.PostAsJsonAsync("/api/gift-codes", new { productId = Wolf, count = 5000, campaign = "testers" })));
        Assert.Equal("not_giftable", await CodeAsync(await admin.PostAsJsonAsync("/api/gift-codes", new { productId = "vaesen-yearly", count = 1, campaign = "testers" })));
    }

    [Fact]
    public async Task APaidGift_WhoseMakingWasCutOff_IsMadeWhenTheBuyerLooks()
    {
        var (elsa, _) = await PersonAsync("elsa");
        var checkout = (await (await CheckoutAsync(elsa, Game)).ReadResultAsync<CheckoutView>()).Result!;
        _factory.Payments.Pay(_factory.Payments.LastCheckoutId);

        // The payment was recorded, and then the API went down.
        var store = (Vaesen.Framework.Common.Repositorys.IPurchaseStore)_factory.Database;
        var purchase = (await store.GetAsync(checkout.PurchaseId))!;
        purchase.Status = PurchaseStatus.Paid;
        purchase.PaymentId = "pi_" + _factory.Payments.LastCheckoutId;
        await store.UpdateAsync(purchase);

        Assert.NotNull((await GiftsAsync(elsa)).Single().Code);
        Assert.Single(await GiftsAsync(elsa));
    }
}
