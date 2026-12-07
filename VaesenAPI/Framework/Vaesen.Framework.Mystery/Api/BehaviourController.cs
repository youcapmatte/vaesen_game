using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Behaviour;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Api;

/// <summary>
/// Where the people of a case are and what time it is in their world, for the game server that walks them
/// (Docs/NPC-Behaviour-Requirements.md). Never for players: a schedule shows where someone goes in secret.
/// </summary>
[Authorize(Policy = Policies.GameServer)]
[ApiController]
[Route("api/behaviour")]
public sealed class BehaviourController(BehaviourService behaviour) : ControllerBase
{
    /// <summary>The clock and everyone's week, resolved day by day.</summary>
    [HttpGet("{societyId}/cases/{mysteryId}")]
    public async Task<ActionResult<ResultBase<CaseBehaviour>>> Case(string societyId, string mysteryId, CancellationToken cancellationToken)
    {
        var result = await behaviour.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// A player at a clue's place looks for it. Found, the answer carries what they see, and its fact is in the ledger.
    /// </summary>
    [HttpPost("{societyId}/cases/{mysteryId}/found")]
    public async Task<ActionResult<ResultBase<Knowledge.FoundOutcome>>> Found(string societyId, string mysteryId, [FromBody] Knowledge.FoundReport? report, CancellationToken cancellationToken)
    {
        var result = await behaviour.FoundAsync(societyId, mysteryId, report?.ChannelId ?? "", report?.Rolls, cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>The players' notebook: what they have learned in the case so far, for the game to show them.</summary>
    [HttpGet("{societyId}/cases/{mysteryId}/notes")]
    public async Task<ActionResult<ResultBase<CaseNotes>>> Notes(string societyId, string mysteryId, CancellationToken cancellationToken)
    {
        var result = await behaviour.NotesAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// Lets the case's beats happen where their time has come. The body says which places have an investigator at
    /// them; the answer lists what has just happened, with what those who are there see.
    /// </summary>
    [HttpPost("{societyId}/cases/{mysteryId}/beats")]
    public async Task<ActionResult<ResultBase<List<BeatHappened>>>> Beats(string societyId, string mysteryId, [FromBody] BeatTick? tick, CancellationToken cancellationToken)
    {
        var result = await behaviour.BeatsAsync(societyId, mysteryId, tick ?? new BeatTick(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// Those who have just seen a beat happen or found a clue face what it showed them. Where that is one of the
    /// case's Fear moments, each of them who has not faced it yet rolls against their Willpower here; the answer says
    /// who held and who is to run, and for how long. Empty where there was nothing to fear.
    /// </summary>
    [HttpPost("{societyId}/cases/{mysteryId}/fear")]
    public async Task<ActionResult<ResultBase<List<FearOutcome>>>> Fear(string societyId, string mysteryId, [FromBody] FearReport? report, CancellationToken cancellationToken)
    {
        var result = await behaviour.FearAsync(societyId, mysteryId, report ?? new FearReport(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// Where the run stands with its ending: the deeds of the ways to end it that the players know enough to see, or,
    /// once it has ended, how. For the game to show the players.
    /// </summary>
    [HttpGet("{societyId}/cases/{mysteryId}/ending")]
    public async Task<ActionResult<ResultBase<CaseEndingView>>> Ending(string societyId, string mysteryId, CancellationToken cancellationToken)
    {
        var result = await behaviour.EndingAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// A player carries out a deed towards ending the case. The answer says whether it was done (and if not, why, in
    /// words for the player), whom the game server is to have there for it, and, if it ended the case, how.
    /// </summary>
    [HttpPost("{societyId}/cases/{mysteryId}/deeds")]
    public async Task<ActionResult<ResultBase<DeedOutcome>>> Deed(string societyId, string mysteryId, [FromBody] DeedReport? report, CancellationToken cancellationToken)
    {
        var result = await behaviour.DeedAsync(societyId, mysteryId, report ?? new DeedReport(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : result.ErrorCode == ErrorCodes.NotFound ? NotFound(result) : BadRequest(result);
    }

    /// <summary>
    /// Starts the case over for this Society: its clock, what the players have learned, what people think of them and
    /// remember, and the beats that had happened are all gone.
    /// </summary>
    [HttpDelete("{societyId}/cases/{mysteryId}/run")]
    public async Task<ActionResult<ResultBase<bool>>> Restart(string societyId, string mysteryId, CancellationToken cancellationToken) =>
        Ok(new ResultBase<bool>().Ok(await behaviour.RestartAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false)));

    /// <summary>The world's clock now. A world that has no clock yet starts when the case's Society arrives.</summary>
    [HttpGet("{societyId}/clock")]
    public async Task<ActionResult<ResultBase<WorldClock>>> Clock(string societyId, [FromQuery] string? mysteryId, CancellationToken cancellationToken)
    {
        var result = await behaviour.ClockAsync(societyId, mysteryId, null, cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Pause, run, change how fast time passes, or skip ahead.</summary>
    [HttpPost("{societyId}/clock")]
    public async Task<ActionResult<ResultBase<WorldClock>>> ChangeClock(string societyId, [FromQuery] string? mysteryId, [FromBody] ClockChange? change, CancellationToken cancellationToken)
    {
        var result = await behaviour.ClockAsync(societyId, mysteryId, change ?? new ClockChange(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}
