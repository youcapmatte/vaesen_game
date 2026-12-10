using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests;

/// <summary>The terms for playing: who has to accept what, and that nobody gets into the game without.</summary>
public sealed class PlayTermsTests : IAsyncLifetime
{
    private const string WolfId = "mystery-fab4b607-d275-460c-bb12-215de2037fae";

    private VaesenApiFactory _factory = null!;
    private HttpClient _admin = null!;
    private HttpClient _client = null!;
    private Account _player = null!;
    private Guild _guild = null!;
    private Character _character = null!;

    public async Task InitializeAsync()
    {
        _factory = new VaesenApiFactory();
        _admin = _factory.CreateClient();
        _player = (await (await _admin.PostAsJsonAsync("/api/accounts", new { username = "Astrid" })).ReadResultAsync<Account>()).Result!;
        _guild = (await (await _admin.PostAsJsonAsync("/api/guilds", new { name = "Lantern Watch", createdByAccountId = _player.Id })).ReadResultAsync<Guild>()).Result!;
        _character = (await (await _admin.PostAsJsonAsync($"/api/guilds/{_guild.Id}/characters",
            new { firstName = "Ylva", lastName = "Falk", createdByAccountId = _player.Id })).ReadResultAsync<Character>()).Result!;
        await _admin.PutAsJsonAsync($"/api/guilds/{_guild.Id}/characters/{_character.Id}/player", new { accountId = _player.Id });
        _client = _factory.CreatePlayerClient($"dev|{_player.Id}");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> PostTermsAsync(string key, string text, string? title = null) =>
        _admin.PostAsJsonAsync("/api/play-terms", new { key, title = title ?? $"Terms: {key}", text });

    private async Task<PlayTermsView> PublishAsync(string key, string text)
    {
        var response = await PostTermsAsync(key, text);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadResultAsync<PlayTermsView>()).Result!;
    }

    private async Task<PlayTermsView[]> PendingAsync() =>
        (await (await _client.GetAsync("/api/play-terms/pending")).ReadResultAsync<PlayTermsView[]>()).Result!;

    private async Task<PlayTermsView[]> AcceptAsync(params PlayTermsView[] terms) =>
        (await (await _client.PostAsJsonAsync("/api/play-terms/accept", new { termsIds = terms.Select(t => t.Id) })).ReadResultAsync<PlayTermsView[]>()).Result!;

    private async Task<AccountPlayTerms> StoredAsync() =>
        (await (await _admin.GetAsync($"/api/play-terms/accounts/{_player.Id}")).ReadResultAsync<AccountPlayTerms>()).Result!;

    private Task<HttpResponseMessage> PlayAsync() =>
        _admin.PostAsJsonAsync("/api/dev/login", new { accountId = _player.Id, characterId = _character.Id });

    private Task<HttpResponseMessage> EnterAsync() => _client.PostAsJsonAsync("/api/sessions/enter", new { characterId = _character.Id });

    [Fact]
    public async Task NothingPublished_NothingPendingAndPlayIsOpen()
    {
        Assert.Empty(await PendingAsync());
        Assert.Equal(HttpStatusCode.OK, (await PlayAsync()).StatusCode);
    }

    [Fact]
    public async Task Pending_NobodyPlaysUntilAccepted()
    {
        var terms = await PublishAsync("game", "Be kind.");

        foreach (var refused in new[] { await PlayAsync(), await EnterAsync() })
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(PlayTermsService.TermsRequired, (await refused.ReadResultAsync<object>()).ErrorCode);
        }

        var shown = Assert.Single(await PendingAsync());
        Assert.Equal((terms.Id, 1, "Be kind.", false), (shown.Id, shown.Number, shown.Text, shown.IsUpdate));

        Assert.Empty(await AcceptAsync(shown));
        Assert.Empty(await PendingAsync());
        Assert.Equal(HttpStatusCode.OK, (await PlayAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await EnterAsync()).StatusCode);
    }

    [Fact]
    public async Task Accepted_IsStoredPerVersionWithItsTime()
    {
        await AcceptAsync(await PublishAsync("game", "One."));
        await AcceptAsync(await PublishAsync("game", "Two."));

        var stored = await StoredAsync();

        Assert.Equal([("game", 1), ("game", 2)], stored.Accepted.Select(a => (a.Key, a.Number)));
        Assert.All(stored.Accepted, a => Assert.NotEqual(default, a.CreatedAt));
        Assert.Empty(stored.Pending);
    }

    [Fact]
    public async Task AcceptingTwice_StoresItOnce()
    {
        var terms = await PublishAsync("game", "One.");
        await AcceptAsync(terms);

        Assert.Empty(await AcceptAsync(terms));
        Assert.Single((await StoredAsync()).Accepted);
    }

    [Fact]
    public async Task NewVersion_OnlyTheLatestIsPending()
    {
        await AcceptAsync(await PublishAsync("game", "One."));
        await PublishAsync("game", "Two.");
        await PublishAsync("game", "Three.");

        var shown = Assert.Single(await PendingAsync());
        Assert.Equal((3, "Three.", true), (shown.Number, shown.Text, shown.IsUpdate));
    }

    [Fact]
    public async Task PublishedWhileReading_TheNewVersionIsStillPending()
    {
        var read = await PublishAsync("game", "One.");
        await PublishAsync("game", "Two.");

        Assert.Equal("Two.", Assert.Single(await AcceptAsync(read)).Text);
        Assert.Equal(HttpStatusCode.Forbidden, (await PlayAsync()).StatusCode);
    }

    [Fact]
    public async Task Mysteries_OneAgreementForThoseWhoHaveAny_TheGamesFirst()
    {
        await PublishAsync("mysteries", "About mysteries.");
        await PublishAsync("subscription", "About subscribing.");
        await PublishAsync("vaesen-thursday-wolf", "About the wolf.");
        await PublishAsync("game", "About the game.");
        Assert.Equal(["game"], (await PendingAsync()).Select(t => t.Key));

        await _admin.PutAsync($"/api/accounts/{_player.Id}/mysteries/{WolfId}", null);
        Assert.Equal(["game", "mysteries", "vaesen-thursday-wolf"], (await PendingAsync()).Select(t => t.Key));

        Assert.Empty(await AcceptAsync(await PendingAsync()));
    }

    [Fact]
    public async Task Subscription_OnlyWhileItRuns()
    {
        await PublishAsync("subscription", "About subscribing.");
        var purchases = _factory.Services.GetRequiredService<IPurchaseStore>();
        var purchase = new Purchase
        {
            AccountId = _player.Id,
            ProductId = "vaesen-yearly",
            Status = PurchaseStatus.Paid,
            Subscription = new PurchaseSubscription { Id = "sub_1", Running = true },
        };
        await purchases.CreateAsync(purchase);
        Assert.Equal("subscription", Assert.Single(await PendingAsync()).Key);

        purchase.Subscription.Running = false;
        await purchases.UpdateAsync(purchase);
        Assert.Empty(await PendingAsync());
    }

    [Theory]
    [InlineData("dragons", "Text", "Title")]
    [InlineData("game", " ", "Title")]
    [InlineData("game", "Text", " ")]
    public async Task Publish_Invalid_IsRefused(string key, string text, string title) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await PostTermsAsync(key, text, title)).StatusCode);

    [Fact]
    public async Task Publish_SameTextAgain_IsRefused()
    {
        await PublishAsync("game", "One.\nTwo.");
        Assert.Equal(HttpStatusCode.Conflict, (await PostTermsAsync("game", "One.\r\nTwo.\r\n")).StatusCode);
    }

    [Fact]
    public async Task Pending_NotSignedIn_Is401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/play-terms/pending")).StatusCode);

    [Fact]
    public async Task DevLogin_AccountAlone_GivesATokenThatCanAccept()
    {
        await using var factory = new VaesenApiFactory(useTestAuth: false);
        var client = factory.CreateClient();
        var account = (await (await client.PostAsJsonAsync("/api/accounts", new { username = "Astrid" })).ReadResultAsync<Account>()).Result!;
        await client.PostAsJsonAsync("/api/play-terms", new { key = "game", title = "Terms", text = "Text" });

        var login = (await (await client.PostAsJsonAsync("/api/dev/login", new { accountId = account.Id })).ReadResultAsync<DevLoginResult>()).Result!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var pending = (await (await client.GetAsync("/api/play-terms/pending")).ReadResultAsync<PlayTermsView[]>()).Result!;
        Assert.Single(pending);
    }
}
