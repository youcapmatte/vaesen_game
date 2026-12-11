using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.GameLift.Models;
using Vaesen.Framework.GameLift.Services;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

/// <summary>
/// Runs Vaesen.Api in-process (Development environment) with a fake GameLift, in-memory stores and a header-driven
/// auth scheme instead of Auth0. Pass useTestAuth: false to exercise the real token validation (dev login tokens).
/// </summary>
public sealed class VaesenApiFactory(bool useTestAuth = true) : WebApplicationFactory<Program>
{
    public FakeGameLiftGateway GameLift { get; } = new();

    public TestClock Clock { get; } = new();

    public FakePaymentProvider Payments { get; } = new();

    /// <summary>What the sign-in service says about each subject; a subject not in it has no profile.</summary>
    public FakePlayerProfiles Profiles { get; } = new();

    /// <summary>The sign-in service as the API may use it. A test that changes a sign-in puts its people in.</summary>
    public FakeIdentityProvider Identity { get; } = new();

    public FakeReportStorage Reports { get; } = new();

    public InMemoryDatabase Database { get; } = new();

    public HttpClient CreatePlayerClient(string subject = "auth0|player-1")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, subject);
        return client;
    }

    public HttpClient CreateMachineClient(string scope)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, "server-client-id@clients");
        client.DefaultRequestHeaders.Add(TestAuthHandler.GtyHeader, "client-credentials");
        client.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, scope);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IGameLiftGateway>(GameLift);
            services.AddSingleton<TimeProvider>(Clock);

            // No DynamoDB in endpoint tests: in-memory stores, and don't try to create the table.
            var database = Database;
            services.AddSingleton<IAccountStore>(database);
            services.AddSingleton<ICharacterStore>(database);
            services.AddSingleton<IGuildStore>(database);
            services.AddSingleton<IPurchaseStore>(database);
            services.AddSingleton<IPlayTermsStore>(database);
            services.AddSingleton<IFriendStore>(database);
            services.AddSingleton<IGiftStore>(database);
            services.AddSingleton<IProblemReportStore>(database);
            services.AddSingleton<Vaesen.Framework.Common.Services.IIdentityProvider>(Identity);
            services.AddSingleton<Vaesen.Framework.Common.Services.IReportStorage>(Reports);
            services.AddSingleton<Vaesen.Framework.Common.Services.IPaymentProvider>(Payments);
            services.AddSingleton<Vaesen.Framework.Common.Services.IPlayerProfileSource>(Profiles);
            services.AddSingleton<Vaesen.Framework.Mystery.Data.ICaseRunStore>(new InMemoryCaseRunStore());
            services.AddSingleton<IConfigStore<GameVersion>>(database);
            services.RemoveAll<IHostedService>();

            // The API's own placeholder appearance presets, whatever the game exported to appearance-presets.json.
            services.PostConfigure<CharacterOptions>(options => options.Appearance = new AppearanceOptions());

            if (!useTestAuth)
            {
                return;
            }

            services
                .AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultScheme = TestAuthHandler.SchemeName;
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });
        });
    }
}

public static class HttpResponseExtensions
{
    /// <summary>Reads the <see cref="ResultBase{T}"/> envelope every endpoint returns.</summary>
    public static async Task<ResultBase<T>> ReadResultAsync<T>(this HttpResponseMessage response) =>
        JsonConvert.DeserializeObject<ResultBase<T>>(await response.Content.ReadAsStringAsync())
        ?? throw new InvalidOperationException("Empty response body.");
}

public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string SubHeader = "X-Test-Sub";
    public const string GtyHeader = "X-Test-Gty";
    public const string ScopeHeader = "X-Test-Scope";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SubHeader, out var sub))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new("sub", sub.ToString()) };
        if (Request.Headers.TryGetValue(GtyHeader, out var gty))
        {
            claims.Add(new Claim("gty", gty.ToString()));
        }

        if (Request.Headers.TryGetValue(ScopeHeader, out var scope))
        {
            claims.Add(new Claim("scope", scope.ToString()));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}

public sealed class FakeGameLiftGateway : IGameLiftGateway
{
    public Dictionary<string, GameSessionInfo> SessionsByWorld { get; } = new();

    public HashSet<string> FullSessions { get; } = [];

    public List<WorldDefinition> CreatedWorlds { get; } = [];

    /// <summary>Game session names created, in order (e.g. "gyllencreutz-guild-...").</summary>
    public List<string> CreatedSessionNames { get; } = [];

    /// <summary>Sessions by game session name (a shared world's id, or "{worldId}-{guildId}" for a hub).</summary>
    public Task<GameSessionInfo?> FindWorldSessionAsync(string sessionName, CancellationToken cancellationToken) =>
        Task.FromResult(SessionsByWorld.GetValueOrDefault(sessionName));

    public Task<GameSessionInfo> CreateWorldSessionAsync(WorldDefinition world, string sessionName, string? guildId, CancellationToken cancellationToken)
    {
        CreatedWorlds.Add(world);
        CreatedSessionNames.Add(sessionName);
        var session = new GameSessionInfo($"gsess-{sessionName}", GameSessionState.Activating, null, null, 0);
        SessionsByWorld[sessionName] = session;
        return Task.FromResult(session);
    }

    /// <summary>Makes a session running, as if its server finished starting.</summary>
    public void Activate(string sessionName) =>
        SessionsByWorld[sessionName] = new GameSessionInfo($"gsess-{sessionName}", GameSessionState.Active, "10.0.0.5", null, 7777);

    public Task<PlayerSessionInfo?> CreatePlayerSessionAsync(string gameSessionId, string playerId, CancellationToken cancellationToken)
    {
        if (FullSessions.Contains(gameSessionId))
        {
            return Task.FromResult<PlayerSessionInfo?>(null);
        }

        var session = SessionsByWorld.Values.Single(s => s.GameSessionId == gameSessionId);
        return Task.FromResult<PlayerSessionInfo?>(
            new PlayerSessionInfo($"psess-{playerId}", session.IpAddress, session.DnsName, session.Port));
    }
}
