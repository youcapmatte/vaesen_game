using System.Net;
using Microsoft.AspNetCore.Hosting;
using Vaesen.Framework.Core.Middleware;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Tests;

public class AccessKeyTests
{
    private const string Key = "test-access-key";

    private static HttpClient CreateClient(VaesenApiFactory factory, string? sentKey)
    {
        var client = factory.WithWebHostBuilder(builder => builder.UseSetting("Access:Key", Key)).CreateClient();
        if (sentKey is not null)
        {
            client.DefaultRequestHeaders.Add(AccessKeyMiddleware.HeaderName, sentKey);
        }

        return client;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-key")]
    [InlineData("test-access-key-and-more")]
    public async Task WithAKeySet_RequestsWithoutIt_AreTurnedAway(string? sentKey)
    {
        await using var factory = new VaesenApiFactory();

        var response = await CreateClient(factory, sentKey).GetAsync("/api/game-version");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var result = await response.ReadResultAsync<object>();
        Assert.False(result.Success);
        Assert.Equal(AccessKeyMiddleware.ErrorCode, result.ErrorCode);
    }

    [Fact]
    public async Task WithAKeySet_RequestsWithIt_GoThrough()
    {
        await using var factory = new VaesenApiFactory();

        var response = await CreateClient(factory, Key).GetAsync("/api/game-version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WithAKeySet_HealthIsStillOpen_ForTheLoadBalancer()
    {
        await using var factory = new VaesenApiFactory();

        var response = await CreateClient(factory, sentKey: null).GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WithoutAKeySet_NothingIsAsked()
    {
        await using var factory = new VaesenApiFactory();

        var response = await factory.CreateClient().GetAsync("/api/game-version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
