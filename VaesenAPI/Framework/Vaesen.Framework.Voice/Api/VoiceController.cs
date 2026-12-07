using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Voice.Models;
using Vaesen.Framework.Voice.Services;

namespace Vaesen.Framework.Voice.Api;

/// <summary>In-game voice: joining the voice room of the instance a character is in.</summary>
[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/voice")]
public sealed class VoiceController(VoiceService voice, IAccountStore accounts) : ControllerBase
{
    /// <summary>Subject prefix of dev login tokens: "dev|{accountId}".</summary>
    private const string DevSubjectPrefix = "dev|";

    /// <summary>
    /// A LiveKit token for the room of the instance the character is in. 403 if the caller doesn't hold the
    /// character's claim, 404 unknown character, 409 the character isn't in a world, 503 voice isn't set up.
    /// </summary>
    [HttpPost("join")]
    public async Task<ActionResult<ResultBase<VoiceJoin>>> Join([FromBody] JoinVoiceRequest? request, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<VoiceJoin>();
        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        if (accountId is null)
        {
            return StatusCode(StatusCodes.Status403Forbidden, ret.Fail("No account for this sign-in.", ErrorCodes.Forbidden));
        }

        // The dev login token for a character carries it; an explicit one in the body wins.
        var characterId = request?.CharacterId ?? User.FindFirst("character")?.Value ?? "";
        var result = await voice.JoinAsync(accountId, characterId, cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            JoinVoiceStatus.Ready => Ok(ret.Ok(result.Join!)),
            JoinVoiceStatus.NotConfigured => StatusCode(StatusCodes.Status503ServiceUnavailable, ret.Fail("Voice isn't set up on this server.", "voice_not_configured")),
            JoinVoiceStatus.NotYourCharacter => StatusCode(StatusCodes.Status403Forbidden, ret.Fail("You aren't playing this character.", ErrorCodes.Forbidden)),
            JoinVoiceStatus.NotInWorld => Conflict(ret.Fail("The character isn't in a world.", "not_in_world")),
            _ => NotFound(ret.Fail("Character not found.", ErrorCodes.NotFound)),
        };
    }

    /// <summary>The caller's account: from a dev login token, or the account linked to the Auth0 user.</summary>
    private async Task<string?> GetAccountIdAsync(CancellationToken cancellationToken)
    {
        var subject = User.GetSubject();
        if (subject.StartsWith(DevSubjectPrefix, StringComparison.Ordinal))
        {
            return subject[DevSubjectPrefix.Length..];
        }

        return (await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false))?.Id;
    }
}
