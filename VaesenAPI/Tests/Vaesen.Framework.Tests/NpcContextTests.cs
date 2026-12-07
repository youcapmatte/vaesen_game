using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Tests;

/// <summary>What an NPC of a case knows and may say, as the NPC director gets it from the API (api/npc).</summary>
public sealed class NpcContextTests : IAsyncLifetime
{
    private const string Miller = "npc-case-miller";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vaesen-npc-tests-" + Guid.NewGuid().ToString("N"));
    private VaesenApiFactory _factory = null!;
    private HttpClient _director = null!;
    private CasePacket _packet = null!;

    public async Task InitializeAsync()
    {
        _factory = new VaesenApiFactory();
        var app = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Mystery:CasePacketPath", Path.Combine(_folder, "cases"));
            builder.UseSetting("Mystery:WorldPath", Path.Combine(_folder, "worlds"));
        });
        _director = app.CreateClient();
        _director.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, "director-client-id@clients");
        _director.DefaultRequestHeaders.Add(TestAuthHandler.GtyHeader, "client-credentials");
        _director.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, Auth0Options.GameServerScope);

        _packet = JsonConvert.DeserializeObject<CasePacket>(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-case-forsby.json")))!;
        var saved = await app.Services.GetRequiredService<ICasePacketStore>().SaveAsync(new StoredCase { Packet = _packet });
        Assert.True(saved.Success, saved.ErrorMessage);
    }

    public Task DisposeAsync()
    {
        _factory.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }

        return Task.CompletedTask;
    }

    private Task<HttpResponseMessage> Ask(string characterId, object state) => _director.PostAsJsonAsync($"/api/npc/{characterId}/context", state);

    private object State(int trust = 0, params string[] knows) => new { societyId = _packet.SocietyId, mysteryId = _packet.MysteryId, trust, knownFactIds = knows };

    [Fact]
    public async Task The_director_gets_what_the_character_may_say_and_nothing_else()
    {
        // The miller tells what Wester said to him (f14) to someone he trusts who knows about the offering (f6).
        var said = _packet.FindFact("f14")!.Statement;

        var stranger = (await (await Ask(Miller, State())).ReadResultAsync<NpcContext>()).Result!;
        var trusted = (await (await Ask(Miller, State(2, "f1", "f2", "f3", "f6"))).ReadResultAsync<NpcContext>()).Result!;

        Assert.Equal("Per Holm", stranger.Name);
        Assert.DoesNotContain(said, stranger.Prefix + stranger.Dynamic, StringComparison.Ordinal);
        Assert.DoesNotContain(stranger.Facts, f => f.FactId == "f14");
        Assert.Contains(said, trusted.Dynamic, StringComparison.Ordinal);
        Assert.Contains(trusted.Facts, f => f.FactId == "f14" && f.Band == Bands.Open);
        // The part to cache is the same whatever the state of play.
        Assert.Equal(stranger.Prefix, trusted.Prefix);
        Assert.Contains("Per Holm", stranger.SttKeywords);
    }

    [Fact]
    public async Task The_answer_carries_no_reasons_or_warnings()
    {
        var json = await (await Ask(Miller, State())).Content.ReadAsStringAsync();

        // Why a fact is closed names its conditions; that stays in the engine's log.
        Assert.DoesNotContain("decisions", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("warnings", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("trust>=", json, StringComparison.Ordinal);
        // The names the director reads.
        Assert.All(new[] { "\"prefix\"", "\"dynamic\"", "\"facts\"", "\"factId\"", "\"band\"", "\"text\"", "\"sttKeywords\"" }, name => Assert.Contains(name, json, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unknown_case_or_character_is_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Ask("npc-nobody", State())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Ask(Miller, new { societyId = _packet.SocietyId, mysteryId = "mystery-none" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ask(Miller, new { })).StatusCode);
    }
}
