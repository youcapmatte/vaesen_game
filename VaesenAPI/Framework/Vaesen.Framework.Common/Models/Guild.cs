using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// A guild: its members (accounts) and the characters it owns. Characters belong to the guild, not to an account;
/// <see cref="CharacterAssignments"/> records which member currently plays which character, and that can change
/// from session to session. Id: "guild-{guid}".
/// </summary>
public sealed class Guild : BaseCore
{
    /// <summary>Unique across the game, case-insensitive.</summary>
    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>The account that leads the guild: whoever created it. Always a member.</summary>
    [JsonProperty("guildMasterAccountId")]
    public string GuildMasterAccountId { get; set; } = "";

    /// <summary>Accounts that are members. Mirrors each member's <see cref="Account.GuildIds"/>.</summary>
    [JsonProperty("memberAccountIds")]
    public List<string> MemberAccountIds { get; set; } = [];

    /// <summary>Characters the guild owns.</summary>
    [JsonProperty("characterIds")]
    public List<string> CharacterIds { get; set; } = [];

    /// <summary>
    /// Who plays which character right now. A character has at most one player and a member plays at most one of
    /// the guild's characters at a time; characters without an entry are free. An entry older than
    /// <see cref="GuildOptions.CharacterClaimTimeout"/> no longer holds the character (see <see cref="GetActivePlayerOf"/>).
    /// </summary>
    [JsonProperty("characterAssignments")]
    public List<CharacterAssignment> CharacterAssignments { get; set; } = [];

    /// <summary>
    /// Accounts the guild master has invited that haven't answered yet. Mirrors each invited account's
    /// <see cref="Account.InvitedToGuildIds"/>. Accepting makes the account a member; declining removes the entry.
    /// </summary>
    [JsonProperty("invitations")]
    public List<GuildInvitation> Invitations { get; set; } = [];

    public bool IsInvited(string accountId) => Invitations.Exists(i => string.Equals(i.AccountId, accountId, StringComparison.Ordinal));

    public bool IsMember(string accountId) => MemberAccountIds.Contains(accountId, StringComparer.Ordinal);

    public bool IsGuildMaster(string accountId) => string.Equals(GuildMasterAccountId, accountId, StringComparison.Ordinal);

    public bool OwnsCharacter(string characterId) => CharacterIds.Contains(characterId, StringComparer.Ordinal);

    /// <summary>The account currently playing <paramref name="characterId"/>, or null if it's free.</summary>
    public string? GetPlayerOf(string characterId) =>
        CharacterAssignments.Find(a => string.Equals(a.CharacterId, characterId, StringComparison.Ordinal))?.AccountId;

    /// <summary>The account holding <paramref name="characterId"/> with a claim that hasn't timed out, or null.</summary>
    public string? GetActivePlayerOf(string characterId, DateTime now, TimeSpan claimTimeout) =>
        CharacterAssignments.Find(a =>
            string.Equals(a.CharacterId, characterId, StringComparison.Ordinal) && a.AssignedAt + claimTimeout > now)?.AccountId;

    /// <summary>The character <paramref name="accountId"/> currently plays in this guild, or null.</summary>
    public string? GetCharacterOf(string accountId) =>
        CharacterAssignments.Find(a => string.Equals(a.AccountId, accountId, StringComparison.Ordinal))?.CharacterId;
}

/// <summary>A member playing one of the guild's characters.</summary>
public sealed class CharacterAssignment
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    /// <summary>When the member claimed (or last renewed) the character.</summary>
    [JsonProperty("assignedAt")]
    public DateTime AssignedAt { get; set; }
}

/// <summary>An invitation to join a guild that hasn't been answered.</summary>
public sealed class GuildInvitation
{
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    /// <summary>The guild master who invited them.</summary>
    [JsonProperty("invitedByAccountId")]
    public string InvitedByAccountId { get; set; } = "";

    [JsonProperty("invitedAt")]
    public DateTime InvitedAt { get; set; }
}

/// <summary>A guild's people by name: its members and those invited. What the members list shows.</summary>
public sealed class GuildPeople
{
    [JsonProperty("guildId")]
    public string GuildId { get; set; } = "";

    /// <summary>The guild master first, then by username.</summary>
    [JsonProperty("members")]
    public List<GuildPerson> Members { get; set; } = [];

    [JsonProperty("invited")]
    public List<GuildPerson> Invited { get; set; } = [];
}

public sealed class GuildPerson
{
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    [JsonProperty("username")]
    public string Username { get; set; } = "";

    [JsonProperty("isGuildMaster")]
    public bool IsGuildMaster { get; set; }
}

/// <summary>An invitation as the invited account sees it.</summary>
public sealed class AccountInvitation
{
    [JsonProperty("guildId")]
    public string GuildId { get; set; } = "";

    [JsonProperty("guildName")]
    public string GuildName { get; set; } = "";

    [JsonProperty("invitedByUsername")]
    public string InvitedByUsername { get; set; } = "";

    [JsonProperty("invitedAt")]
    public DateTime InvitedAt { get; set; }
}

public sealed class InviteMemberRequest
{
    /// <summary>The username of the account to invite (case-insensitive).</summary>
    [JsonProperty("username")]
    public string? Username { get; set; }

    /// <summary>The acting account. Must be the guild master.</summary>
    [JsonProperty("invitedByAccountId")]
    public string? InvitedByAccountId { get; set; }
}

public sealed class PromoteGuildMasterRequest
{
    /// <summary>The member who becomes guild master.</summary>
    [JsonProperty("accountId")]
    public string? AccountId { get; set; }

    /// <summary>The acting account. Must be the guild master, who becomes an ordinary member.</summary>
    [JsonProperty("byAccountId")]
    public string? ByAccountId { get; set; }
}

/// <summary>One of a guild's characters and who is playing it: what the character select screen shows.</summary>
public sealed class RosterEntry
{
    [JsonProperty("character")]
    public Character Character { get; set; } = new();

    /// <summary>The member playing it, left out when the character is free.</summary>
    [JsonProperty("playerAccountId", NullValueHandling = NullValueHandling.Ignore)]
    public string? PlayerAccountId { get; set; }

    [JsonProperty("playerUsername", NullValueHandling = NullValueHandling.Ignore)]
    public string? PlayerUsername { get; set; }

    /// <summary>When the player claimed or last renewed it.</summary>
    [JsonProperty("playingSince", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? PlayingSince { get; set; }
}

public sealed class CreateGuildRequest
{
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>The founding account; becomes the first member and the guild master.</summary>
    [JsonProperty("createdByAccountId")]
    public string? CreatedByAccountId { get; set; }
}

public sealed class GuildMemberRequest
{
    [JsonProperty("accountId")]
    public string? AccountId { get; set; }
}

public sealed class CreateCharacterRequest
{
    /// <summary>Required. The character name becomes "{firstName} {lastName}", which must be unique.</summary>
    [JsonProperty("firstName")]
    public string? FirstName { get; set; }

    /// <summary>Required.</summary>
    [JsonProperty("lastName")]
    public string? LastName { get; set; }

    [JsonProperty("class")]
    public string? Class { get; set; }

    /// <summary>Starting health; <see cref="Character.DefaultHealthPoints"/> when left out.</summary>
    [JsonProperty("healthPoints")]
    public int? HealthPoints { get; set; }

    /// <summary>The character creator's result. Optional for now (the old dialog sends none); checked against the allowed presets.</summary>
    [JsonProperty("appearance")]
    public CharacterAppearance? Appearance { get; set; }

    /// <summary>The member creating it (stored as createdBy). Must be a member of the guild.</summary>
    [JsonProperty("createdByAccountId")]
    public string? CreatedByAccountId { get; set; }
}

public sealed class AssignPlayerRequest
{
    /// <summary>The member who will play the character.</summary>
    [JsonProperty("accountId")]
    public string? AccountId { get; set; }
}
