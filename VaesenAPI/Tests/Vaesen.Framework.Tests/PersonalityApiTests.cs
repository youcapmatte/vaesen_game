using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Api;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Personalities;

namespace Vaesen.Framework.Tests;

/// <summary>api/personalities: for services that make people, and no one else. Only ready-made words here: no model calls.</summary>
public sealed class PersonalityApiTests : IDisposable
{
    private readonly VaesenApiFactory _factory = new();
    private readonly HttpClient _service;

    public PersonalityApiTests()
    {
        _service = _factory.CreateClient();
        _service.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, "director-client-id@clients");
        _service.DefaultRequestHeaders.Add(TestAuthHandler.GtyHeader, "client-credentials");
        _service.DefaultRequestHeaders.Add(TestAuthHandler.ScopeHeader, Auth0Options.GameServerScope);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task A_service_gets_a_personality_back()
    {
        var response = await _service.PostAsJsonAsync("/api/personalities", new { role = "the father", age = 48, presets = new[] { "aggressive", "heavyDrinker" }, seed = 4 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sheet = (await response.ReadResultAsync<PersonalitySheet>()).Result!;
        Assert.Equal(["aggressive", "heavyDrinker"], sheet.Presets);
        Assert.Equal(15, sheet.Facets.Count);
        Assert.InRange(sheet.Facets[Facets.Volatility], 4, 5);
        Assert.NotEmpty(sheet.Habits);

        var many = await _service.PostAsJsonAsync("/api/personalities/batch", new[] { new { id = "a" }, new { id = "b" } });
        Assert.Equal(["a", "b"], (await many.ReadResultAsync<Dictionary<string, PersonalitySheet>>()).Result!.Keys.Order());
        Assert.Contains("manipulative", await _service.GetStringAsync("/api/personalities/presets"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_cannot_be_one_person_is_a_bad_request()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _service.PostAsJsonAsync("/api/personalities", new { presets = new[] { "timid", "aggressive" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _service.PostAsJsonAsync("/api/personalities/batch", new[] { new { id = "" } })).StatusCode);
    }

    [Fact]
    public void Only_the_projects_own_servers_may_ask()
    {
        // The policy is open in Development, which these tests run in, so it is the rule itself that is checked.
        var rule = Assert.Single(typeof(PersonalityController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal(Policies.GameServer, rule.Policy);
        Assert.DoesNotContain(typeof(PersonalityController).GetMethods(), m => m.IsDefined(typeof(AllowAnonymousAttribute), true));
    }
}
