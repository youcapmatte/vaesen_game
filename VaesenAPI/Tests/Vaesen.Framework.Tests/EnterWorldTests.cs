using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.Tests;

/// <summary>Entering the world after Play: guild hubs, returning to the last instance, and what game servers report.</summary>
public sealed class EnterWorldTests : IAsyncLifetime
{
    private const string Enter = "/api/sessions/enter";

    private VaesenApiFactory _factory = null!;
    private HttpClient _admin = null!;

    private Account _player = null!;
    private Guild _guild = null!;
    private Character _character = null!;
    private HttpClient _client = null!;

    private string HubSession => $"gyllencreutz-{_guild.Id}";

    public async Task InitializeAsync()
    {
        _factory = new VaesenApiFactory();
        _admin = _factory.CreateClient();

        _player = (await (await _admin.PostAsJsonAsync("/api/accounts", new { username = "Astrid" })).ReadResultAsync<Account>()).Result!;
        _guild = (await (await _admin.PostAsJsonAsync("/api/guilds", new { name = "Lantern Watch", createdByAccountId = _player.Id })).ReadResultAsync<Guild>()).Result!;
        _character = (await (await _admin.PostAsJsonAsync($"/api/guilds/{_guild.Id}/characters",
            new { firstName = "Ylva", lastName = "Falk", createdByAccountId = _player.Id })).ReadResultAsync<Character>()).Result!;
        await ClaimAsync(_player);

        // What the dev login gives the game: subject "dev|{accountId}".
        _client = _factory.CreatePlayerClient($"dev|{_player.Id}");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> ClaimAsync(Account account) =>
        _admin.PutAsJsonAsync($"/api/guilds/{_guild.Id}/characters/{_character.Id}/player", new { accountId = account.Id });

    private Task<HttpResponseMessage> EnterAsync() => _client.PostAsJsonAsync(Enter, new { characterId = _character.Id });

    private async Task<Character> GetCharacterAsync() =>
        (await (await _admin.GetAsync($"/api/characters/{_character.Id}")).ReadResultAsync<Character>()).Result!;

    private async Task SetLocationAsync(CharacterLocation location)
    {
        var store = _factory.Services.GetRequiredService<ICharacterStore>();
        var character = (await store.GetAsync(_character.Id))!;
        character.LastLocation = location;
        await store.UpdateAsync(character, character.Name);
    }

    [Fact]
    public async Task Enter_FirstTime_StartsTheGuildsHub()
    {
        var response = await EnterAsync();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(JoinWorldResponse.Starting, (await response.ReadResultAsync<JoinWorldResponse>()).Result!.Status);
        Assert.Equal([HubSession], _factory.GameLift.CreatedSessionNames);
    }

    [Fact]
    public async Task Enter_HubRunning_ReturnsConnectUrlAndRecordsLocation()
    {
        _factory.GameLift.Activate(HubSession);

        var response = await EnterAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var join = (await response.ReadResultAsync<JoinWorldResponse>()).Result!;
        Assert.Equal("gyllencreutz", join.WorldId);
        Assert.Equal(HubSession, join.Instance);
        Assert.Equal("/Game/Vaesen/Maps/L_Uppsala", join.Map);
        Assert.Equal($"10.0.0.5:7777?PlayerSessionId=psess-{_character.Id}", join.ConnectUrl);

        var location = (await GetCharacterAsync()).LastLocation!;
        Assert.Equal(HubSession, location.SessionName);
        Assert.Null(location.LeftAt);
    }

    [Fact]
    public async Task Enter_EachGuildGetsItsOwnHub()
    {
        var other = (await (await _admin.PostAsJsonAsync("/api/accounts", new { username = "Erik" })).ReadResultAsync<Account>()).Result!;
        var otherGuild = (await (await _admin.PostAsJsonAsync("/api/guilds", new { name = "Other Guild", createdByAccountId = other.Id })).ReadResultAsync<Guild>()).Result!;
        var otherCharacter = (await (await _admin.PostAsJsonAsync($"/api/guilds/{otherGuild.Id}/characters",
            new { firstName = "Erik", lastName = "Lind", createdByAccountId = other.Id })).ReadResultAsync<Character>()).Result!;
        await _admin.PutAsJsonAsync($"/api/guilds/{otherGuild.Id}/characters/{otherCharacter.Id}/player", new { accountId = other.Id });

        await EnterAsync();
        await _factory.CreatePlayerClient($"dev|{other.Id}").PostAsJsonAsync(Enter, new { characterId = otherCharacter.Id });

        Assert.Equal([HubSession, $"gyllencreutz-{otherGuild.Id}"], _factory.GameLift.CreatedSessionNames);
    }

    [Fact]
    public async Task Enter_LastInTheSharedTownOfBefore_GoesToTheGuildsOwnWorld()
    {
        // Uppsala was a world of its own, shared by everyone, until it became part of each guild's: a character last seen
        // there goes home, even while an old server still runs it.
        _factory.GameLift.Activate("uppsala");
        _factory.GameLift.Activate(HubSession);
        await SetLocationAsync(new CharacterLocation { WorldId = "uppsala", SessionName = "uppsala", EnteredAt = DateTime.UtcNow });

        var join = (await (await EnterAsync()).ReadResultAsync<JoinWorldResponse>()).Result!;

        Assert.Equal(HubSession, join.Instance);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync("/api/sessions/worlds/uppsala/travel", new { characterId = _character.Id })).StatusCode);
    }

    [Fact]
    public async Task Enter_WithoutTheClaim_IsForbidden()
    {
        await _admin.DeleteAsync($"/api/guilds/{_guild.Id}/characters/{_character.Id}/player");

        var response = await EnterAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Enter_JustLeftARunningInstance_GoesBackThere()
    {
        _factory.GameLift.Activate("town");
        await SetLocationAsync(new CharacterLocation { WorldId = "town", SessionName = "town", EnteredAt = DateTime.UtcNow, LeftAt = _factory.Clock.GetUtcNow().UtcDateTime });
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));

        var join = (await (await EnterAsync()).ReadResultAsync<JoinWorldResponse>()).Result!;

        Assert.Equal("town", join.Instance);
    }

    [Fact]
    public async Task Enter_LeftTooLongAgo_GoesToTheHub()
    {
        _factory.GameLift.Activate("town");
        _factory.GameLift.Activate(HubSession);
        await SetLocationAsync(new CharacterLocation { WorldId = "town", SessionName = "town", EnteredAt = DateTime.UtcNow, LeftAt = _factory.Clock.GetUtcNow().UtcDateTime });
        _factory.Clock.Advance(new SessionsOptions().ReturnWindow + TimeSpan.FromMinutes(1));

        var join = (await (await EnterAsync()).ReadResultAsync<JoinWorldResponse>()).Result!;

        Assert.Equal(HubSession, join.Instance);
    }

    [Fact]
    public async Task Enter_LastInstanceClosed_GoesToTheHub()
    {
        _factory.GameLift.Activate(HubSession);
        await SetLocationAsync(new CharacterLocation { WorldId = "town", SessionName = "town", EnteredAt = DateTime.UtcNow, LeftAt = _factory.Clock.GetUtcNow().UtcDateTime });

        var join = (await (await EnterAsync()).ReadResultAsync<JoinWorldResponse>()).Result!;

        Assert.Equal(HubSession, join.Instance);
    }

    [Fact]
    public async Task CharacterLeft_RecordsWhenAndFreesTheCharacter()
    {
        _factory.GameLift.Activate(HubSession);
        await EnterAsync();

        var response = await _admin.PostAsync($"/api/sessions/server/characters/{_character.Id}/left", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull((await GetCharacterAsync()).LastLocation!.LeftAt);
        var guild = (await (await _admin.GetAsync($"/api/guilds/{_guild.Id}")).ReadResultAsync<Guild>()).Result!;
        Assert.Null(guild.GetPlayerOf(_character.Id));
    }

    [Fact]
    public async Task Travel_TakesTheCharacterToAnotherWorld_AndALateLeaveFromTheOldOneChangesNothing()
    {
        _factory.GameLift.Activate(HubSession);
        await EnterAsync();
        _factory.GameLift.Activate("town");

        // The carriage: the character travels to a shared world, which becomes where it is.
        var travel = await _client.PostAsJsonAsync("/api/sessions/worlds/town/travel", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.OK, travel.StatusCode);
        Assert.Equal(("town", "town"), ((await GetCharacterAsync()).LastLocation!.WorldId, (await GetCharacterAsync()).LastLocation!.SessionName));

        // The hub's server then reports that the character left it. It is in the town by now: nothing changes.
        var late = await _admin.PostAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/left", new { sessionName = HubSession });
        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        Assert.Null((await GetCharacterAsync()).LastLocation!.LeftAt);
        var guild = (await (await _admin.GetAsync($"/api/guilds/{_guild.Id}")).ReadResultAsync<Guild>()).Result!;
        Assert.Equal(_player.Id, guild.GetPlayerOf(_character.Id));

        // When the town's own server reports it gone, it is gone.
        await _admin.PostAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/left", new { sessionName = "town" });
        Assert.NotNull((await GetCharacterAsync()).LastLocation!.LeftAt);

        // And the carriage home goes to the guild's own hub.
        await ClaimAsync(_player);
        var home = await _client.PostAsJsonAsync("/api/sessions/worlds/gyllencreutz/travel", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Equal(HubSession, (await GetCharacterAsync()).LastLocation!.SessionName);

        // Someone else's character cannot be taken anywhere, nor anyone to a world that is not there.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync("/api/sessions/worlds/no-such-world/travel", new { characterId = _character.Id })).StatusCode);
    }

    [Fact]
    public async Task Travel_ToTheLevelOfAMystery_NeedsThePlayerToOwnIt_AndGoesToTheGuildsOwnInstance()
    {
        const string Mystery = "mystery-fab4b607-d275-460c-bb12-215de2037fae";
        _factory.GameLift.Activate(HubSession);
        await EnterAsync();

        // Not bought: no carriage.
        var refused = await _client.PostAsJsonAsync("/api/sessions/worlds/gruvbo/travel", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("mystery_required", (await refused.ReadResultAsync<JoinWorldResponse>()).ErrorCode);
        Assert.DoesNotContain(_factory.GameLift.CreatedSessionNames, name => name.StartsWith("gruvbo", StringComparison.Ordinal));

        // Bought (twice is once): the carriage goes to the guild's own Gruvbo, not one shared with other guilds.
        await _admin.PutAsync($"/api/accounts/{_player.Id}/mysteries/{Mystery}", null);
        var bought = (await (await _admin.PutAsync($"/api/accounts/{_player.Id}/mysteries/{Mystery}", null)).ReadResultAsync<Account>()).Result!;
        Assert.Equal([Mystery], bought.OwnedMysteryIds);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsync($"/api/accounts/{_player.Id}/mysteries/not-a-mystery", null)).StatusCode);

        var starting = await _client.PostAsJsonAsync("/api/sessions/worlds/gruvbo/travel", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.Accepted, starting.StatusCode);
        Assert.Contains($"gruvbo-{_guild.Id}", _factory.GameLift.CreatedSessionNames);
        _factory.GameLift.Activate($"gruvbo-{_guild.Id}");
        var there = await _client.PostAsJsonAsync("/api/sessions/worlds/gruvbo/travel", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.OK, there.StatusCode);
        Assert.Equal($"gruvbo-{_guild.Id}", (await GetCharacterAsync()).LastLocation!.SessionName);

        // A guild's own world is not joined by its id alone.
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/sessions/worlds/gruvbo/join", null)).StatusCode);
    }

    [Fact]
    public async Task Injuries_SavedByTheServer_StayWithTheCharacter()
    {
        Assert.Null((await GetCharacterAsync()).Injuries);

        var path = $"/api/sessions/server/characters/{_character.Id}/injuries";
        var saved = await _admin.PutAsJsonAsync(path, new[]
        {
            new { injuryDefinitionId = "SprainLeg", location = "Injury.Location.Leg.Left", severity = "Minor", treated = true, bleeding = false, remainingHealTime = 4320.0, worsensIn = 0.0, permanent = false, appliedAtMysteryId = "Gruvbo" },
            new { injuryDefinitionId = "LostEye", location = "Injury.Location.Head", severity = "Permanent", treated = false, bleeding = false, remainingHealTime = 0.0, worsensIn = 0.0, permanent = true, appliedAtMysteryId = "Gruvbo" },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var joined = (await (await _admin.GetAsync($"/api/sessions/server/characters/{_character.Id}")).ReadResultAsync<Character>()).Result!;
        Assert.Equal(2, joined.Injuries!.Count);
        Assert.Equal(("SprainLeg", "Injury.Location.Leg.Left", true, 4320.0), (joined.Injuries[0].InjuryDefinitionId, joined.Injuries[0].Location, joined.Injuries[0].Treated, joined.Injuries[0].RemainingHealTime));
        Assert.True(joined.Injuries[1].Permanent);
        Assert.NotNull(joined.InjuriesSavedAt);

        // Healed: none left. Nonsense is refused, and so is a character that is not there.
        await _admin.PutAsJsonAsync(path, Array.Empty<object>());
        Assert.Null((await GetCharacterAsync()).Injuries);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync(path, new[] { new { injuryDefinitionId = "", remainingHealTime = 1.0 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync(path, new[] { new { injuryDefinitionId = "Cut", remainingHealTime = -1.0 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PutAsJsonAsync("/api/sessions/server/characters/character-00000000-0000-0000-0000-000000000000/injuries", Array.Empty<object>())).StatusCode);

        // The rule log takes a batch and keeps nothing on the character.
        var logged = await _admin.PostAsJsonAsync("/api/sessions/server/rule-log", new { entries = new[] { new { type = "check", success = true, margin = 12 } } });
        Assert.Equal(HttpStatusCode.OK, logged.StatusCode);
    }

    [Fact]
    public async Task Inventory_SavedByTheServer_IsThereWhenTheCharacterJoinsAgain()
    {
        // A character that has never played has none saved: the game gives it what a new character gets.
        Assert.Null((await GetCharacterAsync()).Inventory);

        var saved = await _admin.PutAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/inventory", new
        {
            carried = new object[]
            {
                new { item = "/Game/Items/BP_Item_LampOil.BP_Item_LampOil_C", quantity = 2 },
                new { item = "/Game/Items/BP_Item_HerbPouch.BP_Item_HerbPouch_C", quantity = 1, contents = new[] { new { item = "/Game/Items/BP_Item_Yarrow.BP_Item_Yarrow_C", quantity = 5 } } },
            },
            equipped = new[] { new { slot = "MainHand", item = "/Game/Items/BP_Item_Lantern.BP_Item_Lantern_C" } },
            quickSlots = new string?[] { "/Game/Items/BP_Item_LampOil.BP_Item_LampOil_C", null },
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        // What the server reads when the character joins a world.
        var joined = (await (await _admin.GetAsync($"/api/sessions/server/characters/{_character.Id}")).ReadResultAsync<Character>()).Result!;
        Assert.Equal(2, joined.Inventory!.Carried[0].Quantity);
        Assert.Equal(5, joined.Inventory.Carried[1].Contents![0].Quantity);
        Assert.Equal(("MainHand", "/Game/Items/BP_Item_Lantern.BP_Item_Lantern_C"), (joined.Inventory.Equipped[0].Slot, joined.Inventory.Equipped[0].Item));
        Assert.Equal(new string?[] { "/Game/Items/BP_Item_LampOil.BP_Item_LampOil_C", null }, joined.Inventory.QuickSlots);

        // Saving again replaces it, an empty inventory included; saving does not disturb where the character is.
        _factory.GameLift.Activate(HubSession);
        await EnterAsync();
        await _admin.PutAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/inventory", new { carried = Array.Empty<object>() });
        var after = await GetCharacterAsync();
        Assert.Empty(after.Inventory!.Carried);
        Assert.Equal(HubSession, after.LastLocation!.SessionName);

        // Nonsense is refused, and so is a character that is not there.
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/inventory", new { carried = new[] { new { item = "", quantity = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PutAsJsonAsync("/api/sessions/server/characters/character-00000000-0000-0000-0000-000000000000/inventory", new { carried = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task Heartbeat_KeepsTheClaim()
    {
        var other = (await (await _admin.PostAsJsonAsync("/api/accounts", new { username = "Johan" })).ReadResultAsync<Account>()).Result!;
        await _admin.PostAsJsonAsync($"/api/guilds/{_guild.Id}/members", new { accountId = other.Id });
        var timeout = new GuildOptions().CharacterClaimTimeout;

        _factory.Clock.Advance(timeout - TimeSpan.FromMinutes(1));
        await _admin.PostAsJsonAsync("/api/sessions/server/heartbeat", new { characterIds = new[] { _character.Id } });
        _factory.Clock.Advance(TimeSpan.FromMinutes(2));

        var response = await ClaimAsync(other);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(GuildService.CharacterTaken, (await response.ReadResultAsync<Guild>()).ErrorCode);
    }
}
