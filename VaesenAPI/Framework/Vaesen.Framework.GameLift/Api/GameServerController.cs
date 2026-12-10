using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.GameLift.Models;
using Vaesen.Framework.GameLift.Services;

namespace Vaesen.Framework.GameLift.Api;

/// <summary>
/// What dedicated game servers report about the characters in their worlds. GameServer scope (open in Development).
/// </summary>
[Authorize(Policy = Policies.GameServer)]
[ApiController]
[Route("api/sessions/server")]
public sealed class GameServerController : ControllerBase
{
    private readonly WorldSessionService _sessions;
    private readonly ICharacterService _characters;
    private readonly ILogger<GameServerController> _logger;

    public GameServerController(WorldSessionService sessions, ICharacterService characters, ILogger<GameServerController> logger)
    {
        _sessions = sessions;
        _characters = characters;
        _logger = logger;
    }

    /// <summary>A character joining the server's world: what the server needs to spawn it (its appearance).</summary>
    [HttpGet("characters/{characterId}")]
    public async Task<ActionResult<ResultBase<Character>>> GetCharacter([FromRoute] string characterId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// What a character in the server's world carries, wears and has on its quick keys now: saved, so it has the same
    /// the next time it plays. The server sends it when it changes and when the character leaves.
    /// </summary>
    [HttpPut("characters/{characterId}/inventory")]
    public async Task<ActionResult<ResultBase>> SaveInventory([FromRoute] string characterId, [FromBody] CharacterInventory? inventory, CancellationToken cancellationToken)
    {
        var saved = await _characters.SaveInventoryAsync(characterId, inventory ?? new CharacterInventory(), cancellationToken).ConfigureAwait(false);
        return saved.Success ? Ok(new ResultBase().Ok())
            : saved.ErrorCode == ErrorCodes.NotFound ? NotFound(new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode))
            : BadRequest(new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode));
    }

    /// <summary>
    /// The injuries a character in the server's world has now: saved, so it still has them (less what has healed) in
    /// its next mystery. The server sends them when they change and when the character leaves.
    /// </summary>
    [HttpPut("characters/{characterId}/injuries")]
    public async Task<ActionResult<ResultBase>> SaveInjuries([FromRoute] string characterId, [FromBody] List<CharacterInjury>? injuries, CancellationToken cancellationToken)
    {
        var saved = await _characters.SaveInjuriesAsync(characterId, injuries ?? [], cancellationToken).ConfigureAwait(false);
        return saved.Success ? Ok(new ResultBase().Ok())
            : saved.ErrorCode == ErrorCodes.NotFound ? NotFound(new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode))
            : BadRequest(new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode));
    }

    /// <summary>
    /// The hidden checks and the injuries of the server's world, a batch at a time: written to the log as they are
    /// (one line each, "RuleLog"), to balance the rules from. Nothing of it is kept on the characters.
    /// </summary>
    [HttpPost("rule-log")]
    public ActionResult<ResultBase> RuleLog([FromBody] RuleLogRequest? request)
    {
        var entries = request?.Entries ?? [];
        if (entries.Count > RuleLogRequest.MaxEntries)
        {
            return BadRequest(new ResultBase().Fail("Too many entries in one batch.", ErrorCodes.Invalid));
        }

        foreach (var entry in entries)
        {
            _logger.LogInformation("RuleLog {Entry}", entry.ToString(Newtonsoft.Json.Formatting.None));
        }

        return Ok(new ResultBase().Ok());
    }

    /// <summary>
    /// A character left the server's world (logged out or lost the connection): records when, so Play can bring it
    /// back while the instance runs, and frees the character for the guild's other members.
    /// </summary>
    [HttpPost("characters/{characterId}/left")]
    public async Task<ActionResult<ResultBase>> CharacterLeft([FromRoute] string characterId, [FromBody] CharacterLeftRequest? request, CancellationToken cancellationToken)
    {
        var found = await _sessions.CharacterLeftAsync(characterId, request?.SessionName, cancellationToken).ConfigureAwait(false);
        return found ? Ok(new ResultBase().Ok()) : NotFound(new ResultBase().Fail("Character not found.", ErrorCodes.NotFound));
    }

    /// <summary>The characters in the server's world right now; keeps their players' claims from timing out. Send every few minutes.</summary>
    [HttpPost("heartbeat")]
    public async Task<ActionResult<ResultBase>> Heartbeat([FromBody] ServerHeartbeatRequest? request, CancellationToken cancellationToken)
    {
        await _sessions.HeartbeatAsync(request?.CharacterIds ?? [], cancellationToken).ConfigureAwait(false);
        return Ok(new ResultBase().Ok());
    }
}
