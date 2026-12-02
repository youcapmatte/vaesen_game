using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Knowledge;

namespace Vaesen.Framework.Mystery.Api;

/// <summary>
/// What an NPC of a case knows and may say right now, for the service that speaks for it (the NPC director). Never
/// for players: a pack holds what one character knows of a case the players are still solving.
/// </summary>
[Authorize(Policy = Policies.GameServer)]
[ApiController]
[Route("api/npc")]
public sealed class NpcController(NpcContextService contexts) : ControllerBase
{
    /// <summary>The context pack of one cast member in the given state of play. 404 for an unknown case or character.</summary>
    [HttpPost("{characterId}/context")]
    public async Task<ActionResult<ResultBase<NpcContext>>> Context(string characterId, [FromBody] NpcContextRequest? request, CancellationToken cancellationToken)
    {
        var result = await contexts.GetAsync(characterId, request ?? new NpcContextRequest(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result)
            : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result)
            : BadRequest(result);
    }
}
