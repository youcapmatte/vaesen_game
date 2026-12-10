using System.Net;
using System.Net.Http.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;

namespace Vaesen.Framework.Tests;

/// <summary>POST /api/identity/sign-in: the account of whoever the token belongs to.</summary>
public class SignInTests
{
    private const string SignIn = "/api/identity/sign-in";
    private const string Accounts = "/api/accounts";

    private static async Task<Account> SignInAsync(VaesenApiFactory factory, string subject)
    {
        var response = await factory.CreatePlayerClient(subject).PostAsync(SignIn, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadResultAsync<Account>()).Result!;
    }

    private static async Task<Account> CreateAsync(VaesenApiFactory factory, string username, string? email = null)
    {
        var response = await factory.CreateClient().PostAsJsonAsync(Accounts, new { username, email });
        return (await response.ReadResultAsync<Account>()).Result!;
    }

    [Fact]
    public async Task WithoutToken_IsUnauthorized()
    {
        await using var factory = new VaesenApiFactory();

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsync(SignIn, null)).StatusCode);
    }

    [Fact]
    public async Task FirstSignIn_MakesAccountNamedAfterTheAddress_AndLaterSignInsGiveTheSame()
    {
        await using var factory = new VaesenApiFactory();
        factory.Profiles.Set("auth0|1", "Linnea.Berg+vaesen@example.com");

        var first = await SignInAsync(factory, "auth0|1");
        var second = await SignInAsync(factory, "auth0|1");

        Assert.Equal("LinneaBergvaesen", first.Username);
        Assert.Equal("Linnea.Berg+vaesen@example.com", first.Email);
        Assert.Equal("auth0|1", first.Auth0UserId);
        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task FirstSignIn_WhenTheNameIsTaken_AddsDigits()
    {
        await using var factory = new VaesenApiFactory();
        await CreateAsync(factory, "linnea");
        factory.Profiles.Set("auth0|1", "linnea@example.com");

        var account = await SignInAsync(factory, "auth0|1");

        Assert.Matches("^linnea[0-9]{3,4}$", account.Username);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ab@example.com")]
    public async Task FirstSignIn_WithoutUsableAddress_MakesAccountWithGivenName(string? email)
    {
        await using var factory = new VaesenApiFactory();
        if (email is not null)
        {
            factory.Profiles.Set("auth0|1", email);
        }

        var account = await SignInAsync(factory, "auth0|1");

        Assert.StartsWith("player-", account.Username, StringComparison.Ordinal);
        Assert.Equal(email, account.Email);
    }

    [Fact]
    public async Task FirstSignIn_GetsTheAccountItsAddressWasSetAsideFor()
    {
        await using var factory = new VaesenApiFactory();
        var old = await CreateAsync(factory, "mattias");
        var set = await factory.CreateClient().PutAsJsonAsync($"{Accounts}/{old.Id}/email", new { email = "Mattias@Example.com" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        factory.Profiles.Set("auth0|1", "mattias@example.com");

        var account = await SignInAsync(factory, "auth0|1");

        Assert.Equal(old.Id, account.Id);
        Assert.Equal("mattias", account.Username);
        Assert.Equal("auth0|1", account.Auth0UserId);
        Assert.Equal(old.Id, (await SignInAsync(factory, "auth0|1")).Id);
    }

    [Fact]
    public async Task FirstSignIn_WithUnconfirmedAddress_DoesNotGetTheAccountSetAside()
    {
        await using var factory = new VaesenApiFactory();
        var old = await CreateAsync(factory, "mattias");
        await factory.CreateClient().PutAsJsonAsync($"{Accounts}/{old.Id}/email", new { email = "mattias@example.com" });
        factory.Profiles.Set("auth0|thief", "mattias@example.com", verified: false);

        var account = await SignInAsync(factory, "auth0|thief");

        Assert.NotEqual(old.Id, account.Id);
        var kept = (await (await factory.CreateClient().GetAsync($"{Accounts}/{old.Id}")).ReadResultAsync<Account>()).Result!;
        Assert.Null(kept.Auth0UserId);
    }

    [Fact]
    public async Task AccountSetAside_IsNotGivenToASecondPerson()
    {
        await using var factory = new VaesenApiFactory();
        var old = await CreateAsync(factory, "mattias");
        await factory.CreateClient().PutAsJsonAsync($"{Accounts}/{old.Id}/email", new { email = "mattias@example.com" });
        factory.Profiles.Set("auth0|1", "mattias@example.com");
        factory.Profiles.Set("google-oauth2|2", "mattias@example.com");
        await SignInAsync(factory, "auth0|1");

        var other = await SignInAsync(factory, "google-oauth2|2");

        Assert.NotEqual(old.Id, other.Id);
    }

    [Fact]
    public async Task SetEmail_ToAnAddressAnotherAccountHolds_IsConflict()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreateClient();
        var one = await CreateAsync(factory, "one");
        var two = await CreateAsync(factory, "two");
        await client.PutAsJsonAsync($"{Accounts}/{one.Id}/email", new { email = "same@example.com" });

        var response = await client.PutAsJsonAsync($"{Accounts}/{two.Id}/email", new { email = "SAME@example.com" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(AccountRepository.EmailTaken, (await response.ReadResultAsync<Account>()).ErrorCode);
    }

    [Fact]
    public async Task SetEmail_Again_FreesTheEarlierAddress()
    {
        await using var factory = new VaesenApiFactory();
        var client = factory.CreateClient();
        var one = await CreateAsync(factory, "one");
        var two = await CreateAsync(factory, "two");
        await client.PutAsJsonAsync($"{Accounts}/{one.Id}/email", new { email = "first@example.com" });
        await client.PutAsJsonAsync($"{Accounts}/{one.Id}/email", new { email = "second@example.com" });

        var response = await client.PutAsJsonAsync($"{Accounts}/{two.Id}/email", new { email = "first@example.com" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SetEmail_NotAnAddress_IsBadRequest()
    {
        await using var factory = new VaesenApiFactory();
        var one = await CreateAsync(factory, "one");

        var response = await factory.CreateClient().PutAsJsonAsync($"{Accounts}/{one.Id}/email", new { email = "nope" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
