using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Api;

/// <summary>
/// What an NPC of a case knows and may say right now, for the service that speaks for it (the NPC director). Never
/// for players: a pack holds what one character knows of a case the players are still solving.
/// </summary>
[Authorize(Policy = Policies.GameServer)]
[ApiController]
[Route("api/npc")]
public sealed class NpcController(NpcContextService contexts, KnowledgeWriter writer, ILogger<NpcController> logger) : ControllerBase
{
    /// <summary>
    /// Records the facts a cast member's spoken reply stated as discovered by the players. Only what was theirs to
    /// tell in that state of play is recorded; the rest is refused (a possible leak) and named in the answer.
    /// </summary>
    [HttpPost("{characterId}/reveals")]
    public async Task<ActionResult<ResultBase<RevealOutcome>>> Reveals(string characterId, [FromBody] RevealReport? report, CancellationToken cancellationToken)
    {
        var result = await writer.RecordRevealAsync(characterId, report ?? new RevealReport(), cancellationToken).ConfigureAwait(false);
        if (result is { Success: true, Result.Rejected.Count: > 0 })
        {
            logger.LogWarning("Possible leak: {Character} stated {Facts}, which were not theirs to tell in that state of play.", characterId, string.Join(", ", result.Result.Rejected));
        }

        return result.Success ? Ok(result)
            : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result)
            : BadRequest(result);
    }

    /// <summary>
    /// Where a cast member stands with everyone they have dealt with in this Society's run of the case, and what they
    /// remember of it. The director reads this when the character first speaks, so nobody is met as a stranger twice.
    /// </summary>
    [HttpGet("{characterId}/standing")]
    public async Task<ActionResult<ResultBase<NpcRunState>>> Standing(string characterId, [FromQuery] string societyId, [FromQuery] string mysteryId, CancellationToken cancellationToken)
    {
        var result = await writer.StandingAsync(characterId, societyId ?? "", mysteryId ?? "", cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// Records how a cast member now stands with an investigator: attitude and the rolls passed. The answer is what
    /// was kept (a rise is at most one step an in-world day), which the director takes as the truth.
    /// </summary>
    [HttpPost("{characterId}/standing")]
    public async Task<ActionResult<ResultBase<Standing>>> RecordStanding(string characterId, [FromBody] StandingReport? report, CancellationToken cancellationToken)
    {
        var result = await writer.RecordStandingAsync(characterId, report ?? new StandingReport(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>Adds what a cast member remembers of a talk that has ended: one to three short memories.</summary>
    [HttpPost("{characterId}/memories")]
    public async Task<ActionResult<ResultBase<int>>> RecordMemories(string characterId, [FromBody] MemoryReport? report, CancellationToken cancellationToken)
    {
        var result = await writer.RecordMemoriesAsync(characterId, report ?? new MemoryReport(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>What the players of a case have discovered so far.</summary>
    [HttpGet("ledger/{societyId}/{mysteryId}")]
    public async Task<ActionResult<ResultBase<CaseLedger>>> Ledger(string societyId, string mysteryId, CancellationToken cancellationToken) =>
        Ok(new ResultBase<CaseLedger>().Ok(await writer.LedgerAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false)));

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
