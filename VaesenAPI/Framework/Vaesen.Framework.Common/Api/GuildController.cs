using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// Guilds: members, the guild's characters and who plays which character.
/// Back-office endpoints (admin scope), open in Development; the acting account is passed in the request until
/// players call with their own Auth0 tokens.
/// </summary>
[Authorize(Policy = Policies.Admin)]
[ApiController]
[Route("api/guilds")]
public sealed class GuildController : ControllerBase
{
    private readonly IGuildService _guilds;

    public GuildController(IGuildService guilds)
    {
        _guilds = guilds;
    }

    /// <summary>Creates a guild; the founding account becomes its first member and guild master.</summary>
    [HttpPost]
    public async Task<ActionResult<ResultBase<Guild>>> Create([FromBody] CreateGuildRequest? request, CancellationToken cancellationToken)
    {
        var result = await _guilds.CreateAsync(request ?? new CreateGuildRequest(), cancellationToken).ConfigureAwait(false);
        return result.Success
            ? CreatedAtAction(nameof(Get), new { guildId = result.Result!.Id }, result)
            : this.ToActionResult(result);
    }

    [HttpGet("{guildId}")]
    public async Task<ActionResult<ResultBase<Guild>>> Get([FromRoute] string guildId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.GetAsync(guildId, cancellationToken).ConfigureAwait(false));

    [HttpGet("by-name/{name}")]
    public async Task<ActionResult<ResultBase<Guild>>> GetByName([FromRoute] string name, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.GetByNameAsync(name, cancellationToken).ConfigureAwait(false));

    /// <summary>The guilds an account is a member of.</summary>
    [HttpGet("by-account/{accountId}")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<Guild>>>> ListForAccount([FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.ListForAccountAsync(accountId, cancellationToken).ConfigureAwait(false));

    [HttpPost("{guildId}/members")]
    public async Task<ActionResult<ResultBase<Guild>>> AddMember([FromRoute] string guildId, [FromBody] GuildMemberRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.AddMemberAsync(guildId, request?.AccountId ?? "", cancellationToken).ConfigureAwait(false));

    /// <summary>Removes a member; the character they were playing becomes free. The guild master can't be removed.</summary>
    [HttpDelete("{guildId}/members/{accountId}")]
    public async Task<ActionResult<ResultBase<Guild>>> RemoveMember([FromRoute] string guildId, [FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.RemoveMemberAsync(guildId, accountId, cancellationToken).ConfigureAwait(false));

    /// <summary>The guild's members and those invited, by username; what the members list shows.</summary>
    [HttpGet("{guildId}/people")]
    public async Task<ActionResult<ResultBase<GuildPeople>>> GetPeople([FromRoute] string guildId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.GetPeopleAsync(guildId, cancellationToken).ConfigureAwait(false));

    /// <summary>The guild master invites a player by username. 403 for anyone else, 404 when nobody has that name.</summary>
    [HttpPost("{guildId}/invitations")]
    public async Task<ActionResult<ResultBase<Guild>>> Invite([FromRoute] string guildId, [FromBody] InviteMemberRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.InviteAsync(guildId, request ?? new InviteMemberRequest(), cancellationToken).ConfigureAwait(false));

    /// <summary>The invitations waiting for an account's answer.</summary>
    [HttpGet("invitations/by-account/{accountId}")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<AccountInvitation>>>> ListInvitations([FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.ListInvitationsAsync(accountId, cancellationToken).ConfigureAwait(false));

    /// <summary>The invited account joins the guild.</summary>
    [HttpPost("{guildId}/invitations/{accountId}/accept")]
    public async Task<ActionResult<ResultBase<Guild>>> AcceptInvitation([FromRoute] string guildId, [FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.AcceptInvitationAsync(guildId, accountId, cancellationToken).ConfigureAwait(false));

    /// <summary>Declines an invitation, or takes it back.</summary>
    [HttpDelete("{guildId}/invitations/{accountId}")]
    public async Task<ActionResult<ResultBase<Guild>>> RemoveInvitation([FromRoute] string guildId, [FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.RemoveInvitationAsync(guildId, accountId, cancellationToken).ConfigureAwait(false));

    /// <summary>The guild master makes another member guild master. 403 for anyone else.</summary>
    [HttpPut("{guildId}/guild-master")]
    public async Task<ActionResult<ResultBase<Guild>>> Promote([FromRoute] string guildId, [FromBody] PromoteGuildMasterRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.PromoteAsync(guildId, request ?? new PromoteGuildMasterRequest(), cancellationToken).ConfigureAwait(false));

    /// <summary>The guild master deletes the guild and its characters. 403 for anyone else; 400 guild_in_play while another member plays.</summary>
    [HttpDelete("{guildId}")]
    public async Task<ActionResult<ResultBase<Guild>>> Delete([FromRoute] string guildId, [FromQuery] string? byAccountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.DeleteAsync(guildId, byAccountId ?? "", cancellationToken).ConfigureAwait(false));

    [HttpGet("{guildId}/characters")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<Character>>>> ListCharacters([FromRoute] string guildId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.ListCharactersAsync(guildId, cancellationToken).ConfigureAwait(false));

    /// <summary>The guild's characters with who is playing each one; what the character select screen lists.</summary>
    [HttpGet("{guildId}/roster")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<RosterEntry>>>> GetRoster([FromRoute] string guildId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.GetRosterAsync(guildId, cancellationToken).ConfigureAwait(false));

    /// <summary>Creates a character owned by the guild. The creator must be a member.</summary>
    [HttpPost("{guildId}/characters")]
    public async Task<ActionResult<ResultBase<Character>>> CreateCharacter([FromRoute] string guildId, [FromBody] CreateCharacterRequest? request, CancellationToken cancellationToken)
    {
        var result = await _guilds.CreateCharacterAsync(guildId, request ?? new CreateCharacterRequest(), cancellationToken).ConfigureAwait(false);
        return result.Success ? StatusCode(StatusCodes.Status201Created, result) : this.ToActionResult(result);
    }

    /// <summary>
    /// Makes a member the player of a character; the member stops playing any other character in this guild.
    /// 409 character_taken while another member plays it. Claiming your own character again renews the claim.
    /// </summary>
    [HttpPut("{guildId}/characters/{characterId}/player")]
    public async Task<ActionResult<ResultBase<Guild>>> AssignPlayer(
        [FromRoute] string guildId, [FromRoute] string characterId, [FromBody] AssignPlayerRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.AssignPlayerAsync(guildId, characterId, request ?? new AssignPlayerRequest(), cancellationToken).ConfigureAwait(false));

    /// <summary>Frees a character: nobody plays it.</summary>
    [HttpDelete("{guildId}/characters/{characterId}/player")]
    public async Task<ActionResult<ResultBase<Guild>>> ReleasePlayer([FromRoute] string guildId, [FromRoute] string characterId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _guilds.ReleasePlayerAsync(guildId, characterId, cancellationToken).ConfigureAwait(false));
}
