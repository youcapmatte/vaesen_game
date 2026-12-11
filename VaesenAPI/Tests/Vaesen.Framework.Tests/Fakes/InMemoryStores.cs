using Newtonsoft.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>
/// In-memory stand-in for the DynamoDB repositories, with the same rules: reads return copies, writes check versions
/// and unique values, and multi-item writes are all or nothing. Register one instance for all store interfaces.
/// </summary>
public sealed partial class InMemoryDatabase : IAccountStore, ICharacterStore, IGuildStore, IPurchaseStore, IPlayTermsStore, IFriendStore, IConfigStore<GameVersion>
{
    private readonly Dictionary<string, BaseCore> _items = new(StringComparer.Ordinal);

    /// <summary>"{kind}#{lowercase value}" -> owner id.</summary>
    private readonly Dictionary<string, string> _reservations = new(StringComparer.Ordinal);

    private readonly Lock _lock = new();

    // ---- Accounts -------------------------------------------------------------------------------------------

    public Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken = default) => Task.FromResult(Read<Account>(accountId));

    public Task<Account?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read<Account>(Owner("USERNAME", username.Trim().ToLowerInvariant())));

    public Task<Account?> GetByAuth0UserIdAsync(string auth0UserId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read<Account>(Owner("AUTH0", auth0UserId)));

    public Task<ResultBase> UpdateAsync(Account account, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Update(account)], []));

    public Task<ItemAction<Account>> CreateAsync(Account account, CancellationToken cancellationToken = default)
    {
        var reservations = new List<(string, string, string, string)>
        {
            ("USERNAME", account.Username.Trim().ToLowerInvariant(), "Username is taken.", AccountRepository.UsernameTaken),
        };
        if (account.Auth0UserId is not null)
        {
            reservations.Add(("AUTH0", account.Auth0UserId, "This Auth0 user already has an account.", AccountRepository.Auth0UserTaken));
        }

        var result = Commit([Create(account)], reservations.Select(r => (r.Item1, r.Item2, account.Id, r.Item3, r.Item4)).ToList());
        var ret = new ItemAction<Account>();
        if (result.Success)
        {
            ret.Ok(account);
        }
        else
        {
            ret.Fail(result.ErrorMessage, result.ErrorCode);
        }

        return Task.FromResult(ret);
    }

    public Task<Account?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read<Account>(Owner("EMAIL", email.Trim().ToLowerInvariant())));

    public Task<ResultBase> SetEmailAsync(Account account, string? previousEmail, CancellationToken cancellationToken = default)
    {
        var newKey = string.IsNullOrWhiteSpace(account.Email) ? null : account.Email.Trim().ToLowerInvariant();
        var oldKey = string.IsNullOrWhiteSpace(previousEmail) ? null : previousEmail.Trim().ToLowerInvariant();
        var holdsOld = oldKey is not null && oldKey != newKey && Owner("EMAIL", oldKey) == account.Id;
        var holdsNew = newKey is not null && Owner("EMAIL", newKey) == account.Id;
        return Task.FromResult(Commit(
            [Update(account)],
            newKey is null || holdsNew ? [] : [("EMAIL", newKey, account.Id, "Another account has this e-mail address.", AccountRepository.EmailTaken)],
            releases: holdsOld ? [("EMAIL", oldKey!, account.Id)] : []));
    }

    public Task<ResultBase> LinkAuth0UserAsync(Account account, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit(
            [Update(account)],
            [("AUTH0", account.Auth0UserId!, account.Id, "This Auth0 user already has an account.", AccountRepository.Auth0UserTaken)]));

    // ---- Characters -----------------------------------------------------------------------------------------

    Task<Character?> ICharacterStore.GetAsync(string characterId, CancellationToken cancellationToken) => Task.FromResult(Read<Character>(characterId));

    Task<Character?> ICharacterStore.GetByNameAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(Read<Character>(Owner("CHARNAME", name.Trim().ToLowerInvariant())));

    public Task<ResultBase> UpdateAsync(Character character, string previousName, CancellationToken cancellationToken = default)
    {
        var newKey = character.Name.Trim().ToLowerInvariant();
        var oldKey = previousName.Trim().ToLowerInvariant();
        return Task.FromResult(string.Equals(newKey, oldKey, StringComparison.Ordinal)
            ? Commit([Update(character)], [])
            : Commit(
                [Update(character)],
                [("CHARNAME", newKey, character.Id, "That character name is taken.", CharacterRepository.NameTaken)],
                releases: [("CHARNAME", oldKey, character.Id)]));
    }

    public Task<IReadOnlyList<Character>> GetManyAsync(IReadOnlyCollection<string> characterIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Character>>(characterIds.Select(Read<Character>).OfType<Character>().ToList());

    public Task<IReadOnlyList<Character>> ListByGuildAsync(string guildId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            IReadOnlyList<Character> characters = _items.Values.OfType<Character>()
                .Where(c => string.Equals(c.GuildId, guildId, StringComparison.Ordinal) && !c.IsDeleted)
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .Select(Clone)
                .ToList();
            return Task.FromResult(characters);
        }
    }

    // ---- Guilds ---------------------------------------------------------------------------------------------

    Task<Guild?> IGuildStore.GetAsync(string guildId, CancellationToken cancellationToken) => Task.FromResult(Read<Guild>(guildId));

    public Task<Guild?> GetByNameAsync(string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read<Guild>(Owner("GUILDNAME", name.Trim().ToLowerInvariant())));

    Task<IReadOnlyList<Guild>> IGuildStore.GetManyAsync(IReadOnlyCollection<string> guildIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guild>>(guildIds.Select(Read<Guild>).OfType<Guild>().ToList());

    public Task<ResultBase> CreateAsync(Guild guild, Account founder, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit(
            [Create(guild), Update(founder)],
            [("GUILDNAME", guild.Name.Trim().ToLowerInvariant(), guild.Id, "That guild name is taken.", GuildRepository.NameTaken)]));

    public Task<ResultBase> SaveAsync(Guild guild, IReadOnlyList<Account> changedAccounts, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Update(guild), .. changedAccounts.Select(Update)], []));

    public Task<ResultBase> CreateCharacterAsync(Guild guild, Character character, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit(
            [Create(character), Update(guild)],
            [("CHARNAME", character.Name.Trim().ToLowerInvariant(), character.Id, "That character name is taken.", CharacterRepository.NameTaken)]));

    public Task<ResultBase> DeleteCharacterAsync(Guild guild, Character character, CancellationToken cancellationToken = default)
    {
        character.IsDeleted = true;
        return Task.FromResult(Commit(
            [Update(character), Update(guild)],
            [],
            releases: [("CHARNAME", character.Name.Trim().ToLowerInvariant(), character.Id)]));
    }

    public Task<ResultBase> DeleteAsync(Guild guild, IReadOnlyList<Character> characters, IReadOnlyList<Account> changedAccounts, CancellationToken cancellationToken = default)
    {
        guild.IsDeleted = true;
        foreach (var character in characters)
        {
            character.IsDeleted = true;
        }

        return Task.FromResult(Commit(
            [Update(guild), .. characters.Select(Update), .. changedAccounts.Select(Update)],
            [],
            releases:
            [
                ("GUILDNAME", guild.Name.Trim().ToLowerInvariant(), guild.Id),
                .. characters.Select(c => ("CHARNAME", c.Name.Trim().ToLowerInvariant(), c.Id)),
            ]));
    }

    // ---- Configs --------------------------------------------------------------------------------------------

    Task<Config<GameVersion>?> IConfigStore<GameVersion>.GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Read<Config<GameVersion>>(Config<GameVersion>.FixedId));

    Task<ItemAction<Config<GameVersion>>> IConfigStore<GameVersion>.SaveAsync(Config<GameVersion> config, CancellationToken cancellationToken)
    {
        var result = Commit([config.Version == 0 ? Create(config) : Update(config)], []);
        var ret = new ItemAction<Config<GameVersion>>();
        if (result.Success)
        {
            ret.Ok(config);
        }
        else
        {
            ret.Fail(result.ErrorMessage, result.ErrorCode);
        }

        return Task.FromResult(ret);
    }

    // ---- Purchases ------------------------------------------------------------------------------------------

    Task<Purchase?> IPurchaseStore.GetAsync(string purchaseId, CancellationToken cancellationToken) => Task.FromResult(Read<Purchase>(purchaseId));

    public Task<IReadOnlyList<Purchase>> ListByAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<Purchase>>(_items.Values
                .OfType<Purchase>()
                .Where(p => p.AccountId == accountId && !p.IsDeleted)
                .OrderBy(p => p.ProductId, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal)
                .Select(Clone)
                .ToList());
        }
    }

    public Task<ResultBase> CreateAsync(Purchase purchase, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Create(purchase)], []));

    public Task<ResultBase> UpdateAsync(Purchase purchase, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Update(purchase)], []));

    // ---- Terms for playing ----------------------------------------------------------------------------------

    public Task<IReadOnlyList<PlayTerms>> ListTermsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<PlayTerms>(_ => true, t => (t.Key, t.Number)));

    public Task<ResultBase> PublishAsync(PlayTerms terms, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit(
            [Create(terms)],
            [("PLAYTERMS", $"{terms.Key}#{terms.Number}", terms.Id, "Someone else just published a version of these terms.", ErrorCodes.Conflict)]));

    public Task<IReadOnlyList<PlayTermsAcceptance>> GetAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<PlayTermsAcceptance>(a => ids.Contains(a.Id), a => (a.Key, a.Number)));

    public Task<IReadOnlyList<PlayTermsAcceptance>> ListAcceptancesAsync(string accountId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<PlayTermsAcceptance>(a => a.AccountId == accountId, a => (a.Key, a.Number)));

    public Task<ResultBase> AcceptAsync(PlayTermsAcceptance acceptance, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Create(acceptance)], []));

    // ---- Friends --------------------------------------------------------------------------------------------

    public Task<IReadOnlyList<FriendLink>> GetLinksAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<FriendLink>(l => ids.Contains(l.Id), l => (l.Id, 0)));

    public Task<IReadOnlyList<FriendLink>> ListLinksAsync(string ownerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<FriendLink>(l => l.OwnerId == ownerId, l => (l.OtherId, 0)));

    public Task<IReadOnlyList<Inbox>> GetInboxesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<Inbox>(i => ids.Contains(i.Id), i => (i.Id, 0)));

    public Task<ResultBase> SaveAsync(
        IReadOnlyList<FriendLink> links, ChatMessage? message = null, IReadOnlyList<Inbox>? inboxes = null, CancellationToken cancellationToken = default)
    {
        var writes = links.Select(l => l.Version == 0 ? Create(l) : Update(l)).ToList();
        if (message is not null)
        {
            writes.Add(Create(message));
        }

        writes.AddRange((inboxes ?? []).Select(i => i.Version == 0 ? Create(i) : Update(i)));

        return Task.FromResult(Commit(writes, []));
    }

    public Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(string accountId, string otherId, int limit, DateTime? before, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ChatMessage>>(ListItems<ChatMessage>(
                m => ((m.FromId == accountId && m.ToId == otherId) || (m.FromId == otherId && m.ToId == accountId)) && (before is null || m.SentAt < before),
                m => (m.SentAt.ToString("o"), 0))
            .TakeLast(limit).ToList());

    public Task<IReadOnlyList<Presence>> GetPresencesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<Presence>(p => ids.Contains(p.Id), p => (p.Id, 0)));

    public Task<bool> SavePresenceAsync(Presence presence, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([presence.Version == 0 ? Create(presence) : Update(presence)], []).Success);

    private IReadOnlyList<T> ListItems<T>(Func<T, bool> where, Func<T, (string, int)> order) where T : BaseCore
    {
        lock (_lock)
        {
            return _items.Values.OfType<T>().Where(i => !i.IsDeleted && where(i)).OrderBy(order).Select(Clone).ToList();
        }
    }

    // ---- Storage --------------------------------------------------------------------------------------------

    private sealed record Write(BaseCore Item, bool IsCreate, int ExpectedVersion);

    private static Write Create(BaseCore item) => new(item, IsCreate: true, ExpectedVersion: 0);

    private static Write Update(BaseCore item) => new(item, IsCreate: false, ExpectedVersion: item.Version);

    /// <summary>Applies all writes and reservations, or none. Same error codes as the DynamoDB repositories.</summary>
    private ResultBase Commit(
        IReadOnlyList<Write> writes,
        IReadOnlyList<(string Kind, string Value, string OwnerId, string Message, string Code)> reservations,
        IReadOnlyList<(string Kind, string Value, string OwnerId)>? releases = null)
    {
        var ret = new ResultBase();
        lock (_lock)
        {
            foreach (var write in writes)
            {
                _items.TryGetValue(write.Item.Id, out var stored);
                if (write.IsCreate && stored is not null)
                {
                    return ret.Fail("An item with this id already exists.", ErrorCodes.Conflict);
                }

                if (!write.IsCreate && (stored is null || stored.Version != write.ExpectedVersion))
                {
                    return ret.Fail("The item was changed or removed by someone else. Reload and try again.", ErrorCodes.Conflict);
                }
            }

            foreach (var reservation in reservations)
            {
                if (_reservations.ContainsKey($"{reservation.Kind}#{reservation.Value}"))
                {
                    return ret.Fail(reservation.Message, reservation.Code);
                }
            }

            foreach (var release in releases ?? [])
            {
                if (!string.Equals(_reservations.GetValueOrDefault($"{release.Kind}#{release.Value}"), release.OwnerId, StringComparison.Ordinal))
                {
                    return ret.Fail("The reservation is held by someone else.", ErrorCodes.Conflict);
                }
            }

            var now = DateTime.UtcNow;
            foreach (var write in writes)
            {
                if (write.IsCreate)
                {
                    write.Item.CreatedAt = now;
                    write.Item.Version = 0;
                }

                write.Item.UpdatedAt = now;
                write.Item.Version++;
                _items[write.Item.Id] = Clone(write.Item);
            }

            foreach (var reservation in reservations)
            {
                _reservations[$"{reservation.Kind}#{reservation.Value}"] = reservation.OwnerId;
            }

            foreach (var release in releases ?? [])
            {
                _reservations.Remove($"{release.Kind}#{release.Value}");
            }
        }

        return ret.Ok();
    }

    private T? Read<T>(string? id) where T : BaseCore
    {
        if (id is null)
        {
            return null;
        }

        lock (_lock)
        {
            return _items.TryGetValue(id, out var item) && item is T typed && !typed.IsDeleted ? Clone(typed) : null;
        }
    }

    private string? Owner(string kind, string value)
    {
        lock (_lock)
        {
            return _reservations.GetValueOrDefault($"{kind}#{value}");
        }
    }

    private static T Clone<T>(T item) where T : BaseCore =>
        (T)JsonConvert.DeserializeObject(JsonConvert.SerializeObject(item), item.GetType())!;
}
