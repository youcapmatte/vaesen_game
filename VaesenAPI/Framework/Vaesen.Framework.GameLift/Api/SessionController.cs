using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.GameLift.Models;
using Vaesen.Framework.GameLift.Services;

namespace Vaesen.Framework.GameLift.Api;

/// <summary>Worlds and getting into them via Amazon GameLift.</summary>
[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/sessions")]
public sealed class SessionController : ControllerBase
{
    private const int StartingRetryAfterSeconds = 2;

    /// <summary>Subject prefix of dev login tokens: "dev|{accountId}".</summary>
    private const string DevSubjectPrefix = "dev|";

    private readonly WorldSessionService _sessions;
    private readonly IAccountStore _accounts;
    private readonly IGameVersionService _versions;
    private readonly IPlayTermsService _terms;

    public SessionController(WorldSessionService sessions, IAccountStore accounts, IGameVersionService versions, IPlayTermsService terms)
    {
        _sessions = sessions;
        _accounts = accounts;
        _versions = versions;
        _terms = terms;
    }

    [HttpGet("worlds")]
    public ActionResult<ResultBase<IReadOnlyList<WorldSummary>>> Worlds()
    {
        IReadOnlyList<WorldSummary> worlds = _sessions.Worlds
            .Select(w => new WorldSummary { Id = w.Id, DisplayName = w.DisplayName })
            .ToList();
        return Ok(new ResultBase<IReadOnlyList<WorldSummary>>().Ok(worlds));
    }

    /// <summary>
    /// Gets the player into a shared world: 200 "ready" with a connect URL, 202 "starting" (retry after Retry-After
    /// seconds), 409 world full, 403 no active subscription, 404 unknown world, 426 the client must be updated first.
    /// </summary>
    [HttpPost("worlds/{worldId}/join")]
    public async Task<ActionResult<ResultBase<JoinWorldResponse>>> Join([FromRoute] string worldId, CancellationToken cancellationToken)
    {
        if (await RequireUpdateAsync(cancellationToken).ConfigureAwait(false) is { } updateRequired)
        {
            return updateRequired;
        }

        var result = await _sessions.JoinAsync(worldId, User.GetSubject(), cancellationToken).ConfigureAwait(false);
        return ToResponse(result, $"Unknown world '{worldId}'.");
    }

    /// <summary>
    /// Takes the character the player is playing to a shared world by its id (the carriage from the hub to a case's
    /// level). Same answers as join; the world becomes where the character is, and so its voice room. The level of a
    /// mystery is the guild's own instance, and 403 "mystery_required" for a player who has not bought the mystery.
    /// </summary>
    [HttpPost("worlds/{worldId}/travel")]
    public async Task<ActionResult<ResultBase<JoinWorldResponse>>> Travel([FromRoute] string worldId, [FromBody] EnterWorldRequest? request, CancellationToken cancellationToken)
    {
        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        if (accountId is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ResultBase<JoinWorldResponse>().Fail("No account for this sign-in.", ErrorCodes.Forbidden));
        }

        var characterId = request?.CharacterId ?? User.FindFirst("character")?.Value ?? "";
        var result = await _sessions.TravelAsync(accountId, characterId, worldId, cancellationToken).ConfigureAwait(false);
        return ToResponse(result, $"Unknown world '{worldId}', or character not found.");
    }

    /// <summary>
    /// Puts the character the player just claimed (Play) into the world: back into the instance it just left if that's
    /// still running, else its guild's hub. Same answers as join; 403 if the caller doesn't hold the character's claim, or
    /// has terms for playing left to accept ("play_terms_required").
    /// </summary>
    [HttpPost("enter")]
    public async Task<ActionResult<ResultBase<JoinWorldResponse>>> Enter([FromBody] EnterWorldRequest? request, CancellationToken cancellationToken)
    {
        if (await RequireUpdateAsync(cancellationToken).ConfigureAwait(false) is { } updateRequired)
        {
            return updateRequired;
        }

        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        if (accountId is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ResultBase<JoinWorldResponse>().Fail("No account for this sign-in.", ErrorCodes.Forbidden));
        }

        // Only on the way in: terms published while someone plays wait for the next time (travel does not ask).
        if (await _accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false) is { } account
            && await RequireTermsAsync(account, cancellationToken).ConfigureAwait(false) is { } termsRequired)
        {
            return termsRequired;
        }

        // The dev login token for a character carries it; an explicit one in the body wins.
        var characterId = request?.CharacterId ?? User.FindFirst("character")?.Value ?? "";
        var result = await _sessions.EnterWorldAsync(accountId, characterId, cancellationToken).ConfigureAwait(false);
        return ToResponse(result, "Character not found.");
    }

    /// <summary>
    /// Takes the character the player just claimed (Play) to where a friend is, instead of entering: what the launcher's
    /// "Join" leads to (the game's -JoinFriend). Same answers as enter and travel, and these codes, after which the
    /// player enters the world as usual: "not_friends"; "friend_not_in_world"; "other_character_needed" (409) when the
    /// friend is in the world of another guild of the caller's; "character_needed" when no character was sent (the game
    /// asks so before one is chosen, to say at once what is in the way); "guild_required" when the caller is not in that guild,
    /// or "guild_invitation_sent" when there is an invitation to it now.
    /// </summary>
    [HttpPost("friends/{friendAccountId}/join")]
    public async Task<ActionResult<ResultBase<JoinWorldResponse>>> JoinFriend(
        [FromRoute] string friendAccountId, [FromBody] EnterWorldRequest? request, CancellationToken cancellationToken)
    {
        if (await RequireUpdateAsync(cancellationToken).ConfigureAwait(false) is { } updateRequired)
        {
            return updateRequired;
        }

        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        if (accountId is null || await _accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ResultBase<JoinWorldResponse>().Fail("No account for this sign-in.", ErrorCodes.Forbidden));
        }

        if (await RequireTermsAsync(account, cancellationToken).ConfigureAwait(false) is { } termsRequired)
        {
            return termsRequired;
        }

        var characterId = request?.CharacterId ?? User.FindFirst("character")?.Value ?? "";
        var result = await _sessions.JoinFriendAsync(account, friendAccountId, characterId, cancellationToken).ConfigureAwait(false);
        return ToResponse(result, "Character not found.");
    }

    /// <summary>403 "play_terms_required" when the account has terms for playing left to accept; null when it may go on.</summary>
    private async Task<ObjectResult?> RequireTermsAsync(Account account, CancellationToken cancellationToken) =>
        (await _terms.GetPendingAsync(account, cancellationToken).ConfigureAwait(false)).Count == 0
            ? null
            : StatusCode(StatusCodes.Status403Forbidden, new ResultBase<JoinWorldResponse>().Fail(PlayTermsService.TermsRequiredMessage, PlayTermsService.TermsRequired));

    /// <summary>
    /// 426 "update_required" when the client (its X-Vaesen-Platform and X-Vaesen-Version headers) is older than the
    /// platform's minimum version; null when it may go on.
    /// </summary>
    private async Task<ObjectResult?> RequireUpdateAsync(CancellationToken cancellationToken)
    {
        var check = await _versions.CheckClientAsync(
            Request.Headers[ClientHeaders.Platform].ToString(),
            Request.Headers[ClientHeaders.Version].ToString(),
            cancellationToken).ConfigureAwait(false);
        return check.Allowed
            ? null
            : StatusCode(StatusCodes.Status426UpgradeRequired, new ResultBase<JoinWorldResponse>().Fail(check.Message, ClientVersionCheck.UpdateRequired));
    }

    /// <summary>The caller's account: from a dev login token, or the account linked to the Auth0 user.</summary>
    private async Task<string?> GetAccountIdAsync(CancellationToken cancellationToken)
    {
        var subject = User.GetSubject();
        if (subject.StartsWith(DevSubjectPrefix, StringComparison.Ordinal))
        {
            return subject[DevSubjectPrefix.Length..];
        }

        return (await _accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false))?.Id;
    }

    private ActionResult<ResultBase<JoinWorldResponse>> ToResponse(JoinWorldResult result, string notFoundMessage)
    {
        var ret = new ResultBase<JoinWorldResponse>();
        switch (result.Status)
        {
            case JoinWorldStatus.Ready:
                var world = result.World!;
                var session = result.PlayerSession!;
                var host = string.IsNullOrEmpty(session.DnsName) ? session.IpAddress : session.DnsName;
                return Ok(ret.Ok(new JoinWorldResponse
                {
                    Status = JoinWorldResponse.Ready,
                    WorldId = world.Id,
                    DisplayName = world.DisplayName,
                    Map = world.Map,
                    Instance = result.SessionName,
                    IpAddress = session.IpAddress,
                    DnsName = session.DnsName,
                    Port = session.Port,
                    PlayerSessionId = session.PlayerSessionId,
                    ConnectUrl = $"{host}:{session.Port}?PlayerSessionId={session.PlayerSessionId}",
                }));

            case JoinWorldStatus.Starting:
                // The instance's server process is still activating; the client calls again.
                Response.Headers.RetryAfter = StartingRetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return Accepted(ret.Ok(new JoinWorldResponse
                {
                    Status = JoinWorldResponse.Starting,
                    WorldId = result.World!.Id,
                    DisplayName = result.World.DisplayName,
                    Map = result.World.Map,
                    RetryAfterSeconds = StartingRetryAfterSeconds,
                }));

            case JoinWorldStatus.Full:
                return Conflict(ret.Fail("World is full.", "world_full"));

            case JoinWorldStatus.NoSubscription:
                return StatusCode(StatusCodes.Status403Forbidden, ret.Fail("An active subscription is required.", "subscription_required"));

            case JoinWorldStatus.MysteryNotOwned:
                return StatusCode(StatusCodes.Status403Forbidden, ret.Fail($"You have not bought the mystery of {result.World!.DisplayName}.", "mystery_required"));

            case JoinWorldStatus.Refused:
                var (code, message) = result.Reason!.Value;
                return Conflict(ret.Fail(message, code));

            case JoinWorldStatus.NotYourCharacter:
                return StatusCode(StatusCodes.Status403Forbidden, ret.Fail("You aren't playing this character. Press Play on it first.", ErrorCodes.Forbidden));

            case JoinWorldStatus.NoHub:
                return StatusCode(StatusCodes.Status500InternalServerError, ret.Fail("No guild hub world is configured (Sessions:Worlds, Kind \"GuildHub\").", "no_hub"));

            default:
                return NotFound(ret.Fail(notFoundMessage, ErrorCodes.NotFound));
        }
    }
}
