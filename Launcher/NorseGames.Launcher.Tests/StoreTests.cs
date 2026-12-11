using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>A store with Vaesen, its yearly subscription and one mystery, whose payments the test makes.</summary>
public sealed class FakeStore : IStoreClient
{
    private readonly HashSet<string> _owned = [];
    private readonly Dictionary<string, (string ProductId, PurchaseState State)> _purchases = [];

    public bool Open { get; set; } = true;
    public StoreException? Failure { get; set; }
    public List<string> Checkouts { get; } = [];

    /// <summary>The player's subscription. Paying for "vaesen-yearly" starts one.</summary>
    public StoreSubscription? Subscription { get; set; }

    /// <summary>What the subscription says it brings.</summary>
    public StoreOffer? Offer { get; set; }

    /// <summary>More products, after the usual ones.</summary>
    public List<StoreProduct> More { get; } = [];

    public Task<StoreListing> GetAsync(CancellationToken ct = default)
    {
        if (Failure is not null)
            throw Failure;
        return Task.FromResult(new StoreListing(Open,
        [
            new("vaesen", "Vaesen", "The base game.", "Game", "vaesen", [], 2999, "eur", _owned.Contains("vaesen")),
            new("vaesen-yearly", "Vaesen Yearly", "Every new mystery released during your year, yours to keep.", "Subscription", "vaesen", ["vaesen"], 5900, "eur",
                Subscription is not null, "year", Subscription, Subscription is null ? Offer : null),
            new("vaesen-thursday-wolf", "The Thursday Wolf of Gruvbo", "A mystery.", "Mystery", "vaesen", ["vaesen"], 999, "eur", _owned.Contains("vaesen-thursday-wolf")),
            new("ragnarok", "Ragnarok", "Another game.", "Game", "ragnarok", [], 1999, "usd", false),
            .. More,
        ]));
    }

    /// <summary>What was accepted for each of <see cref="Checkouts"/>.</summary>
    public List<string> AcceptedTerms { get; } = [];

    public Task<StoreTerms> GetTermsAsync(CancellationToken ct = default) =>
        Failure is null
            ? Task.FromResult(new StoreTerms("draft-1", string.Join("\n\n", Enumerable.Range(1, 12).Select(i => $"{i}. A heading\nWhat the player agrees to here, in a sentence or two that fill a line and a bit more of the box."))))
            : throw Failure;

    public Task<StoreCheckout> StartCheckoutAsync(string productId, string acceptedTerms, CancellationToken ct = default)
    {
        if (Failure is not null)
            throw Failure;
        Checkouts.Add(productId);
        AcceptedTerms.Add(acceptedTerms);
        var id = "purchase-" + Checkouts.Count;
        _purchases[id] = (productId, PurchaseState.Pending);
        return Task.FromResult(new StoreCheckout(id, new Uri("https://pay.test/" + id)));
    }

    public List<StoreGift> Gifts { get; } = [];
    /// <summary>Codes that work, and the product each is for.</summary>
    public Dictionary<string, string> Codes { get; } = [];
    private readonly Dictionary<string, string?> _receivers = [];

    public async Task<StoreCheckout> StartGiftCheckoutAsync(string productId, string acceptedTerms, string? friendAccountId, CancellationToken ct = default)
    {
        var checkout = await StartCheckoutAsync(productId, acceptedTerms, ct);
        _receivers[checkout.PurchaseId] = friendAccountId;
        return checkout;
    }

    public Task<IReadOnlyList<StoreGift>> GetGiftsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StoreGift>>([.. Gifts]);

    public Task<StoreRedeemed> RedeemAsync(string code, CancellationToken ct = default)
    {
        if (!Codes.Remove(code, out var product))
            throw new StoreException("That code is not right.", "code_unknown");
        _owned.Add(product);
        return Task.FromResult(new StoreRedeemed(product, "Vaesen"));
    }

    public Task<PurchaseState> ConfirmAsync(string purchaseId, CancellationToken ct = default) =>
        Task.FromResult(_purchases[purchaseId].State);

    public Task<Uri> OpenSubscriptionPageAsync(CancellationToken ct = default) =>
        Failure is null ? Task.FromResult(new Uri("https://portal.test/")) : throw Failure;

    /// <summary>The player pays on the page that was opened last.</summary>
    public void Pay()
    {
        var id = "purchase-" + Checkouts.Count;
        _purchases[id] = (_purchases[id].ProductId, PurchaseState.Paid);
        if (_receivers.TryGetValue(id, out var friend))
        {
            Gifts.Insert(0, new StoreGift("gift-" + Gifts.Count, _purchases[id].ProductId, "Vaesen", friend is null ? "ABCD-EFGH-JKLM-NPQR" : null, friend,
                friend is null ? StoreGiftState.Unused : StoreGiftState.Given, new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero), null));
            return;
        }
        _owned.Add(_purchases[id].ProductId);
        if (_purchases[id].ProductId == "vaesen-yearly")
            Subscription = new StoreSubscription(StoreSubscriptionState.Active, Renews: true, new DateTimeOffset(2027, 12, 10, 12, 0, 0, TimeSpan.Zero));
    }

    public void Expire()
    {
        var id = "purchase-" + Checkouts.Count;
        _purchases[id] = (_purchases[id].ProductId, PurchaseState.Expired);
    }
}

public class StoreTests
{
    private static readonly HttpClient Http = new();

    private sealed class StubApi(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Authorization, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            var (status, body) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (StoreClient Client, StubApi Api) Client(Func<HttpRequestMessage, (HttpStatusCode, string)> answer, string? token = "token-1")
    {
        var api = new StubApi(answer);
        return (new StoreClient(new StoreSettings { ApiUrl = new Uri("https://api.test/") }, new HttpClient(api), _ => Task.FromResult(token)), api);
    }

    [Fact]
    public async Task The_store_is_read_as_the_signed_in_player()
    {
        var (client, api) = Client(_ => (HttpStatusCode.OK, """
            {"success":true,"result":{"open":true,"products":[
              {"id":"vaesen","name":"Vaesen","description":"The base game.","kind":"Game","gameId":"vaesen","requires":[],"amount":2999,"currency":"eur","owned":true},
              {"id":"wolf","name":"The Thursday Wolf of Gruvbo","kind":"Mystery","gameId":"vaesen","requires":["vaesen","dance"],"amount":999,"currency":"eur","owned":false},
              {"id":"yearly","name":"Vaesen Yearly","kind":"Subscription","gameId":"vaesen","requires":["vaesen"],"amount":5900,"currency":"eur","interval":"year","owned":true,
               "subscription":{"state":"PastDue","renews":true,"paidUntil":"2027-12-10T12:00:00Z"},
               "offer":{"catchUpAmount":1000,"catchUpAfterMonths":3,"mysteries":[
                 {"productId":"dance","state":"Included","releasedAt":null,"includedFrom":null},
                 {"productId":"wolf","state":"Later","releasedAt":"2026-12-03T12:00:00Z","includedFrom":"2027-03-03T12:00:00Z"},
                 {"productId":"odd","state":"SomethingNew"}]}},
              {"id":"unpriced","name":"Later","kind":"Mystery","gameId":"vaesen","amount":null,"currency":null,"owned":false,"includedFrom":"2027-03-03T12:00:00Z","comingSoon":true}]},
             "errorMessage":"","errorCode":null}
            """));

        var store = await client.GetAsync();

        Assert.Equal((HttpMethod.Get, "https://api.test/api/store", "Bearer token-1"), (api.Requests[0].Method, api.Requests[0].Url, api.Requests[0].Authorization));
        Assert.True(store.Open);
        Assert.Equal(new StoreProduct("vaesen", "Vaesen", "The base game.", "Game", "vaesen", store.Products[0].Requires, 2999, "eur", true), store.Products[0]);
        Assert.Empty(store.Products[0].Requires);
        Assert.Equal(["vaesen", "dance"], store.Products[1].Requires);
        Assert.Equal([false, false, false, true], store.Products.Select(p => p.ComingSoon));
        Assert.Equal(("€9.99", false), (store.Products[1].PriceText, store.Products[1].Owned));
        Assert.Equal("€59.00 / year", store.Products[2].PriceText);
        Assert.Equal(new StoreSubscription(StoreSubscriptionState.PastDue, true, new DateTimeOffset(2027, 12, 10, 12, 0, 0, TimeSpan.Zero)), store.Products[2].Subscription);
        var offer = store.Products[2].Offer!;
        Assert.Equal((1000L, 3), (offer.CatchUpAmount!.Value, offer.CatchUpAfterMonths));
        var joins = new DateTimeOffset(2027, 3, 3, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            [
                new StoreOfferedMystery("dance", StoreOfferState.Included),
                new StoreOfferedMystery("wolf", StoreOfferState.Later, new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero), joins),
                new StoreOfferedMystery("odd", StoreOfferState.NotIncluded),
            ], offer.Mysteries);
        Assert.Equal(joins, store.Products[3].IncludedFrom);
        Assert.Equal("€29.99", store.Products[0].PriceText);
        Assert.Equal("", store.Products[3].PriceText);
    }

    [Theory]
    [InlineData(1999, "usd", "$19.99")]
    [InlineData(500, "gbp", "£5.00")]
    [InlineData(9900, "sek", "99.00 SEK")]
    [InlineData(1200, "jpy", "1,200 JPY")]
    public void A_price_reads_as_money(long amount, string currency, string expected) =>
        Assert.Equal(expected, new StoreProduct("p", "P", "", "Game", "g", [], amount, currency, false).PriceText);

    [Fact]
    public async Task Buying_asks_for_a_payment_page_and_then_how_the_purchase_stands()
    {
        var (client, api) = Client(request => request.RequestUri!.AbsolutePath.EndsWith("/confirm")
            ? (HttpStatusCode.OK, """{"success":true,"result":{"id":"purchase-1","status":"Paid"}}""")
            : request.RequestUri!.AbsolutePath.EndsWith("/terms")
            ? (HttpStatusCode.OK, """{"success":true,"result":{"version":"draft-1","text":"1. Who you buy from"}}""")
            : (HttpStatusCode.OK, """{"success":true,"result":{"purchaseId":"purchase-1","url":"https://checkout.stripe.com/c/pay/cs_test_1"}}"""));

        var checkout = await client.StartCheckoutAsync("vaesen", "draft-1");
        var state = await client.ConfirmAsync(checkout.PurchaseId);

        Assert.Equal(new StoreCheckout("purchase-1", new Uri("https://checkout.stripe.com/c/pay/cs_test_1")), checkout);
        Assert.Equal((HttpMethod.Post, "https://api.test/api/store/checkout", """{"productId":"vaesen","acceptedTerms":"draft-1"}"""), (api.Requests[0].Method, api.Requests[0].Url, api.Requests[0].Body));
        Assert.Equal((HttpMethod.Post, "https://api.test/api/store/purchases/purchase-1/confirm"), (api.Requests[1].Method, api.Requests[1].Url));
        Assert.Equal(PurchaseState.Paid, state);
        Assert.Equal(new StoreTerms("draft-1", "1. Who you buy from"), await client.GetTermsAsync());
        Assert.Equal((HttpMethod.Get, "https://api.test/api/store/terms"), (api.Requests[2].Method, api.Requests[2].Url));
    }

    [Fact]
    public async Task What_the_store_refuses_comes_back_in_its_own_words_and_nothing_is_asked_signed_out()
    {
        var (owned, _) = Client(_ => (HttpStatusCode.Conflict, """{"success":false,"result":null,"errorMessage":"You already own Vaesen.","errorCode":"already_owned"}"""));
        var refused = await Assert.ThrowsAsync<StoreException>(() => owned.StartCheckoutAsync("vaesen", "draft-1"));
        Assert.Equal(("You already own Vaesen.", StoreException.AlreadyOwned), (refused.Message, refused.Code));

        var (stale, _) = Client(_ => (HttpStatusCode.Unauthorized, ""));
        Assert.Equal(StoreException.SignedOut, (await Assert.ThrowsAsync<StoreException>(() => stale.GetAsync())).Code);

        var (signedOut, api) = Client(_ => (HttpStatusCode.OK, "{}"), token: null);
        Assert.Equal(StoreException.SignedOut, (await Assert.ThrowsAsync<StoreException>(() => signedOut.GetAsync())).Code);
        Assert.Empty(api.Requests);

        var (broken, _) = Client(_ => (HttpStatusCode.BadGateway, "<html>502</html>"));
        Assert.Null((await Assert.ThrowsAsync<StoreException>(() => broken.GetAsync())).Code);

        // A payment page that is not a secure web address is not opened.
        var (odd, _) = Client(_ => (HttpStatusCode.OK, """{"success":true,"result":{"purchaseId":"purchase-1","url":"file:///C:/Windows/System32/calc.exe"}}"""));
        await Assert.ThrowsAsync<StoreException>(() => odd.StartCheckoutAsync("vaesen", "draft-1"));
    }

    // ---- The window ---------------------------------------------------------------------------------------

    private static async Task<(MainWindow Window, MainViewModel Launcher, FakeSignInService Service, List<Uri> Opened)> OpenSignedInAsync(TestGame game, FakeStore store, params GameDefinition[] more)
    {
        var service = new FakeSignInService();
        var opened = new List<Uri>();
        var account = new AccountService(service.Settings(), new MemoryCredentialStore(), Http, address => service.Browse(address));
        var launcher = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: [game.Game, .. more], account: account, store: store, openBrowser: opened.Add)
        {
            PaymentPollInterval = TimeSpan.FromMilliseconds(40),
        };
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        await launcher.RefreshAsync();
        Assert.False(window.FindControl<Button>("ShopButton")!.IsVisible);
        Assert.False(window.FindControl<Border>("ShopPrompt")!.IsVisible);
        launcher.ShowSignInCommand.Execute(null);
        launcher.FormEmail = "elsa@example.test";
        launcher.FormPassword = FakeSignInService.ElsaPassword;
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsSignedIn && launcher.SelectedGame.HasStoreItems);
        return (window, launcher, service, opened);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "the launcher did not reach the expected state in time");
    }

    /// <summary>Buy, accept the terms, go on to the payment page.</summary>
    private static async Task AcceptAndPayAsync(MainViewModel launcher, StoreItemViewModel item)
    {
        item.BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.Same(item, launcher.Order!.Item);
        launcher.Order.IsAccepted = true;
        launcher.Order.ContinueCommand.Execute(null);
        Assert.False(launcher.IsOrderOpen);
    }

    /// <summary>The shelves of one kind that the shop shows: "shopGames", "shopSubscriptions" or "shopAddOns".</summary>
    private static List<ItemsControl> Shelves(Window window, string kind) =>
        window.GetVisualDescendants().OfType<ItemsControl>().Where(shelf => shelf.Classes.Contains(kind)).ToList();

    private static ItemsControl Shelf(Window window, string kind) => Shelves(window, kind).Single();

    private static void Screenshot(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    [AvaloniaFact]
    public async Task The_player_buys_the_game_and_then_a_mystery()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        var items = launcher.SelectedGame.StoreItems;

        // Only this game's products, the mystery waiting for the game.
        Assert.Equal(["Vaesen", "The Thursday Wolf of Gruvbo"], items.Where(item => !item.IsSubscription).Select(item => item.Name));
        Assert.Equal(("Buy  €29.99", "Game", true), (items[0].BuyText, items[0].Note, items[0].BuyCommand.CanExecute(null)));
        Assert.Equal(("Buy  €9.99", "Needs Vaesen", false), (items[2].BuyText, items[2].Note, items[2].BuyCommand.CanExecute(null)));
        Assert.Equal(("BASE GAME", "V", false), (items[0].KindText, items[0].Initial, items[0].IsLocked));
        Assert.Equal(("MYSTERY", "T", true, "Needs Vaesen"), (items[2].KindText, items[2].Initial, items[2].IsLocked, items[2].LockText));

        // The game's page says what is missing and leads to the shop, which is also in the bar.
        var page = launcher.SelectedGame;
        Assert.True(window.FindControl<Button>("ShopButton")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Border>("ShopPrompt")!.IsVisible);
        Assert.Equal("Vaesen is not in your library yet.", page.ShopPrompt);
        Assert.False(window.FindControl<DockPanel>("ShopPage")!.IsVisible);
        Screenshot(window, "14-shop-prompt");
        page.ShowShopCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<DockPanel>("ShopPage")!.IsVisible);
        Assert.False(window.FindControl<Button>("PrimaryButton")!.IsEffectivelyVisible);
        Assert.Equal(1, Shelf(window, "shopGames").ItemCount);
        Assert.Equal(1, Shelf(window, "shopAddOns").ItemCount);
        // With one game there is nothing to choose between.
        Assert.False(window.FindControl<ItemsControl>("ShopFilters")!.IsVisible);
        Screenshot(window, "14-store");

        // Buy: the payment page opens and the launcher waits.
        var buying = items[0];
        await AcceptAndPayAsync(launcher, buying);
        await WaitForAsync(() => opened.Count == 1);
        Assert.Equal(new Uri("https://pay.test/purchase-1"), opened[0]);
        Assert.True(buying.IsBuying);
        Assert.False(buying.BuyCommand.CanExecute(null));
        Screenshot(window, "15-store-paying");

        // The player pays in the browser.
        store.Pay();
        await WaitForAsync(() => launcher.SelectedGame.StoreItems[0].IsOwned);
        items = launcher.SelectedGame.StoreItems;
        Assert.Equal("In your library", items[0].Note);
        Assert.False(items[0].IsBuyVisible);
        Assert.Equal(("Mystery", true, false), (items[2].Note, items[2].BuyCommand.CanExecute(null), items[2].IsLocked));
        Assert.Equal("1 more mystery to play.", page.ShopPrompt);
        Assert.True(launcher.Shop.IsOpen);

        await AcceptAndPayAsync(launcher, items[2]);
        await WaitForAsync(() => opened.Count == 2);
        store.Pay();
        await WaitForAsync(() => launcher.SelectedGame.StoreItems.All(item => item.IsOwned || item.IsSubscription));
        Assert.Equal(["vaesen", "vaesen-thursday-wolf"], store.Checkouts);
        Assert.Equal("", page.ShopPrompt);
        Screenshot(window, "16-store-owned");
        launcher.ShowGameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Button>("PrimaryButton")!.IsEffectivelyVisible);
        Assert.False(window.FindControl<Border>("ShopPrompt")!.IsVisible);
        page.ShowShopCommand.Execute(null);

        // Signed out, the page has nothing to buy.
        launcher.SignOutCommand.Execute(null);
        await WaitForAsync(() => !launcher.SelectedGame.HasStoreItems);
        Assert.False(launcher.Shop.IsOpen);
        Assert.False(window.FindControl<Button>("ShopButton")!.IsVisible);
        Assert.True(window.FindControl<Button>("PrimaryButton")!.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nothing_is_paid_before_the_terms_are_accepted()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        var page = launcher.SelectedGame;
        page.ShowShopCommand.Execute(null);

        page.ShopGames[0].BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.True(window.FindControl<Border>("OrderForm")!.IsVisible);
        Assert.StartsWith("1. A heading", window.FindControl<SelectableTextBlock>("TermsText")!.Text);
        Assert.Equal("You pay this once.", launcher.Order!.Note);
        Assert.False(window.FindControl<Button>("ContinueButton")!.IsEffectivelyEnabled);
        Screenshot(window, "24-terms");

        // Cancelled: nothing was asked of the store, and the button is back.
        launcher.Order.CancelCommand.Execute(null);
        Assert.False(launcher.IsOrderOpen);
        Assert.True(page.ShopGames[0].BuyCommand.CanExecute(null));
        Assert.Empty(store.Checkouts);

        // Asked anew each time, not ticked from before.
        page.ShopGames[0].BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.False(launcher.Order!.IsAccepted);
        window.FindControl<CheckBox>("AcceptBox")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Button>("ContinueButton")!.IsEffectivelyEnabled);
        Screenshot(window, "25-terms-accepted");
        launcher.Order.ContinueCommand.Execute(null);
        await WaitForAsync(() => opened.Count == 1);
        Assert.Equal(["draft-1"], store.AcceptedTerms);
        store.Pay();
        await WaitForAsync(() => page.ShopGames[0].IsOwned);

        // The subscription says that it is paid every year. Signing out closes the form.
        page.ShopSubscriptions[0].BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.Equal("You pay this every year until you cancel.", launcher.Order!.Note);
        launcher.SignOutCommand.Execute(null);
        await WaitForAsync(() => !launcher.IsOrderOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Before_subscribing_the_player_sees_which_mysteries_are_included_and_why_one_is_not()
    {
        using var game = new TestGame();
        var released = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var later = new StoreOfferedMystery("vaesen-thursday-wolf", StoreOfferState.Later, released, released.AddMonths(3));
        var store = new FakeStore { Offer = new StoreOffer(1000, 3, [new("dance", StoreOfferState.Included), new("ferry", StoreOfferState.Owned), later]) };
        store.More.Add(new("dance", "The Dance of Dreams", "A mystery.", "Mystery", "vaesen", ["vaesen"], 999, "eur", false));
        store.More.Add(new("ferry", "The Last Ferry to Ekerö", "A mystery.", "Mystery", "vaesen", ["vaesen"], 999, "eur", true));
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        var page = launcher.SelectedGame;
        StoreItemViewModel Yearly() => page.ShopSubscriptions.Single();
        page.ShowShopCommand.Execute(null);
        await AcceptAndPayAsync(launcher, page.ShopGames[0]);
        await WaitForAsync(() => opened.Count == 1);
        store.Pay();
        await WaitForAsync(() => page.ShopGames[0].IsOwned);
        Assert.Equal("+ €10.00 once, to catch up on earlier mysteries", Yearly().CatchUpText);

        Yearly().BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        var order = launcher.Order!;
        Assert.Equal((true, false), (order.IsIncludedStep, window.FindControl<CheckBox>("AcceptBox")!.IsEffectivelyVisible));
        Assert.Equal(("€69.00 today", "then €59.00 / year until you cancel", ""), (order.PriceText, order.Note, order.Hint));
        Assert.Equal([("The Thursday Wolf of Gruvbo", false, "Not included yet"), ("The Dance of Dreams", true, "Included"), ("The Last Ferry to Ekerö", true, "You own it")],
            order.Mysteries.Select(m => (m.Name, m.IsIncluded, m.StateText)));
        Assert.Equal("Released 3 December 2026. New ones join after 3 months: you get it on 3 March 2027, or buy it now for €9.99.", order.Mysteries[0].Why);
        Screenshot(window, "26-subscription-included");

        order.ShowTermsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<CheckBox>("AcceptBox")!.IsEffectivelyVisible);
        Screenshot(window, "27-subscription-terms");
        order.ShowIncludedCommand.Execute(null);
        Assert.True(order.IsIncludedStep);
        order.CancelCommand.Execute(null);

        // Only the new one is missing: catching up would give nothing at once, and the launcher says what is cheaper.
        store.Offer = new StoreOffer(1000, 3, [new("ferry", StoreOfferState.Owned), later]);
        await launcher.LoadStoreAsync();
        Yearly().BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.Equal("If you buy The Thursday Wolf of Gruvbo first, you do not pay the €10.00.", launcher.Order!.Hint);
        launcher.Order.CancelCommand.Execute(null);

        // Nothing is missing: the yearly price and no more.
        store.Offer = new StoreOffer(null, 3, [new("ferry", StoreOfferState.Owned)]);
        store.More.Add(new("waiting", "The Waiting", "A mystery.", "Mystery", "vaesen", ["vaesen"], 999, "eur", false, IncludedFrom: released.AddMonths(3)));
        await launcher.LoadStoreAsync();
        Assert.Equal("", Yearly().CatchUpText);
        Assert.Equal("In your subscription from 3 March 2027", page.ShopAddOns.Single(item => item.Id == "waiting").IncludedText);
        Yearly().BuyCommand.Execute(null);
        await WaitForAsync(() => launcher.IsOrderOpen);
        Assert.Equal(("€59.00 / year", "You pay this every year until you cancel.", "", ""), (launcher.Order!.PriceText, launcher.Order.Note, launcher.Order.PriceParts, launcher.Order.Hint));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_player_subscribes_manages_it_and_sees_how_it_stands()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        var page = launcher.SelectedGame;
        StoreItemViewModel Yearly() => page.ShopSubscriptions.Single();
        page.ShowShopCommand.Execute(null);

        // Offered from the start, but not before the game.
        Assert.Equal(("YEARLY SUBSCRIPTION", "€59.00 / year", "Needs Vaesen", false),
            (Yearly().KindText, Yearly().PriceText, Yearly().LockText, Yearly().BuyCommand.CanExecute(null)));
        Assert.False(window.FindControl<Border>("SubscriptionPill")!.IsVisible);
        Screenshot(window, "19-subscription-needs-the-game");
        await AcceptAndPayAsync(launcher, page.ShopGames[0]);
        await WaitForAsync(() => opened.Count == 1);
        store.Pay();
        await WaitForAsync(() => page.ShopGames[0].IsOwned);
        Screenshot(window, "20-subscription-offered");

        await AcceptAndPayAsync(launcher, Yearly());
        await WaitForAsync(() => opened.Count == 2);
        Assert.Equal("vaesen-yearly", store.Checkouts[^1]);
        store.Pay();
        await WaitForAsync(() => Yearly().IsOwned);
        Assert.Equal((true, "Renews 10 December 2027", false), (Yearly().IsSubscriptionActive, Yearly().SubscriptionText, Yearly().IsBuyVisible));
        Assert.Equal(("Active", true), (page.SubscriptionText, window.FindControl<Border>("SubscriptionPill")!.IsVisible));
        Screenshot(window, "21-subscription-active");

        // Cancelled on the page in the browser: the launcher shows it when the player comes back.
        Yearly().ManageCommand.Execute(null);
        await WaitForAsync(() => opened.Count == 3);
        Assert.Equal(new Uri("https://portal.test/"), opened[2]);
        store.Subscription = store.Subscription! with { Renews = false };
        await launcher.ReturnedAsync();
        Assert.Equal((true, "Ends 10 December 2027"), (Yearly().IsSubscriptionActive, Yearly().SubscriptionText));

        // The renewal was not paid.
        store.Subscription = new StoreSubscription(StoreSubscriptionState.PastDue, true, null);
        await launcher.LoadStoreAsync();
        Assert.Equal((false, true), (Yearly().IsSubscriptionActive, Yearly().IsPaymentNeeded));
        Assert.Equal(("Payment needed", false), (page.SubscriptionText, page.IsSubscriptionActive));
        Screenshot(window, "22-subscription-payment-needed");

        store.Failure = new StoreException("The page could not be opened. Try again in a moment.", "payment_failed");
        Yearly().ManageCommand.Execute(null);
        await WaitForAsync(() => Yearly().Message.Length > 0);
        Assert.Equal(3, opened.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_follow_up_says_every_mystery_it_needs()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        store.More.Add(new("vaesen-second", "The Second Night", "A mystery.", "Mystery", "vaesen", ["vaesen"], 999, "eur", false));
        store.More.Add(new("vaesen-third", "The Third Night", "It follows two others.", "Mystery", "vaesen", ["vaesen", "vaesen-thursday-wolf", "vaesen-second"], 999, "eur", false));
        store.More.Add(new("vaesen-gift", "The Last Night", "From the subscription.", "Mystery", "vaesen", ["vaesen", "vaesen-second"], 999, "eur", true));
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        var page = launcher.SelectedGame;
        StoreItemViewModel Item(string id) => page.StoreItems.Single(item => item.Id == id);
        page.ShowShopCommand.Execute(null);

        // Without the game, the game is what is missing.
        Assert.Equal("Needs Vaesen", Item("vaesen-third").LockText);
        await AcceptAndPayAsync(launcher, page.ShopGames[0]);
        await WaitForAsync(() => opened.Count == 1);
        store.Pay();
        await WaitForAsync(() => page.ShopGames[0].IsOwned);

        Assert.Equal(("Needs The Thursday Wolf of Gruvbo and The Second Night", false), (Item("vaesen-third").LockText, Item("vaesen-third").BuyCommand.CanExecute(null)));
        Assert.Equal((true, "Needs The Second Night to play"), (Item("vaesen-gift").IsOwned, Item("vaesen-gift").LockText));
        Dispatcher.UIThread.RunJobs();
        window.FindControl<ScrollViewer>("ShopScroll")!.ScrollToEnd();
        Screenshot(window, "23-follow-ups");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Stopping_a_payment_page_that_closed_and_a_store_that_says_no_all_leave_the_button_back()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        var (window, launcher, service, opened) = await OpenSignedInAsync(game, store);
        using var _ = service;
        StoreItemViewModel Item() => launcher.SelectedGame.StoreItems[0];
        launcher.SelectedGame.ShowShopCommand.Execute(null);

        // The player stops waiting.
        var item = Item();
        await AcceptAndPayAsync(launcher, item);
        await WaitForAsync(() => opened.Count == 1);
        item.CancelBuyCommand.Execute(null);
        await WaitForAsync(() => !Item().IsBuying && Item().BuyCommand.CanExecute(null));
        Assert.Equal("", Item().Message);

        // The page timed out unpaid.
        item = Item();
        await AcceptAndPayAsync(launcher, item);
        await WaitForAsync(() => opened.Count == 2);
        store.Expire();
        await WaitForAsync(() => !item.IsBuying);
        Assert.Equal("The payment page closed without a payment.", item.Message);
        Assert.False(Item().IsOwned);

        // The store says no.
        item = Item();
        store.Failure = new StoreException("The payment page could not be opened. Try again in a moment.", "payment_failed");
        item.BuyCommand.Execute(null);
        await WaitForAsync(() => item.Message.Length > 0 && !item.IsBuying);
        Assert.Equal("The payment page could not be opened. Try again in a moment.", item.Message);
        Assert.Equal(2, opened.Count);
        Screenshot(window, "17-store-failed");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_shop_that_cannot_be_reached_says_so_and_comes_back_on_try_again()
    {
        using var game = new TestGame();
        var store = new FakeStore { Failure = new StoreException("The store could not be reached.") };
        using var service = new FakeSignInService();
        var account = new AccountService(service.Settings(), new MemoryCredentialStore(), Http, _ => { });
        var launcher = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: [game.Game], account: account, store: store, openBrowser: _ => { });
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        launcher.ShowSignInCommand.Execute(null);
        launcher.FormEmail = "elsa@example.test";
        launcher.FormPassword = FakeSignInService.ElsaPassword;
        launcher.SubmitAccountFormCommand.Execute(null);
        var page = launcher.SelectedGame;
        await WaitForAsync(() => launcher.IsSignedIn && launcher.Shop.IsAvailable);

        // The shop is there, with the reason instead of products.
        Assert.True(window.FindControl<Button>("ShopButton")!.IsVisible);
        Assert.False(page.HasStoreItems);
        launcher.Shop.OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.FindControl<Border>("ShopNotice")!.IsEffectivelyVisible);
        Assert.Equal("The shop cannot be reached right now.", launcher.Shop.Notice);
        Screenshot(window, "18-shop-unreachable");

        store.Failure = null;
        launcher.Shop.RetryCommand.Execute(null);
        await WaitForAsync(() => page.HasStoreItems);
        Assert.Equal("", launcher.Shop.Notice);
        Assert.False(window.FindControl<Border>("ShopNotice")!.IsVisible);
        Assert.True(launcher.Shop.IsOpen);

        // Signed out there is no shop to reach.
        launcher.SignOutCommand.Execute(null);
        await WaitForAsync(() => !launcher.Shop.IsAvailable);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_game_that_is_coming_shows_its_shop_and_has_nothing_to_install_or_buy()
    {
        using var game = new TestGame();
        var store = new FakeStore();
        StoreProduct Coming(string id, string name, string description, string kind = "Adventure") =>
            new(id, name, description, kind, "valhalla", kind == "Game" ? [] : ["valhalla"], kind == "Game" ? 2900 : 999, "eur", false, ComingSoon: true);
        store.More.AddRange(
        [
            Coming("valhalla", "Valhalla", "The base game. Lead your warband from a burning shore to the gates of Odin's hall.", "Game"),
            Coming("valhalla-longship-of-the-dead", "The Longship of the Dead", "A ship with no living crew drifts into the fjord, and it has come for your jarl."),
            Coming("valhalla-wolfs-chain", "The Wolf's Chain", "The chain that holds Fenrir has lost a link. Find it before the next red moon."),
            Coming("valhalla-serpents-tide", "The Serpent's Tide", "The boats no longer come home. Something is coiled around the islands."),
            Coming("valhalla-roots-of-yggdrasil", "The Roots of Yggdrasil", "The world tree is withering. Find what gnaws at its roots."),
            Coming("valhalla-forge-of-surt", "The Forge of Surt", "The mountains of the south burn. Steal the fire giant's sword before he draws it."),
            new("vaesen-dance-of-dreams", "The Dance of Dreams", "A guest of the Witch Cat Inn lies buried, and will not lie still.", "Mystery", "vaesen", ["vaesen"], 999, "eur", false),
        ]);
        var (window, launcher, service, _) = await OpenSignedInAsync(game, store,
            new GameDefinition { Id = "valhalla", Name = "Valhalla", Tagline = "Earn your place in Odin's hall", SortOrder = 2, ComingSoon = true });
        using var __ = service;

        // The whole shop: what can be bought first, whatever the order in the list. Each game under its own name.
        launcher.Shop.OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([("Vaesen", true), ("Valhalla", true)], launcher.Shop.Sections.Select(section => (section.Game.Name, section.HasHeading)));
        Assert.Equal([("All", true), ("Vaesen", false), ("Valhalla", false)], launcher.Shop.Filters.Select(filter => (filter.Name, filter.IsSelected)));
        Assert.True(window.FindControl<ItemsControl>("ShopFilters")!.IsVisible);
        Assert.Equal(2, Shelves(window, "shopGames").Count);
        Screenshot(window, "43-shop-for-all-games");
        launcher.Shop.Filters[2].ChooseCommand.Execute(null);
        Assert.Equal([("Valhalla", false)], launcher.Shop.Sections.Select(section => (section.Game.Name, section.HasHeading)));
        Assert.Equal([false, false, true], launcher.Shop.Filters.Select(filter => filter.IsSelected));
        Assert.False(launcher.Shop.HasItemsForSale);

        // A search in what is chosen, then in everything. Every word counts, wherever it stands and whatever its case.
        var search = window.FindControl<TextBox>("ShopSearch")!;
        Assert.True(search.IsEffectivelyVisible && window.FindControl<Border>("ShopDivider")!.IsEffectivelyVisible);
        search.Text = "dreams";
        Assert.Empty(launcher.Shop.Sections);
        Assert.Equal("Nothing for Valhalla matches \u201cdreams\u201d.", launcher.Shop.NoMatches);
        Screenshot(window, "47-shop-search-nothing");
        launcher.Shop.Filters[0].ChooseCommand.Execute(null);
        Assert.Equal(("dreams", ""), (launcher.Shop.Search, launcher.Shop.NoMatches));
        var found = Assert.Single(launcher.Shop.Sections);
        Assert.Equal(("Vaesen", true, "The Dance of Dreams", 0), (found.Game.Name, found.HasHeading, found.Game.ShopAddOns.Single().Name, found.Game.ShopGames.Count));
        search.Text = " VALHALLA  shíp ";
        Assert.Equal("The Longship of the Dead", Assert.Single(launcher.Shop.Sections).Game.ShopAddOns.Single().Name);
        Screenshot(window, "48-shop-search");

        // The store is read again: the search stays. Escape ends it.
        await launcher.LoadStoreAsync();
        Assert.Single(Assert.Single(launcher.Shop.Sections).Game.ShopAddOns);
        search.Focus();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(("", 2), (launcher.Shop.Search, launcher.Shop.Sections.Count));
        Assert.Equal(5, launcher.Shop.Sections[1].Game.ShopAddOns.Count);
        launcher.Shop.Filters[2].ChooseCommand.Execute(null);

        // A search that finds nothing is no empty shop, and opening the shop from the bar forgets it.
        search.Text = "no such thing";
        await launcher.LoadStoreAsync();
        Assert.True(launcher.Shop is { IsOpen: true, IsAvailable: true, NoMatches.Length: > 0 });
        search.Text = "";

        // The store is read again: the choice stays. From the bar it is everything again.
        await launcher.LoadStoreAsync();
        Assert.Equal("Valhalla", Assert.Single(launcher.Shop.Sections).Game.Name);
        launcher.Shop.OpenCommand.Execute(null);
        Assert.Equal(2, launcher.Shop.Sections.Count);

        // A game in the list leads out of the shop, also the one that was selected all along.
        var row = window.FindControl<ListBox>("GameList")!.ContainerFromIndex(0)!;
        var at = row.TranslatePoint(new Point(60, 20), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((false, "Vaesen"), (launcher.Shop.IsOpen, launcher.SelectedGame.Name));
        launcher.Shop.OpenCommand.Execute(null);
        launcher.SelectedGame = launcher.Games[1];
        Assert.False(launcher.Shop.IsOpen);
        launcher.SelectedGame = launcher.Games[0];

        // From Vaesen's page the shop opens at Vaesen: its mysteries have pictures. A product without one keeps its letter.
        launcher.SelectedGame.ShowShopCommand.Execute(null);
        Assert.Equal("Vaesen", Assert.Single(launcher.Shop.Sections).Game.Name);
        Assert.Equal("MYSTERIES", launcher.SelectedGame.ShopAddOnsTitle);
        Assert.All(launcher.SelectedGame.ShopAddOns, item => Assert.NotNull(item.Picture));
        Assert.Null(ProductPicture.For("no-such-product"));
        Assert.Null(ProductPicture.For("../Games/vaesen"));
        window.Height = 1000;
        Screenshot(window, "40-vaesen-shop-pictures");

        var page = launcher.Games[1];
        launcher.SelectedGame = page;
        await page.RefreshAsync();
        Assert.Equal((GameState.ComingSoon, "Coming soon", "Coming soon"), (page.State, page.PrimaryText, page.ListStatusText));
        Assert.False(page.PrimaryCommand.CanExecute(null));
        Assert.Equal("See what is coming to Valhalla.", page.ShopPrompt);
        Screenshot(window, "41-valhalla");

        page.ShowShopCommand.Execute(null);
        Assert.Equal(("ADVENTURES", 5, false), (page.ShopAddOnsTitle, page.ShopAddOns.Count, page.HasStoreItemsForSale));
        Assert.Equal(("€29.00", "Coming soon"), (page.ShopGames[0].PriceText, page.ShopGames[0].Note));
        Assert.All(page.StoreItems, item =>
        {
            Assert.NotNull(item.Picture);
            Assert.True(item is { IsComingSoon: true, IsBuyVisible: false, IsLocked: false });
            Assert.False(item.BuyCommand.CanExecute(null));
        });
        Screenshot(window, "42-valhalla-shop");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_closed_store_lists_what_there_is_and_sells_nothing()
    {
        using var game = new TestGame();
        var store = new FakeStore { Open = false };
        var (window, launcher, service, _) = await OpenSignedInAsync(game, store);
        using var __ = service;

        Assert.All(launcher.SelectedGame.StoreItems, item => Assert.False(item.BuyCommand.CanExecute(null)));
        window.Close();
    }
}
