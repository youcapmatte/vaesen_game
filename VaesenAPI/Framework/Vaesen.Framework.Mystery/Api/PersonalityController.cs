using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Personalities;

namespace Vaesen.Framework.Mystery.Api;

/// <summary>
/// Personalities for services outside the engine that make people. Never for players: a call may cost a model call.
/// Nothing is kept here; the caller stores the sheet with the character.
/// </summary>
[Authorize(Policy = Policies.GameServer)]
[ApiController]
[Route("api/personalities")]
public sealed class PersonalityController(IPersonalityService personalities) : ControllerBase
{
    public const int MostAtOnce = 50;

    /// <summary>The kinds of people that can be asked for.</summary>
    [HttpGet("presets")]
    public ActionResult<ResultBase<IReadOnlyList<PersonalityPreset>>> Presets() =>
        Ok(new ResultBase<IReadOnlyList<PersonalityPreset>>().Ok(PersonalityPresets.Definitions));

    /// <summary>One personality.</summary>
    [HttpPost]
    public async Task<ActionResult<ResultBase<PersonalitySheet>>> Create([FromBody] PersonalityRequest? request, CancellationToken cancellationToken)
    {
        var result = await personalities.CreateAsync(request ?? new PersonalityRequest(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Several, by their ids: people made together are written to differ from each other.</summary>
    [HttpPost("batch")]
    public async Task<ActionResult<ResultBase<Dictionary<string, PersonalitySheet>>>> CreateMany([FromBody] List<PersonalityRequest>? requests, CancellationToken cancellationToken)
    {
        if (requests is null || requests.Count is 0 or > MostAtOnce || requests.Exists(r => string.IsNullOrWhiteSpace(r.Id)))
        {
            return BadRequest(new ResultBase<Dictionary<string, PersonalitySheet>>().Fail($"Give 1-{MostAtOnce} people, each with an id.", ErrorCodes.Invalid));
        }

        var result = await personalities.CreateManyAsync(requests, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}
