using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Services;

/// <summary>What the sign-in service knows about the person behind a token.</summary>
public sealed record PlayerProfile(string? Email, bool EmailVerified);

/// <summary>Asks the sign-in service who the caller is. A player's API token carries their id and nothing else.</summary>
public interface IPlayerProfileSource
{
    /// <summary>The profile of the caller of the request being handled, or null when it can't be had.</summary>
    Task<PlayerProfile?> GetAsync(string subject, CancellationToken cancellationToken = default);
}

/// <summary>
/// Auth0's /userinfo, called with the token the request came with. That works for a token asked for with the
/// "openid" scope (the launcher and the game both do); "email" adds the address.
/// </summary>
public sealed class Auth0PlayerProfileSource(
    HttpClient http,
    IHttpContextAccessor context,
    IOptions<Auth0Options> options,
    ILogger<Auth0PlayerProfileSource> logger) : IPlayerProfileSource
{
    public async Task<PlayerProfile?> GetAsync(string subject, CancellationToken cancellationToken = default)
    {
        var domain = options.Value.Domain;
        var header = context.HttpContext?.Request.Headers.Authorization.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(domain) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://{domain}/userinfo");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", header["Bearer ".Length..].Trim());
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Auth0 gave no profile for {Subject}: {Status}", subject, (int)response.StatusCode);
                return null;
            }

            var info = JsonConvert.DeserializeObject<UserInfo>(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            // The token and the profile must be of the same person.
            return info is null || !string.Equals(info.Subject, subject, StringComparison.Ordinal)
                ? null
                : new PlayerProfile(string.IsNullOrWhiteSpace(info.Email) ? null : info.Email.Trim(), info.EmailVerified);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(e, "Auth0 gave no profile for {Subject}", subject);
            return null;
        }
    }

    private sealed class UserInfo
    {
        [JsonProperty("sub")]
        public string? Subject { get; set; }

        [JsonProperty("email")]
        public string? Email { get; set; }

        [JsonProperty("email_verified")]
        public bool EmailVerified { get; set; }
    }
}
