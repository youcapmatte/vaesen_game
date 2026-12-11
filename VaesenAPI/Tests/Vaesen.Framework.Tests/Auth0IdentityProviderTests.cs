using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

/// <summary>The Auth0 client against a stand-in for Auth0: what it sends, and what it makes of the answers.</summary>
public class Auth0IdentityProviderTests
{
    private const string User = "auth0|elsa";
    private const string UserPath = "/api/v2/users/auth0%7Celsa";

    private sealed class StubAuth0 : HttpMessageHandler
    {
        public List<(string Request, string Body, string? Address)> Requests { get; } = [];

        public Func<string, string, (HttpStatusCode, string)> Answer { get; set; } = (_, _) => (HttpStatusCode.OK, "{}");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var line = $"{request.Method} {request.RequestUri!.PathAndQuery}";
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((line, body, request.Headers.TryGetValues("auth0-forwarded-for", out var from) ? from.Single() : null));
            if (body.Contains("client_credentials", StringComparison.Ordinal))
            {
                return new HttpResponseMessage { Content = new StringContent("""{"access_token":"management","expires_in":86400}""") };
            }

            if (line.Contains("/api/v2/", StringComparison.Ordinal))
            {
                Assert.Equal("Bearer management", request.Headers.Authorization?.ToString());
            }

            var (status, answer) = Answer(line, body);
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }

    private static (Auth0IdentityProvider Provider, StubAuth0 Auth0) Create(string? secret = "a-secret")
    {
        var auth0 = new StubAuth0();
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4, 203.0.113.9";
        var options = Options.Create(new Auth0Options
        {
            Domain = "tenant.test",
            Management = new Auth0ManagementOptions { ClientId = "client", ClientSecret = secret },
        });
        return (new Auth0IdentityProvider(new HttpClient(auth0), new HttpContextAccessor { HttpContext = context }, options, new TestClock(), NullLogger<Auth0IdentityProvider>.Instance), auth0);
    }

    [Fact]
    public void WithoutASecret_ItIsNotConfigured()
    {
        Assert.False(Create(secret: "").Provider.IsConfigured);
        Assert.True(Create().Provider.IsConfigured);
    }

    [Theory]
    [InlineData(200, """{"access_token":"x"}""", PasswordCheck.Right)]
    [InlineData(403, """{"error":"mfa_required","mfa_token":"x"}""", PasswordCheck.Right)]
    [InlineData(403, """{"error":"invalid_grant","error_description":"Wrong email or password."}""", PasswordCheck.Wrong)]
    [InlineData(429, """{"error":"too_many_attempts"}""", PasswordCheck.TooManyTries)]
    public async Task APassword_IsCheckedByPasswordGrant_FromThePlayersOwnAddress(int status, string answer, PasswordCheck expected)
    {
        var (provider, auth0) = Create();
        auth0.Answer = (_, _) => ((HttpStatusCode)status, answer);

        Assert.Equal(expected, await provider.CheckPasswordAsync("elsa@example.test", "p&ss wörd"));

        var request = Assert.Single(auth0.Requests);
        Assert.Equal(("POST /oauth/token", "203.0.113.9"), (request.Request, request.Address));
        Assert.Contains("password-realm", request.Body);
        Assert.Contains("password=p%26ss+w%C3%B6rd", request.Body);
    }

    [Fact]
    public async Task AnAnswerThatIsNoAnswer_IsAFailure_ThatDoesNotSayWhatWasSent()
    {
        var (provider, auth0) = Create();
        auth0.Answer = (_, _) => (HttpStatusCode.Forbidden, """{"error":"unauthorized_client","error_description":"elsa@example.test may not"}""");

        var failure = await Assert.ThrowsAsync<IdentityProviderException>(() => provider.CheckPasswordAsync("elsa@example.test", "hunter2"));

        Assert.Contains("unauthorized_client", failure.Message);
        Assert.DoesNotContain("elsa", failure.Message);
        Assert.DoesNotContain("hunter2", failure.ToString());
        auth0.Answer = (_, _) => (HttpStatusCode.BadGateway, "<html>");
        await Assert.ThrowsAsync<IdentityProviderException>(() => provider.GetUserAsync(User));
    }

    [Fact]
    public async Task AUser_IsReadWithTheTwoStepFlag_AndTheAccessIsAskedForOnce()
    {
        var (provider, auth0) = Create();
        auth0.Answer = (_, _) => (HttpStatusCode.OK, """{"user_id":"auth0|elsa","email":"elsa@example.test","email_verified":true,"app_metadata":{"two_step":true}}""");

        Assert.Equal(new IdentityUser(User, "elsa@example.test", true, true), await provider.GetUserAsync(User));
        auth0.Answer = (_, _) => (HttpStatusCode.NotFound, """{"errorCode":"inexistent_user"}""");
        Assert.Null(await provider.GetUserAsync(User));

        Assert.Equal(1, auth0.Requests.Count(r => r.Request == "POST /oauth/token"));
        Assert.StartsWith($"GET {UserPath}?", auth0.Requests[1].Request);
    }

    [Fact]
    public async Task AnotherAddress_IsUnconfirmed_AndMailedALink()
    {
        var (provider, auth0) = Create();

        Assert.True(await provider.SetEmailAsync(User, "new@example.test"));

        Assert.Equal("PATCH " + UserPath, auth0.Requests[^1].Request);
        var sent = JObject.Parse(auth0.Requests[^1].Body);
        Assert.Equal(("new@example.test", false, true, "client"),
            (sent.Value<string>("email"), sent.Value<bool>("email_verified"), sent.Value<bool>("verify_email"), sent.Value<string>("client_id")));

        auth0.Answer = (_, _) => (HttpStatusCode.BadRequest, """{"message":"The specified new email already exists"}""");
        Assert.False(await provider.SetEmailAsync(User, "taken@example.test"));
    }

    [Fact]
    public async Task TwoStepOff_ForgetsTheAuthenticators()
    {
        var (provider, auth0) = Create();

        await provider.SetTwoStepAsync(User, true);
        Assert.Equal("""{"app_metadata":{"two_step":true}}""", auth0.Requests[^1].Body);
        await provider.SetTwoStepAsync(User, false);

        Assert.Equal(["PATCH " + UserPath, "PATCH " + UserPath, $"DELETE {UserPath}/authentication-methods"],
            auth0.Requests.Skip(1).Select(r => r.Request));
    }

    [Fact]
    public async Task SigningOutEverywhere_TakesBackEveryRefreshToken_OfBothKinds()
    {
        var (provider, auth0) = Create();
        auth0.Answer = (line, _) => line.Contains("type=refresh_token&", StringComparison.Ordinal) && line.Contains("&page=0&", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, "[" + string.Join(',', Enumerable.Range(0, 50).Select(i => $$"""{"id":"a{{i}}"}""")) + "]")
            : line.StartsWith("GET", StringComparison.Ordinal) ? (HttpStatusCode.OK, """[{"id":"last"}]""")
            : (HttpStatusCode.NoContent, "");

        await provider.SignOutEverywhereAsync(User);

        Assert.Equal(52, auth0.Requests.Count(r => r.Request.StartsWith("DELETE /api/v2/device-credentials/", StringComparison.Ordinal)));
        Assert.Equal(3, auth0.Requests.Count(r => r.Request.StartsWith("GET /api/v2/device-credentials?", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task DeletingSomeoneWhoIsGone_IsFine()
    {
        var (provider, auth0) = Create();
        auth0.Answer = (_, _) => (HttpStatusCode.NotFound, "{}");

        await provider.DeleteUserAsync(User);

        Assert.Equal("DELETE " + UserPath, auth0.Requests[^1].Request);
    }
}
