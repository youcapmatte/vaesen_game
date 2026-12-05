using System.Net;
using System.Net.Http.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.Tests;

public class GameVersionTests
{
    private const string JoinTown = "/api/sessions/worlds/town/join";

    private static async Task<PlatformVersionInfo> ReleaseAsync(HttpClient client, string platform, string version, bool required = false, DateTime? releaseDate = null)
    {
        var response = await client.PostAsJsonAsync($"/api/game-version/{platform}/releases", new { version, required, releaseDate });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadResultAsync<PlatformVersionInfo>()).Result!;
    }

    private static HttpClient GameClient(VaesenApiFactory factory, string? platform, string? version)
    {
        var client = factory.CreatePlayerClient();
        if (platform is not null)
        {
            client.DefaultRequestHeaders.Add(ClientHeaders.Platform, platform);
        }

        if (version is not null)
        {
            client.DefaultRequestHeaders.Add(ClientHeaders.Version, version);
        }

        return client;
    }

    [Fact]
    public async Task Get_WithoutToken_ListsEveryPlatform_EvenWithNothingReleased()
    {
        await using var factory = new VaesenApiFactory();

        var response = await factory.CreateClient().GetAsync("/api/game-version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var info = (await response.ReadResultAsync<GameVersionInfo>()).Result!;
        Assert.Equal(["Win64", "Mac", "Linux"], info.Platforms.Select(p => p.Platform));
        Assert.All(info.Platforms, p =>
        {
            Assert.Null(p.Latest);
            Assert.Null(p.Minimum);
            Assert.Empty(p.Releases);
        });
    }

    [Fact]
    public async Task Releases_AreKeptPerPlatform_NewestFirst()
    {
        await using var factory = new VaesenApiFactory();
        var admin = factory.CreateClient();

        await ReleaseAsync(admin, "Win64", "0.9.0");
        await ReleaseAsync(admin, "Win64", "0.10.0");
        await ReleaseAsync(admin, "linux", "0.9.0");

        var windows = (await (await admin.GetAsync("/api/game-version/win64")).ReadResultAsync<PlatformVersionInfo>()).Result!;
        Assert.Equal("0.10.0", windows.Latest);
        Assert.Null(windows.Minimum);
        Assert.Equal(["0.10.0", "0.9.0"], windows.Releases.Select(r => r.Version));
        Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime, windows.Releases[0].ReleaseDate);

        var all = (await (await admin.GetAsync("/api/game-version")).ReadResultAsync<GameVersionInfo>()).Result!;
        Assert.Equal("0.9.0", all.Platforms.Single(p => p.Platform == "Linux").Latest);
        Assert.Null(all.Platforms.Single(p => p.Platform == "Mac").Latest);
    }

    [Fact]
    public async Task AddRelease_Twice_IsConflict()
    {
        await using var factory = new VaesenApiFactory();
        var admin = factory.CreateClient();
        await ReleaseAsync(admin, "Win64", "1.0.0");

        var response = await admin.PostAsJsonAsync("/api/game-version/Win64/releases", new { version = "1.0" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("PS5", "1.0.0", HttpStatusCode.NotFound)]
    [InlineData("Win64", "one", HttpStatusCode.BadRequest)]
    [InlineData("Win64", "", HttpStatusCode.BadRequest)]
    public async Task AddRelease_UnknownPlatformOrBadVersion_IsRefused(string platform, string version, HttpStatusCode expected)
    {
        await using var factory = new VaesenApiFactory();

        var response = await factory.CreateClient().PostAsJsonAsync($"/api/game-version/{platform}/releases", new { version });

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ScheduledRelease_CountsOnlyFromItsReleaseDate()
    {
        await using var factory = new VaesenApiFactory();
        var admin = factory.CreateClient();
        await ReleaseAsync(admin, "Win64", "1.0.0");
        var tomorrow = factory.Clock.GetUtcNow().UtcDateTime.AddDays(1);

        var scheduled = await ReleaseAsync(admin, "Win64", "1.1.0", required: true, releaseDate: tomorrow);
        Assert.Equal("1.0.0", scheduled.Latest);
        Assert.Null(scheduled.Minimum);
        Assert.Equal(HttpStatusCode.Accepted, (await GameClient(factory, "Win64", "1.0.0").PostAsync(JoinTown, null)).StatusCode);

        factory.Clock.Advance(TimeSpan.FromDays(2));

        var later = (await (await admin.GetAsync("/api/game-version/Win64")).ReadResultAsync<PlatformVersionInfo>()).Result!;
        Assert.Equal("1.1.0", later.Latest);
        Assert.Equal("1.1.0", later.Minimum);
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await GameClient(factory, "Win64", "1.0.0").PostAsync(JoinTown, null)).StatusCode);
    }

    [Fact]
    public async Task Join_WithClientOlderThanTheRequiredRelease_IsTurnedAway()
    {
        await using var factory = new VaesenApiFactory();
        var admin = factory.CreateClient();
        await ReleaseAsync(admin, "Win64", "1.0.0");
        await ReleaseAsync(admin, "Win64", "1.1.0", required: true);
        await ReleaseAsync(admin, "Win64", "1.2.0");
        await ReleaseAsync(admin, "Linux", "1.0.0");

        var old = await GameClient(factory, "Win64", "1.0.0").PostAsync(JoinTown, null);
        Assert.Equal(HttpStatusCode.UpgradeRequired, old.StatusCode);
        var refused = await old.ReadResultAsync<JoinWorldResponse>();
        Assert.Equal(ClientVersionCheck.UpdateRequired, refused.ErrorCode);
        Assert.Contains("1.1.0", refused.ErrorMessage);

        // At or above the minimum is fine; so is the latest not being installed yet.
        Assert.Equal(HttpStatusCode.Accepted, (await GameClient(factory, "Win64", "1.1.0").PostAsync(JoinTown, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await GameClient(factory, "win64", "1.2").PostAsync(JoinTown, null)).StatusCode);
        // Linux has no required release, so its 1.0.0 still gets in.
        Assert.Equal(HttpStatusCode.Accepted, (await GameClient(factory, "Linux", "1.0.0").PostAsync(JoinTown, null)).StatusCode);
        // A client that doesn't say what it is predates the check.
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await GameClient(factory, null, null).PostAsync(JoinTown, null)).StatusCode);
        Assert.Equal(HttpStatusCode.UpgradeRequired, (await GameClient(factory, "Win64", null).PostAsync(JoinTown, null)).StatusCode);
    }

    [Fact]
    public async Task Enter_WithOutdatedClient_IsTurnedAway()
    {
        await using var factory = new VaesenApiFactory();
        await ReleaseAsync(factory.CreateClient(), "Mac", "2.0.0", required: true);

        var response = await GameClient(factory, "Mac", "1.9.9").PostAsJsonAsync("/api/sessions/enter", new { characterId = "character-x" });

        Assert.Equal(HttpStatusCode.UpgradeRequired, response.StatusCode);
    }

    [Fact]
    public async Task WithdrawingARelease_FallsBackToThePreviousOne()
    {
        await using var factory = new VaesenApiFactory();
        var admin = factory.CreateClient();
        await ReleaseAsync(admin, "Win64", "1.0.0", required: true);
        await ReleaseAsync(admin, "Win64", "1.1.0", required: true);

        var response = await admin.PutAsJsonAsync("/api/game-version/Win64/releases/1.1.0", new { withdrawn = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var info = (await response.ReadResultAsync<PlatformVersionInfo>()).Result!;
        Assert.Equal("1.0.0", info.Latest);
        Assert.Equal("1.0.0", info.Minimum);
        Assert.True(info.Releases.Single(r => r.Version == "1.1.0").Withdrawn);
        Assert.Equal(HttpStatusCode.Accepted, (await GameClient(factory, "Win64", "1.0.0").PostAsync(JoinTown, null)).StatusCode);
    }

    [Fact]
    public async Task UpdateRelease_UnknownVersion_IsNotFound()
    {
        await using var factory = new VaesenApiFactory();

        var response = await factory.CreateClient().PutAsJsonAsync("/api/game-version/Win64/releases/9.9.9", new { required = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
