using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

public interface IGuildService
{
    /// <summary>Creates a guild with its founder as the first member and guild master.</summary>
    Task<ResultBase<Guild>> CreateAsync(CreateGuildRequest request, CancellationToken cancellationToken = default);

    Task<ResultBase<Guild>> GetAsync(string guildId, CancellationToken cancellationToken = default);

    Task<ResultBase<Guild>> GetByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>The guilds an account is a member of.</summary>
    Task<ResultBase<IReadOnlyList<Guild>>> ListForAccountAsync(string accountId, CancellationToken cancellationToken = default);

    Task<ResultBase<Guild>> AddMemberAsync(string guildId, string accountId, CancellationToken cancellationToken = default);

    /// <summary>Removes the member and frees the character they were playing. The guild master can't be removed.</summary>
    Task<ResultBase<Guild>> RemoveMemberAsync(string guildId, string accountId, CancellationToken cancellationToken = default);

    /// <summary>The guild's members and those invited, by username.</summary>
    Task<ResultBase<GuildPeople>> GetPeopleAsync(string guildId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The guild master invites an account by username. The account becomes a member when it accepts. Inviting
    /// someone already invited changes nothing; a member can't be invited.
    /// </summary>
    Task<ResultBase<Guild>> InviteAsync(string guildId, InviteMemberRequest request, CancellationToken cancellationToken = default);

    /// <summary>The invitations waiting for an account's answer, newest first.</summary>
    Task<ResultBase<IReadOnlyList<AccountInvitation>>> ListInvitationsAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>The invited account joins the guild.</summary>
    Task<ResultBase<Guild>> AcceptInvitationAsync(string guildId, string accountId, CancellationToken cancellationToken = default);

    /// <summary>Removes an invitation: the invited account declines it, or the guild master takes it back.</summary>
    Task<ResultBase<Guild>> RemoveInvitationAsync(string guildId, string accountId, CancellationToken cancellationToken = default);

    /// <summary>The guild master hands the guild to another member and becomes an ordinary member.</summary>
    Task<ResultBase<Guild>> PromoteAsync(string guildId, PromoteGuildMasterRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The guild master deletes the guild with its characters; their names become free. Refused with
    /// <see cref="GuildService.GuildInPlay"/> while another member is playing one of its characters.
    /// </summary>
    Task<ResultBase<Guild>> DeleteAsync(string guildId, string byAccountId, CancellationToken cancellationToken = default);

    Task<ResultBase<IReadOnlyList<Character>>> ListCharactersAsync(string guildId, CancellationToken cancellationToken = default);

    /// <summary>The guild's characters with who is playing each one (claims that have timed out count as free).</summary>
    Task<ResultBase<IReadOnlyList<RosterEntry>>> GetRosterAsync(string guildId, CancellationToken cancellationToken = default);

    Task<ResultBase<Character>> CreateCharacterAsync(string guildId, CreateCharacterRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes a member the player of one of the guild's characters, and the member stops playing any other character
    /// in the guild. Refused with <see cref="GuildService.CharacterTaken"/> while another member's claim on it is
    /// active; claiming a character you already play renews the claim.
    /// </summary>
    Task<ResultBase<Guild>> AssignPlayerAsync(string guildId, string characterId, AssignPlayerRequest request, CancellationToken cancellationToken = default);

    /// <summary>Frees a character: nobody plays it.</summary>
    Task<ResultBase<Guild>> ReleasePlayerAsync(string guildId, string characterId, CancellationToken cancellationToken = default);
}

public sealed partial class GuildService : IGuildService
{
    public const string NotAMember = "not_a_member";
    public const string CharacterNotInGuild = "character_not_in_guild";
    public const string GuildMasterCannotLeave = "guild_master_cannot_leave";
    public const string CharacterTaken = "character_taken";
    public const string AlreadyAMember = "already_a_member";
    public const string NotInvited = "not_invited";
    public const string GuildInPlay = "guild_in_play";

    private readonly IGuildStore _guilds;
    private readonly IAccountStore _accounts;
    private readonly ICharacterStore _characters;
    private readonly TimeProvider _timeProvider;
    private readonly IOptions<CharacterOptions> _characterOptions;
    private readonly IOptions<GuildOptions> _guildOptions;

    public GuildService(
        IGuildStore guilds,
        IAccountStore accounts,
        ICharacterStore characters,
        TimeProvider timeProvider,
        IOptions<CharacterOptions> characterOptions,
        IOptions<GuildOptions> guildOptions)
    {
        _guilds = guilds;
        _accounts = accounts;
        _characters = characters;
        _timeProvider = timeProvider;
        _characterOptions = characterOptions;
        _guildOptions = guildOptions;
    }

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    private TimeSpan ClaimTimeout => _guildOptions.Value.CharacterClaimTimeout;

    public async Task<ResultBase<Guild>> CreateAsync(CreateGuildRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Guild>();
        var name = (request?.Name ?? "").Trim();
        if (!GuildNamePattern().IsMatch(name))
        {
            return ret.Fail("Guild name must be 3-32 characters: letters, digits, spaces, apostrophes or hyphens.", ErrorCodes.Invalid);
        }

        var founder = await FindAccountAsync(request?.CreatedByAccountId, cancellationToken).ConfigureAwait(false);
        if (founder is null)
        {
            return ret.Fail("The founding account doesn't exist.", ErrorCodes.NotFound);
        }

        var guild = new Guild
        {
            Name = name,
            CreatedBy = founder.Id,
            UpdatedBy = founder.Id,
            GuildMasterAccountId = founder.Id,
            MemberAccountIds = [founder.Id],
        };
        founder.GuildIds.Add(guild.Id);

        var saved = await _guilds.CreateAsync(guild, founder, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(guild) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<Guild>> GetAsync(string guildId, CancellationToken cancellationToken = default)
    {
        if (!Guild.IsValidId<Guild>(guildId))
        {
            return new ResultBase<Guild>().Fail("Not a guild id (expected 'guild-{guid}').", ErrorCodes.Invalid);
        }

        return Found(await _guilds.GetAsync(guildId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<ResultBase<Guild>> GetByNameAsync(string name, CancellationToken cancellationToken = default) =>
        Found(await _guilds.GetByNameAsync(name, cancellationToken).ConfigureAwait(false));

    public async Task<ResultBase<IReadOnlyList<Guild>>> ListForAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<IReadOnlyList<Guild>>();
        var account = await FindAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return ret.Fail("Account not found.", ErrorCodes.NotFound);
        }

        var guilds = await _guilds.GetManyAsync(account.GuildIds, cancellationToken).ConfigureAwait(false);
        return ret.Ok(guilds.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public async Task<ResultBase<Guild>> AddMemberAsync(string guildId, string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Guild>();
        var (guild, account, error) = await LoadGuildAndAccountAsync(guildId, accountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (guild!.IsMember(account!.Id))
        {
            return ret.Ok(guild);
        }

        guild.MemberAccountIds.Add(account.Id);
        guild.UpdatedBy = account.Id;
        if (!account.GuildIds.Contains(guild.Id, StringComparer.Ordinal))
        {
            account.GuildIds.Add(guild.Id);
        }

        return await SaveAsync(guild, [account], cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<Guild>> RemoveMemberAsync(string guildId, string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Guild>();
        var (guild, account, error) = await LoadGuildAndAccountAsync(guildId, accountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsMember(account!.Id))
        {
            return ret.Fail("The account isn't a member of this guild.", NotAMember);
        }

        if (guild.IsGuildMaster(account.Id))
        {
            return ret.Fail("The guild master can't leave the guild. Make another member guild master first, or delete the guild.", GuildMasterCannotLeave);
        }

        guild.MemberAccountIds.RemoveAll(id => string.Equals(id, account.Id, StringComparison.Ordinal));
        guild.CharacterAssignments.RemoveAll(a => string.Equals(a.AccountId, account.Id, StringComparison.Ordinal));
        account.GuildIds.RemoveAll(id => string.Equals(id, guild.Id, StringComparison.Ordinal));

        return await SaveAsync(guild, [account], cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<GuildPeople>> GetPeopleAsync(string guildId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<GuildPeople>();
        var loaded = await GetAsync(guildId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success)
        {
            return ret.Fail(loaded.ErrorMessage, loaded.ErrorCode);
        }

        var guild = loaded.Result!;
        var people = new GuildPeople { GuildId = guild.Id };
        foreach (var accountId in guild.MemberAccountIds)
        {
            people.Members.Add(await PersonAsync(guild, accountId, cancellationToken).ConfigureAwait(false));
        }

        foreach (var invitation in guild.Invitations)
        {
            people.Invited.Add(await PersonAsync(guild, invitation.AccountId, cancellationToken).ConfigureAwait(false));
        }

        people.Members = people.Members.OrderByDescending(p => p.IsGuildMaster).ThenBy(p => p.Username, StringComparer.OrdinalIgnoreCase).ToList();
        people.Invited = people.Invited.OrderBy(p => p.Username, StringComparer.OrdinalIgnoreCase).ToList();
        return ret.Ok(people);
    }

    private async Task<GuildPerson> PersonAsync(Guild guild, string accountId, CancellationToken cancellationToken) => new()
    {
        AccountId = accountId,
        Username = (await _accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false))?.Username ?? "",
        IsGuildMaster = guild.IsGuildMaster(accountId),
    };

    public Task<ResultBase<Guild>> InviteAsync(string guildId, InviteMemberRequest request, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => InviteOnceAsync(guildId, request, cancellationToken));

    private async Task<ResultBase<Guild>> InviteOnceAsync(string guildId, InviteMemberRequest request, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<Guild>();
        var (guild, inviter, error) = await LoadGuildAndAccountAsync(guildId, request?.InvitedByAccountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsGuildMaster(inviter!.Id))
        {
            return ret.Fail("Only the guild master can invite members.", ErrorCodes.Forbidden);
        }

        var username = (request?.Username ?? "").Trim();
        var invited = username.Length == 0 ? null : await _accounts.GetByUsernameAsync(username, cancellationToken).ConfigureAwait(false);
        if (invited is null)
        {
            return ret.Fail(username.Length == 0 ? "Enter the username of the player to invite." : $"There is no player called {username}.", ErrorCodes.NotFound);
        }

        if (guild.IsMember(invited.Id))
        {
            return ret.Fail($"{invited.Username} is already a member.", AlreadyAMember);
        }

        if (guild.IsInvited(invited.Id))
        {
            return ret.Ok(guild);
        }

        guild.Invitations.Add(new GuildInvitation { AccountId = invited.Id, InvitedByAccountId = inviter.Id, InvitedAt = Now });
        guild.UpdatedBy = inviter.Id;
        if (!invited.InvitedToGuildIds.Contains(guild.Id, StringComparer.Ordinal))
        {
            invited.InvitedToGuildIds.Add(guild.Id);
        }

        return await SaveAsync(guild, [invited], cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<IReadOnlyList<AccountInvitation>>> ListInvitationsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<IReadOnlyList<AccountInvitation>>();
        var account = await FindAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return ret.Fail("Account not found.", ErrorCodes.NotFound);
        }

        var invitations = new List<AccountInvitation>();
        foreach (var guild in await _guilds.GetManyAsync(account.InvitedToGuildIds, cancellationToken).ConfigureAwait(false))
        {
            // The guild's list is the one that counts; an id left on the account alone is not an invitation.
            var invitation = guild.Invitations.Find(i => string.Equals(i.AccountId, account.Id, StringComparison.Ordinal));
            if (invitation is null)
            {
                continue;
            }

            invitations.Add(new AccountInvitation
            {
                GuildId = guild.Id,
                GuildName = guild.Name,
                InvitedByUsername = (await _accounts.GetAsync(invitation.InvitedByAccountId, cancellationToken).ConfigureAwait(false))?.Username ?? "",
                InvitedAt = invitation.InvitedAt,
            });
        }

        return ret.Ok(invitations.OrderByDescending(i => i.InvitedAt).ToList());
    }

    public Task<ResultBase<Guild>> AcceptInvitationAsync(string guildId, string accountId, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => AnswerInvitationOnceAsync(guildId, accountId, accept: true, cancellationToken));

    public Task<ResultBase<Guild>> RemoveInvitationAsync(string guildId, string accountId, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => AnswerInvitationOnceAsync(guildId, accountId, accept: false, cancellationToken));

    private async Task<ResultBase<Guild>> AnswerInvitationOnceAsync(string guildId, string accountId, bool accept, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<Guild>();
        var (guild, account, error) = await LoadGuildAndAccountAsync(guildId, accountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsInvited(account!.Id))
        {
            // Declining twice is fine; joining needs the invitation.
            return accept ? ret.Fail("There is no invitation to this guild for the account.", NotInvited) : ret.Ok(guild);
        }

        guild.Invitations.RemoveAll(i => string.Equals(i.AccountId, account.Id, StringComparison.Ordinal));
        account.InvitedToGuildIds.RemoveAll(id => string.Equals(id, guild.Id, StringComparison.Ordinal));
        if (accept && !guild.IsMember(account.Id))
        {
            guild.MemberAccountIds.Add(account.Id);
            guild.UpdatedBy = account.Id;
            if (!account.GuildIds.Contains(guild.Id, StringComparer.Ordinal))
            {
                account.GuildIds.Add(guild.Id);
            }
        }

        return await SaveAsync(guild, [account], cancellationToken).ConfigureAwait(false);
    }

    public Task<ResultBase<Guild>> PromoteAsync(string guildId, PromoteGuildMasterRequest request, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => PromoteOnceAsync(guildId, request, cancellationToken));

    private async Task<ResultBase<Guild>> PromoteOnceAsync(string guildId, PromoteGuildMasterRequest request, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<Guild>();
        var (guild, master, error) = await LoadGuildAndAccountAsync(guildId, request?.ByAccountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsGuildMaster(master!.Id))
        {
            return ret.Fail("Only the guild master can make another member guild master.", ErrorCodes.Forbidden);
        }

        var promoted = request?.AccountId ?? "";
        if (!guild.IsMember(promoted))
        {
            return ret.Fail("The account isn't a member of this guild.", NotAMember);
        }

        if (guild.IsGuildMaster(promoted))
        {
            return ret.Ok(guild);
        }

        guild.GuildMasterAccountId = promoted;
        guild.UpdatedBy = master.Id;
        return await SaveAsync(guild, [], cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<Guild>> DeleteAsync(string guildId, string byAccountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Guild>();
        var (guild, master, error) = await LoadGuildAndAccountAsync(guildId, byAccountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsGuildMaster(master!.Id))
        {
            return ret.Fail("Only the guild master can delete the guild.", ErrorCodes.Forbidden);
        }

        var now = Now;
        var playing = guild.CharacterAssignments.Find(a =>
            a.AssignedAt + ClaimTimeout > now && !string.Equals(a.AccountId, master.Id, StringComparison.Ordinal));
        if (playing is not null)
        {
            var player = (await _accounts.GetAsync(playing.AccountId, cancellationToken).ConfigureAwait(false))?.Username ?? "Another member";
            return ret.Fail($"{player} is playing one of the guild's characters. A guild can't be deleted while it is being played.", GuildInPlay);
        }

        // Everyone the guild is written on: members lose it from their guilds, the invited from their invitations.
        var accounts = new List<Account>();
        foreach (var accountId in guild.MemberAccountIds.Concat(guild.Invitations.Select(i => i.AccountId)).Distinct(StringComparer.Ordinal))
        {
            var account = string.Equals(accountId, master.Id, StringComparison.Ordinal)
                ? master
                : await _accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                continue;
            }

            account.GuildIds.RemoveAll(id => string.Equals(id, guild.Id, StringComparison.Ordinal));
            account.InvitedToGuildIds.RemoveAll(id => string.Equals(id, guild.Id, StringComparison.Ordinal));
            accounts.Add(account);
        }

        var characters = await _characters.GetManyAsync(guild.CharacterIds, cancellationToken).ConfigureAwait(false);
        guild.UpdatedBy = master.Id;
        var saved = await _guilds.DeleteAsync(guild, characters, accounts, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(guild) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<IReadOnlyList<Character>>> ListCharactersAsync(string guildId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<IReadOnlyList<Character>>();
        var guild = await GetAsync(guildId, cancellationToken).ConfigureAwait(false);
        if (!guild.Success)
        {
            return ret.Fail(guild.ErrorMessage, guild.ErrorCode);
        }

        var characters = await _characters.GetManyAsync(guild.Result!.CharacterIds, cancellationToken).ConfigureAwait(false);
        return ret.Ok(characters.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public async Task<ResultBase<IReadOnlyList<RosterEntry>>> GetRosterAsync(string guildId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<IReadOnlyList<RosterEntry>>();
        var loaded = await GetAsync(guildId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success)
        {
            return ret.Fail(loaded.ErrorMessage, loaded.ErrorCode);
        }

        var guild = loaded.Result!;
        var characters = await _characters.GetManyAsync(guild.CharacterIds, cancellationToken).ConfigureAwait(false);
        var now = Now;
        var usernames = new Dictionary<string, string?>(StringComparer.Ordinal);
        var roster = new List<RosterEntry>();
        foreach (var character in characters.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            var entry = new RosterEntry { Character = character };
            var player = guild.GetActivePlayerOf(character.Id, now, ClaimTimeout);
            if (player is not null)
            {
                if (!usernames.TryGetValue(player, out var username))
                {
                    username = (await _accounts.GetAsync(player, cancellationToken).ConfigureAwait(false))?.Username;
                    usernames[player] = username;
                }

                entry.PlayerAccountId = player;
                entry.PlayerUsername = username;
                entry.PlayingSince = guild.CharacterAssignments.First(a => string.Equals(a.CharacterId, character.Id, StringComparison.Ordinal)).AssignedAt;
            }

            roster.Add(entry);
        }

        return ret.Ok(roster);
    }

    public async Task<ResultBase<Character>> CreateCharacterAsync(string guildId, CreateCharacterRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Character>();
        var firstName = CharacterRules.Clean(request?.FirstName);
        var lastName = CharacterRules.Clean(request?.LastName);
        var characterClass = CharacterRules.Clean(request?.Class);
        var invalid = CharacterRules.ValidatePersonName(firstName, "First name")
            ?? CharacterRules.ValidatePersonName(lastName, "Last name")
            ?? CharacterRules.ValidateClass(characterClass, _characterOptions.Value.EffectiveClasses)
            ?? CharacterRules.ValidateHealthPoints(request?.HealthPoints)
            ?? AppearanceRules.Validate(request?.Appearance, _characterOptions.Value.Appearance);
        if (invalid is not null)
        {
            return ret.Fail(invalid, ErrorCodes.Invalid);
        }

        var (guild, creator, error) = await LoadGuildAndAccountAsync(guildId, request?.CreatedByAccountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.IsMember(creator!.Id))
        {
            return ret.Fail("Only guild members can create the guild's characters.", NotAMember);
        }

        var character = new Character
        {
            GuildId = guild.Id,
            Name = Character.FullName(firstName!, lastName!),
            FirstName = firstName!,
            LastName = lastName!,
            Class = CharacterRules.NormalizeClass(characterClass, _characterOptions.Value.EffectiveClasses),
            HealthPoints = request?.HealthPoints ?? Character.DefaultHealthPoints,
            Attributes = _characterOptions.Value.ArchetypeOf(characterClass)?.Attributes.Copy() ?? new CharacterAttributes(),
            Skills = new Dictionary<string, int>(_characterOptions.Value.ArchetypeOf(characterClass)?.Skills ?? [], StringComparer.Ordinal),
            Appearance = AppearanceRules.Normalize(request?.Appearance, _characterOptions.Value.Appearance),
            CreatedBy = creator.Id,
            UpdatedBy = creator.Id,
        };
        guild.CharacterIds.Add(character.Id);
        guild.UpdatedBy = creator.Id;

        var saved = await _guilds.CreateCharacterAsync(guild, character, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(character) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public Task<ResultBase<Guild>> AssignPlayerAsync(string guildId, string characterId, AssignPlayerRequest request, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => AssignPlayerOnceAsync(guildId, characterId, request, cancellationToken));

    private async Task<ResultBase<Guild>> AssignPlayerOnceAsync(string guildId, string characterId, AssignPlayerRequest request, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<Guild>();
        var (guild, account, error) = await LoadGuildAndAccountAsync(guildId, request?.AccountId, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return ret.Fail(error.ErrorMessage, error.ErrorCode);
        }

        if (!guild!.OwnsCharacter(characterId))
        {
            return ret.Fail("The character doesn't belong to this guild.", CharacterNotInGuild);
        }

        if (!guild.IsMember(account!.Id))
        {
            return ret.Fail("Only guild members can play the guild's characters.", NotAMember);
        }

        var now = Now;
        var holder = guild.GetActivePlayerOf(characterId, now, ClaimTimeout);
        if (holder is not null && !string.Equals(holder, account.Id, StringComparison.Ordinal))
        {
            var holderName = (await _accounts.GetAsync(holder, cancellationToken).ConfigureAwait(false))?.Username ?? "Another member";
            return ret.Fail($"{holderName} is already playing this character.", CharacterTaken);
        }

        // One player per character, one character per player. Claiming your own character again renews the claim;
        // a timed-out claim by someone else is simply replaced.
        guild.CharacterAssignments.RemoveAll(a =>
            string.Equals(a.CharacterId, characterId, StringComparison.Ordinal)
            || string.Equals(a.AccountId, account.Id, StringComparison.Ordinal));
        guild.CharacterAssignments.Add(new CharacterAssignment
        {
            CharacterId = characterId,
            AccountId = account.Id,
            AssignedAt = now,
        });
        guild.UpdatedBy = account.Id;

        return await SaveAsync(guild, [], cancellationToken).ConfigureAwait(false);
    }

    public Task<ResultBase<Guild>> ReleasePlayerAsync(string guildId, string characterId, CancellationToken cancellationToken = default) =>
        RetryOnConflictAsync(() => ReleasePlayerOnceAsync(guildId, characterId, cancellationToken));

    private async Task<ResultBase<Guild>> ReleasePlayerOnceAsync(string guildId, string characterId, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<Guild>();
        var loaded = await GetAsync(guildId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success)
        {
            return loaded;
        }

        var guild = loaded.Result!;
        if (!guild.OwnsCharacter(characterId))
        {
            return ret.Fail("The character doesn't belong to this guild.", CharacterNotInGuild);
        }

        if (guild.CharacterAssignments.RemoveAll(a => string.Equals(a.CharacterId, characterId, StringComparison.Ordinal)) == 0)
        {
            return ret.Ok(guild);
        }

        return await SaveAsync(guild, [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Claims and releases all change the one guild record, so two players who press Play at the same moment (or a
    /// claim that meets a game server's release) collide on its version. Neither did anything wrong: the change is
    /// made again on the record as it now is, where a claim on the same character is seen and refused as taken.
    /// </summary>
    private static async Task<ResultBase<Guild>> RetryOnConflictAsync(Func<Task<ResultBase<Guild>>> change)
    {
        const int Attempts = 4;
        var result = await change().ConfigureAwait(false);
        for (var attempt = 1; attempt < Attempts && !result.Success && result.ErrorCode == ErrorCodes.Conflict; attempt++)
        {
            result = await change().ConfigureAwait(false);
        }

        return result;
    }

    private async Task<ResultBase<Guild>> SaveAsync(Guild guild, IReadOnlyList<Account> changedAccounts, CancellationToken cancellationToken)
    {
        var saved = await _guilds.SaveAsync(guild, changedAccounts, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase<Guild>().Ok(guild) : new ResultBase<Guild>().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    private async Task<Account?> FindAccountAsync(string? accountId, CancellationToken cancellationToken) =>
        Account.IsValidId<Account>(accountId) ? await _accounts.GetAsync(accountId!, cancellationToken).ConfigureAwait(false) : null;

    private async Task<(Guild? Guild, Account? Account, ResultBase? Error)> LoadGuildAndAccountAsync(
        string guildId, string? accountId, CancellationToken cancellationToken)
    {
        var guild = await GetAsync(guildId, cancellationToken).ConfigureAwait(false);
        if (!guild.Success)
        {
            return (null, null, guild);
        }

        var account = await FindAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        return account is null
            ? (null, null, new ResultBase().Fail("Account not found.", ErrorCodes.NotFound))
            : (guild.Result, account, null);
    }

    private static ResultBase<Guild> Found(Guild? guild) =>
        guild is null
            ? new ResultBase<Guild>().Fail("Guild not found.", ErrorCodes.NotFound)
            : new ResultBase<Guild>().Ok(guild);

    [GeneratedRegex(@"^[\p{L}\p{N}' -]{3,32}$")]
    private static partial Regex GuildNamePattern();
}
