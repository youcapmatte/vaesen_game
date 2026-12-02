using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json.Linq;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Voice.Models;

namespace Vaesen.Framework.Tests;

/// <summary>In-game voice: a player gets a LiveKit token for the room of the instance their character is in.</summary>
public sealed class VoiceTests : IAsyncLifetime
{
    private const string Join = "/api/voice/join";

    // The local LiveKit server's key (appsettings.Development.json, VaesenAPI/livekit.yaml).
    private const string ApiKey = "vaesen-dev";
    private const string ApiSecret = "vaesen-local-livekit-secret-not-a-secret";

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
        await _admin.PutAsJsonAsync($"/api/guilds/{_guild.Id}/characters/{_character.Id}/player", new { accountId = _player.Id });

        _client = _factory.CreatePlayerClient($"dev|{_player.Id}");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task EnterHubAsync()
    {
        _factory.GameLift.Activate(HubSession);
        var response = await _client.PostAsJsonAsync("/api/sessions/enter", new { characterId = _character.Id });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<HttpResponseMessage> JoinAsync(HttpClient? client = null) =>
        (client ?? _client).PostAsJsonAsync(Join, new { characterId = _character.Id });

    [Fact]
    public async Task Join_InAWorld_GivesATokenForThatInstancesRoomAsTheCharacter()
    {
        await EnterHubAsync();

        var response = await JoinAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var join = (await response.ReadResultAsync<VoiceJoin>()).Result!;
        Assert.Equal("ws://127.0.0.1:7880", join.Url);
        Assert.Equal(HubSession, join.Room);
        Assert.Equal(_character.Id, join.Identity);

        // LiveKit accepts it: signed with the API secret, issued by the API key, and good for this room only.
        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(join.Token, new TokenValidationParameters
        {
            ValidIssuer = ApiKey,
            ValidateAudience = false,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiSecret)),
            LifetimeValidator = (notBefore, expires, _, _) =>
                notBefore <= _factory.Clock.GetUtcNow().UtcDateTime && expires > _factory.Clock.GetUtcNow().UtcDateTime,
        });
        Assert.True(validation.IsValid, validation.Exception?.Message);

        var token = new JsonWebToken(join.Token);
        Assert.Equal(_character.Id, token.Subject);
        Assert.Equal(_character.Name, token.GetClaim("name").Value);
        var grants = JObject.Parse(token.GetClaim("video").Value);
        Assert.Equal(HubSession, (string?)grants["room"]);
        Assert.True((bool)grants["roomJoin"]!);
        Assert.True((bool)grants["canPublish"]!);
        Assert.True((bool)grants["canSubscribe"]!);
        Assert.Null(grants["roomAdmin"]);
    }

    [Fact]
    public async Task Join_NotInAWorld_IsAConflict()
    {
        var response = await JoinAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("not_in_world", (await response.ReadResultAsync<VoiceJoin>()).ErrorCode);
    }

    [Fact]
    public async Task Join_AfterLeavingTheWorld_IsRefusedUntilEnteringAgain()
    {
        await EnterHubAsync();
        var server = _factory.CreateMachineClient(Vaesen.Framework.Core.Security.Auth0Options.GameServerScope);
        var left = await server.PostAsJsonAsync($"/api/sessions/server/characters/{_character.Id}/left", new { });
        Assert.True(left.IsSuccessStatusCode, $"left: {(int)left.StatusCode}");

        // Leaving frees the character, so its player no longer holds it...
        Assert.Equal(HttpStatusCode.Forbidden, (await JoinAsync()).StatusCode);

        // ...and pressing Play again isn't being in the world yet.
        await _admin.PutAsJsonAsync($"/api/guilds/{_guild.Id}/characters/{_character.Id}/player", new { accountId = _player.Id });
        var response = await JoinAsync();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Join_SomeoneElsesCharacter_IsForbidden()
    {
        await EnterHubAsync();
        var other = (await (await _admin.PostAsJsonAsync("/api/accounts", new { username = "Erik" })).ReadResultAsync<Account>()).Result!;

        var response = await JoinAsync(_factory.CreatePlayerClient($"dev|{other.Id}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Join_UnknownCharacter_IsNotFound()
    {
        var response = await _client.PostAsJsonAsync(Join, new { characterId = $"character-{Guid.NewGuid()}" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Join_VoiceNotSetUp_IsUnavailable()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.PostConfigure<VoiceOptions>(options => options.Url = "")));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, $"dev|{_player.Id}");

        var response = await client.PostAsJsonAsync(Join, new { characterId = _character.Id });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("voice_not_configured", (await response.ReadResultAsync<VoiceJoin>()).ErrorCode);
    }
}
