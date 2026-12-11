using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.GameLift.Services;

/// <summary>Where a player is: the world, its running instance, and for a guild's own world whose.</summary>
public sealed record PlayerWhereabouts(WorldDefinition World, string SessionName, Guild Guild, string CharacterId);

/// <summary>
/// Where players are in the game's world, and who could follow them there. A player is where the character is that they
/// are playing: one they have a fresh claim on (the game servers renew it) and that has not left its world.
/// </summary>
public sealed class FriendWorldService(
    IAccountStore accounts,
    IGuildStore guilds,
    ICharacterStore characters,
    TimeProvider timeProvider,
    IOptions<SessionsOptions> sessions,
    IOptions<GuildOptions> guildOptions) : IFriendWorlds
{
    /// <summary>A friends list is asked for every few seconds, and its friends are on other lists too.</summary>
    private static readonly TimeSpan KnownFor = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, PlayerWhereabouts? Where)> _known = new(StringComparer.Ordinal);

    public async Task<IReadOnlySet<string>> WhomCanJoinAsync(Account caller, IReadOnlyCollection<string> friendIds, CancellationToken cancellationToken = default)
    {
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        if (caller.GuildIds.Count == 0)
        {
            // Without a guild there is no character to go with.
            return reachable;
        }

        foreach (var friendId in friendIds)
        {
            if (await FindRecentlyAsync(friendId, cancellationToken).ConfigureAwait(false) is { } where
                && (!where.World.IsPerGuild || caller.GuildIds.Contains(where.Guild.Id, StringComparer.Ordinal))
                && (string.IsNullOrWhiteSpace(where.World.MysteryId) || caller.OwnsMystery(where.World.MysteryId)))
            {
                reachable.Add(friendId);
            }
        }

        return reachable;
    }

    /// <summary>Where the player is now, or null when they are in no world.</summary>
    public async Task<PlayerWhereabouts?> FindAsync(string accountId, CancellationToken cancellationToken)
    {
        if (await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false) is not { GuildIds.Count: > 0 } account)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var claims = (await guilds.GetManyAsync(account.GuildIds, cancellationToken).ConfigureAwait(false))
            .SelectMany(guild => guild.CharacterAssignments
                .Where(a => a.AccountId == accountId && a.AssignedAt + guildOptions.Value.CharacterClaimTimeout > now)
                .Select(a => (Guild: guild, a.CharacterId)))
            .ToList();
        if (claims.Count == 0)
        {
            return null;
        }

        // Someone in several guilds may have a claim left in each; the world entered last is where they are.
        return (await characters.GetManyAsync(claims.Select(c => c.CharacterId).ToList(), cancellationToken).ConfigureAwait(false))
            .Where(character => character.LastLocation is { LeftAt: null })
            .OrderByDescending(character => character.LastLocation!.EnteredAt)
            .Select(character => sessions.Value.Worlds.FirstOrDefault(w => string.Equals(w.Id, character.LastLocation!.WorldId, StringComparison.OrdinalIgnoreCase)) is { } world
                ? new PlayerWhereabouts(world, character.LastLocation!.SessionName, claims.Find(c => c.CharacterId == character.Id).Guild, character.Id)
                : null)
            .FirstOrDefault(where => where is not null);
    }

    private async Task<PlayerWhereabouts?> FindRecentlyAsync(string accountId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (_known.TryGetValue(accountId, out var known) && now - known.At < KnownFor)
        {
            return known.Where;
        }

        var where = await FindAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (_known.Count > 10_000)
        {
            _known.Clear();
        }

        _known[accountId] = (now, where);
        return where;
    }
}
