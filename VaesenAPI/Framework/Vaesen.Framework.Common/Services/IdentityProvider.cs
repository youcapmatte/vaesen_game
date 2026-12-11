using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Services;

/// <summary>A person as the sign-in service has them.</summary>
public sealed record IdentityUser(string Id, string? Email, bool EmailVerified, bool TwoStep);

public enum PasswordCheck
{
    Right,
    Wrong,

    /// <summary>The sign-in service has had enough wrong ones for now, and did not look at this one.</summary>
    TooManyTries,
}

/// <summary>The sign-in service could not be asked, or gave an answer that makes no sense. The message never holds what was sent.</summary>
public sealed class IdentityProviderException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// What the API may do with a player's sign-in: check their password, and change or remove it. Auth0 in production, a
/// fake in tests. <see cref="IPlayerProfileSource"/> is the part that needs no rights: a player's own token.
/// </summary>
public interface IIdentityProvider
{
    /// <summary>False when the API was given no access (<see cref="Auth0ManagementOptions"/>): nothing else here may be called.</summary>
    bool IsConfigured { get; }

    /// <summary>The sign-in can ask for a second step. Turning that on without it would only look safe.</summary>
    bool HasTwoStep { get; }

    /// <summary>Null when there is no such person (any more).</summary>
    Task<IdentityUser?> GetUserAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Someone else has this e-mail address, confirmed or not.</summary>
    Task<bool> IsEmailTakenAsync(string email, string exceptUserId, CancellationToken cancellationToken = default);

    Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken cancellationToken = default);

    /// <summary>Changes the address, which is then unconfirmed, and has a link to confirm it sent there. False when someone else has it.</summary>
    Task<bool> SetEmailAsync(string userId, string email, CancellationToken cancellationToken = default);

    /// <summary>On: the sign-in asks for a code from now on. Off: it does not, and the authenticators are forgotten.</summary>
    Task SetTwoStepAsync(string userId, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Takes back what keeps the person signed in. A token handed out already works until it runs out.</summary>
    Task SignOutEverywhereAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>Removes the person from the sign-in service. One who is gone already is fine.</summary>
    Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Auth0, through its Management API and its token endpoint, as an application of the API's own
/// (Scripts/Aws/SetupAuth0Accounts.ps1 makes it and lists its rights). Passwords are passed on and never written
/// anywhere, and no answer of Auth0's is logged with them.
/// </summary>
public sealed class Auth0IdentityProvider(
    HttpClient http,
    IHttpContextAccessor context,
    IOptions<Auth0Options> options,
    TimeProvider timeProvider,
    ILogger<Auth0IdentityProvider> logger) : IIdentityProvider
{
    /// <summary>The name in the user's app_metadata that the post-login Action looks at (Scripts/Aws/Auth0/TwoStepSignIn.js).</summary>
    public const string TwoStepFlag = "two_step";

    private const int PageSize = 50;

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenUntil;

    private Auth0ManagementOptions Management => options.Value.Management;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.Domain)
        && !string.IsNullOrWhiteSpace(Management.ClientId)
        && !string.IsNullOrWhiteSpace(Management.ClientSecret);

    public bool HasTwoStep => IsConfigured && Management.TwoStep;

    public async Task<IdentityUser?> GetUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        var (status, body) = await ManageAsync(HttpMethod.Get,
            $"users/{Uri.EscapeDataString(userId)}?fields=user_id,email,email_verified,app_metadata&include_fields=true", null, cancellationToken).ConfigureAwait(false);
        return status switch
        {
            HttpStatusCode.OK => ToUser((JObject)body!),
            HttpStatusCode.NotFound => null,
            _ => throw Refused("reading a user", status, body),
        };
    }

    public async Task<bool> IsEmailTakenAsync(string email, string exceptUserId, CancellationToken cancellationToken = default)
    {
        // Auth0 keeps addresses in lowercase and compares them exactly.
        var (status, body) = await ManageAsync(HttpMethod.Get,
            $"users-by-email?fields=user_id&include_fields=true&email={Uri.EscapeDataString(email.ToLowerInvariant())}", null, cancellationToken).ConfigureAwait(false);
        return status == HttpStatusCode.OK
            ? ((JArray)body!).Any(user => user.Value<string>("user_id") is { } id && id != exceptUserId)
            : throw Refused("looking for an address", status, body);
    }

    public async Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{options.Value.Domain}/oauth/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "http://auth0.com/oauth/grant-type/password-realm",
                ["realm"] = Management.Connection,
                ["client_id"] = Management.ClientId!,
                ["client_secret"] = Management.ClientSecret!,
                ["username"] = email,
                ["password"] = password,
                ["scope"] = "openid",
            }),
        };

        // Auth0 counts wrong passwords per address. Without this every player would share the API's own, and one who
        // guesses would lock the others out. Auth0 believes it only from an application that is allowed to say so.
        if (CallerAddress() is { } address)
        {
            request.Headers.TryAddWithoutValidation("auth0-forwarded-for", address);
        }

        var (status, body) = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var error = (body as JObject)?.Value<string>("error");
        return (status, error) switch
        {
            (HttpStatusCode.OK, _) => PasswordCheck.Right,

            // It asks for the second step only after the first was right.
            (_, "mfa_required") => PasswordCheck.Right,
            (_, "invalid_grant" or "invalid_user_password") => PasswordCheck.Wrong,
            (HttpStatusCode.TooManyRequests, _) or (_, "too_many_attempts") => PasswordCheck.TooManyTries,
            _ => throw Refused("checking a password", status, body),
        };
    }

    public async Task<bool> SetEmailAsync(string userId, string email, CancellationToken cancellationToken = default)
    {
        var (status, body) = await ManageAsync(HttpMethod.Patch, $"users/{Uri.EscapeDataString(userId)}",
            new JObject
            {
                ["email"] = email,
                ["email_verified"] = false,
                ["verify_email"] = true,
                ["connection"] = Management.Connection,
                ["client_id"] = Management.ClientId,
            }, cancellationToken).ConfigureAwait(false);
        if (status == HttpStatusCode.OK)
        {
            return true;
        }

        // "The specified new email already exists": a 400 on some tenants, a 409 on others.
        return status == HttpStatusCode.Conflict
            || (status == HttpStatusCode.BadRequest && ((body as JObject)?.Value<string>("message") ?? "").Contains("already exists", StringComparison.OrdinalIgnoreCase))
            ? false
            : throw Refused("changing an address", status, body);
    }

    public async Task SetTwoStepAsync(string userId, bool enabled, CancellationToken cancellationToken = default)
    {
        var user = $"users/{Uri.EscapeDataString(userId)}";
        await ExpectAsync(HttpMethod.Patch, user, new JObject { ["app_metadata"] = new JObject { [TwoStepFlag] = enabled } }, "setting two-step sign-in", cancellationToken).ConfigureAwait(false);
        if (!enabled)
        {
            await ExpectAsync(HttpMethod.Delete, user + "/authentication-methods", null, "removing authenticators", cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SignOutEverywhereAsync(string userId, CancellationToken cancellationToken = default)
    {
        // The refresh tokens, by the way that every plan has: ending Auth0's sessions is only for its Enterprise plan.
        // Which of the two kinds an application has depends on its settings.
        foreach (var type in (string[])["refresh_token", "rotating_refresh_token"])
        {
            var ids = new List<string>();
            for (var page = 0; ; page++)
            {
                var (status, body) = await ManageAsync(HttpMethod.Get,
                    $"device-credentials?type={type}&fields=id&include_fields=true&per_page={PageSize}&page={page}&user_id={Uri.EscapeDataString(userId)}", null, cancellationToken).ConfigureAwait(false);
                if (status != HttpStatusCode.OK)
                {
                    throw Refused("listing sign-ins", status, body);
                }

                var found = ((JArray)body!).Select(credential => credential.Value<string>("id")).OfType<string>().ToList();
                ids.AddRange(found);
                if (found.Count < PageSize)
                {
                    break;
                }
            }

            foreach (var id in ids)
            {
                await ExpectAsync(HttpMethod.Delete, $"device-credentials/{Uri.EscapeDataString(id)}", null, "ending a sign-in", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default) =>
        ExpectAsync(HttpMethod.Delete, $"users/{Uri.EscapeDataString(userId)}", null, "deleting a user", cancellationToken);

    private static IdentityUser ToUser(JObject user) => new(
        user.Value<string>("user_id") ?? "",
        user.Value<string>("email"),
        user.Value<bool?>("email_verified") ?? false,
        (user["app_metadata"] as JObject)?.Value<bool?>(TwoStepFlag) ?? false);

    /// <summary>The player's own address: the last one in X-Forwarded-For is written by the load balancer, earlier ones by anyone.</summary>
    private string? CallerAddress()
    {
        var request = context.HttpContext;
        var last = request?.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return IPAddress.TryParse(last, out var forwarded) ? forwarded.ToString() : request?.Connection.RemoteIpAddress?.ToString();
    }

    /// <summary>A call that is to succeed. "Not found" is fine when something is being removed: then it is gone.</summary>
    private async Task ExpectAsync(HttpMethod method, string path, JObject? content, string doing, CancellationToken cancellationToken)
    {
        var (status, body) = await ManageAsync(method, path, content, cancellationToken).ConfigureAwait(false);
        if ((int)status is >= 200 and < 300 || (method == HttpMethod.Delete && status == HttpStatusCode.NotFound))
        {
            return;
        }

        throw Refused(doing, status, body);
    }

    private async Task<(HttpStatusCode Status, JToken? Body)> ManageAsync(HttpMethod method, string path, JObject? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, $"https://{options.Value.Domain}/api/v2/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(cancellationToken).ConfigureAwait(false));
        if (content is not null)
        {
            request.Content = new StringContent(content.ToString(Formatting.None), Encoding.UTF8, "application/json");
        }

        return await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (_token is not null && now < _tokenUntil)
            {
                return _token;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{options.Value.Domain}/oauth/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = Management.ClientId!,
                    ["client_secret"] = Management.ClientSecret!,
                    ["audience"] = $"https://{options.Value.Domain}/api/v2/",
                }),
            };
            var (status, body) = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (status != HttpStatusCode.OK || (body as JObject)?.Value<string>("access_token") is not { Length: > 0 } token)
            {
                throw Refused("asking for access", status, body);
            }

            _token = token;
            _tokenUntil = now.AddSeconds((((JObject)body).Value<double?>("expires_in") ?? 600) - 60);
            return token;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task<(HttpStatusCode Status, JToken? Body)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return (response.StatusCode, string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new IdentityProviderException("Could not reach Auth0.", e);
        }
    }

    /// <summary>Only Auth0's error code goes into the log: its sentences can name the person.</summary>
    private IdentityProviderException Refused(string doing, HttpStatusCode status, JToken? body)
    {
        var code = (body as JObject)?.Value<string>("errorCode") ?? (body as JObject)?.Value<string>("error") ?? "no error code";
        logger.LogError("Auth0 refused {Doing}: {Status} {Code}", doing, (int)status, code);
        return new IdentityProviderException($"Auth0 refused {doing} ({(int)status} {code}).");
    }
}
