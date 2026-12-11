using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.Tests;

/// <summary>Inviting a friend to the game, seeing who can be joined, and going to where they are.</summary>
public sealed class JoinFriendTests : IAsyncLifetime
{
    private const string GruvboMystery = "mystery-fab4b607-d275-460c-bb12-215de2037fae";

    private readonly VaesenApiFactory _factory = new();
    private HttpClient _admin = null!;

    private (HttpClient Client, string Id) _elsa;
    private (HttpClient Client, string Id) _nils;
    private Guild _guild = null!;
    private Character _elsasCharacter = null!;

    private string HubSession => $"gyllencreutz-{_guild.Id}";

    /// <summary>Elsa and Nils are friends; Elsa leads a guild, and plays in its hub.</summary>
    public async Task InitializeAsync()
    {
        _admin = _factory.CreateClient();
        _elsa = await PersonAsync("elsa");
        _nils = await PersonAsync("nils");
        await _elsa.Client.PostAsJsonAsync("/api/friends/requests", new { norseId = "nils" });
        await _nils.Client.PostAsync($"/api/friends/{_elsa.Id}/accept", null);
        _guild = await GuildAsync(_elsa.Id, "Lantern Watch");
        _elsasCharacter = await PlayAsync(_guild, _elsa.Id, "Ylva");
        _factory.GameLift.Activate(HubSession);
        Assert.Equal(HttpStatusCode.OK, (await _elsa.Client.PostAsJsonAsync("/api/sessions/enter", new { characterId = _elsasCharacter.Id })).StatusCode);
        await SyncAsync(_elsa.Client, "vaesen");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpClient Client, string Id)> PersonAsync(string name)
    {
        _factory.Profiles.Set("auth0|" + name, name + "@example.test");
        var client = _factory.CreatePlayerClient("auth0|" + name);
        client.DefaultRequestHeaders.Add("X-Norse-Launcher", "0.10.0");
        return (client, (await (await client.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!.Id);
    }

    private async Task<Guild> GuildAsync(string founderId, string name) =>
        (await (await _admin.PostAsJsonAsync("/api/guilds", new { name, createdByAccountId = founderId })).ReadResultAsync<Guild>()).Result!;

    /// <summary>Makes a character in the guild, and has the account press Play on it.</summary>
    private async Task<Character> PlayAsync(Guild guild, string accountId, string firstName)
    {
        var character = (await (await _admin.PostAsJsonAsync($"/api/guilds/{guild.Id}/characters",
            new { firstName, lastName = "Falk", createdByAccountId = accountId })).ReadResultAsync<Character>()).Result!;
        await _admin.PutAsJsonAsync($"/api/guilds/{guild.Id}/characters/{character.Id}/player", new { accountId });
        return character;
    }

    private static async Task<FriendsView> SyncAsync(HttpClient client, string? playing = null) =>
        (await (await client.PostAsJsonAsync("/api/friends/sync", new { playing })).ReadResultAsync<FriendsView>()).Result!;

    private Task<HttpResponseMessage> JoinAsync(string? characterId) =>
        _nils.Client.PostAsJsonAsync($"/api/sessions/friends/{_elsa.Id}/join", new { characterId });

    private Task<HttpResponseMessage> InviteAsync() => _elsa.Client.PostAsJsonAsync($"/api/friends/{_nils.Id}/invite", new { gameId = "vaesen" });

    private static async Task<string?> CodeAsync(HttpResponseMessage response) => (await response.ReadResultAsync<object>()).ErrorCode;

    private Task<HttpResponseMessage> AddToGuildAsync() => _admin.PostAsJsonAsync($"/api/guilds/{_guild.Id}/members", new { accountId = _nils.Id });

    private void LetTheListNotice() => _factory.Clock.Advance(TimeSpan.FromSeconds(20));

    [Fact]
    public async Task AnInvitation_IsSeenForAnHour_AndCanBeDeclined()
    {
        Assert.Equal(HttpStatusCode.OK, (await InviteAsync()).StatusCode);
        await InviteAsync();

        var view = await SyncAsync(_nils.Client);
        Assert.Equal("vaesen", view.Friends.Single().InvitedYou!.GameId);
        var told = Assert.Single(view.Notifications, n => n.Kind == NotificationKind.GameInvite);
        Assert.Equal(("elsa", "vaesen"), (told.NorseId, told.GameId));
        Assert.Null((await SyncAsync(_elsa.Client, "vaesen")).Friends.Single().InvitedYou);

        var declined = (await (await _nils.Client.DeleteAsync($"/api/friends/{_elsa.Id}/invite")).ReadResultAsync<FriendsView>()).Result!;
        Assert.Null(declined.Friends.Single().InvitedYou);
        Assert.DoesNotContain(declined.Notifications, n => n.Kind == NotificationKind.GameInvite);

        await InviteAsync();
        _factory.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Null((await SyncAsync(_nils.Client)).Friends.Single().InvitedYou);
    }

    [Fact]
    public async Task OnlyFriends_CanBeInvitedOrJoined()
    {
        var (_, strangerId) = await PersonAsync("olle");

        Assert.Equal("not_friends", await CodeAsync(await _elsa.Client.PostAsJsonAsync($"/api/friends/{strangerId}/invite", new { gameId = "vaesen" })));
        Assert.Equal("invalid", await CodeAsync(await _elsa.Client.PostAsJsonAsync($"/api/friends/{_nils.Id}/invite", new { })));
        Assert.Equal("not_friends", await CodeAsync(await _elsa.Client.PostAsJsonAsync($"/api/sessions/friends/{strangerId}/join", new { characterId = _elsasCharacter.Id })));
        Assert.Equal("not_friends", await CodeAsync(await _elsa.Client.PostAsJsonAsync("/api/sessions/friends/nobody/join", new { characterId = _elsasCharacter.Id })));
    }

    [Fact]
    public async Task AMemberOfTheGuild_SeesThatTheFriendCanBeJoined_AndComesToTheSameInstance()
    {
        Assert.False((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        await AddToGuildAsync();
        var character = await PlayAsync(_guild, _nils.Id, "Bo");
        Assert.True((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        await InviteAsync();

        var response = await JoinAsync(character.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var join = (await response.ReadResultAsync<JoinWorldResponse>()).Result!;
        Assert.Equal((HubSession, $"10.0.0.5:7777?PlayerSessionId=psess-{character.Id}"), (join.Instance, join.ConnectUrl));
        var view = await SyncAsync(_nils.Client);
        Assert.Null(view.Friends.Single().InvitedYou);
        Assert.Equal(HubSession, (await (await _admin.GetAsync($"/api/characters/{character.Id}")).ReadResultAsync<Character>()).Result!.LastLocation!.SessionName);

        // And now Nils can be joined in turn.
        await SyncAsync(_nils.Client, "vaesen");
        Assert.True((await SyncAsync(_elsa.Client, "vaesen")).Friends.Single().CanJoin);
    }

    [Fact]
    public async Task SomeoneOutsideTheGuild_IsInvitedToIt_WhenTheGuildMasterAskedThemToCome()
    {
        var own = await GuildAsync(_nils.Id, "Elsewhere");
        var character = await PlayAsync(own, _nils.Id, "Bo");
        Assert.Equal("guild_required", await CodeAsync(await JoinAsync(character.Id)));

        await InviteAsync();
        var refused = await (await JoinAsync(character.Id)).ReadResultAsync<object>();

        Assert.Equal("guild_invitation_sent", refused.ErrorCode);
        Assert.Contains("Lantern Watch", refused.ErrorMessage);
        var invitations = (await (await _admin.GetAsync($"/api/guilds/invitations/by-account/{_nils.Id}")).ReadResultAsync<List<AccountInvitation>>()).Result!;
        Assert.Equal((_guild.Id, "elsa"), (invitations.Single().GuildId, invitations.Single().InvitedByUsername));

        // In the guild, but playing a character of the other one.
        await AddToGuildAsync();
        Assert.Equal("other_character_needed", await CodeAsync(await JoinAsync(character.Id)));
    }

    [Fact]
    public async Task TheCharacter_MustBeOneTheCallerPlays()
    {
        await AddToGuildAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await JoinAsync(_elsasCharacter.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await JoinAsync("character-" + Guid.NewGuid().ToString())).StatusCode);

        // Asked before choosing one: what is missing, whatever else would be in the way.
        Assert.Equal("other_character_needed", await CodeAsync(await JoinAsync(null)));
    }

    [Fact]
    public async Task AMystery_HasToBeOwned()
    {
        await AddToGuildAsync();
        var character = await PlayAsync(_guild, _nils.Id, "Bo");
        var world = _factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<SessionsOptions>>().Value.Worlds.First(w => w.IsGuildCase);
        await _admin.PutAsync($"/api/accounts/{_elsa.Id}/mysteries/{world.MysteryId}", null);
        var session = world.GetSessionName(_guild.Id);
        _factory.GameLift.Activate(session);
        Assert.Equal(HttpStatusCode.OK, (await _elsa.Client.PostAsJsonAsync($"/api/sessions/worlds/{world.Id}/travel", new { characterId = _elsasCharacter.Id })).StatusCode);

        Assert.False((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        Assert.Equal("mystery_required", await CodeAsync(await JoinAsync(character.Id)));

        await _admin.PutAsync($"/api/accounts/{_nils.Id}/mysteries/{world.MysteryId}", null);
        Assert.True((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        Assert.Equal(HttpStatusCode.OK, (await JoinAsync(character.Id)).StatusCode);
    }

    [Fact]
    public async Task AFriendWhoLeft_OrIsHidden_IsNotInTheWorld()
    {
        await AddToGuildAsync();
        var character = await PlayAsync(_guild, _nils.Id, "Bo");

        // Hidden: nothing gives them away, except to whom they asked to come.
        await _elsa.Client.PutAsJsonAsync("/api/friends/status", new { status = "Invisible" });
        Assert.False((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        Assert.Equal("friend_not_in_world", await CodeAsync(await JoinAsync(character.Id)));
        await InviteAsync();
        Assert.Equal(HttpStatusCode.OK, (await JoinAsync(character.Id)).StatusCode);

        await _elsa.Client.PutAsJsonAsync("/api/friends/status", new { status = "Online" });
        var store = _factory.Services.GetRequiredService<ICharacterStore>();
        var elsas = (await store.GetAsync(_elsasCharacter.Id))!;
        elsas.LastLocation!.LeftAt = _factory.Clock.GetUtcNow().UtcDateTime;
        await store.UpdateAsync(elsas, elsas.Name);
        LetTheListNotice();
        await SyncAsync(_elsa.Client, "vaesen");
        Assert.False((await SyncAsync(_nils.Client)).Friends.Single().CanJoin);
        Assert.Equal("friend_not_in_world", await CodeAsync(await JoinAsync(character.Id)));
    }

    [Fact]
    public async Task AFullWorld_AndAnOldClient_AreSaidAsWhenEntering()
    {
        await AddToGuildAsync();
        var character = await PlayAsync(_guild, _nils.Id, "Bo");
        _factory.GameLift.FullSessions.Add($"gsess-{HubSession}");
        Assert.Equal("world_full", await CodeAsync(await JoinAsync(character.Id)));

        await _admin.PostAsJsonAsync("/api/game-version/Win64/releases", new { version = "9.0.0", required = true });
        _nils.Client.DefaultRequestHeaders.Add("X-Vaesen-Platform", "Win64");
        _nils.Client.DefaultRequestHeaders.Add("X-Vaesen-Version", "0.1.0");
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await JoinAsync(character.Id)).StatusCode);
    }
}
