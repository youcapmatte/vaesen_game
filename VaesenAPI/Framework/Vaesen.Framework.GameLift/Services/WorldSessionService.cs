using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.GameLift.Models;

namespace Vaesen.Framework.GameLift.Services;

/// <summary>
/// Gets characters into world instances: finds (or starts) the instance's game session and reserves a player session
/// on it. Play puts a character back where it just was (if that instance still runs and it left recently), else in its
/// guild's hub. Travelling between worlds is just entering another one; the client then connects to the returned address.
/// </summary>
public sealed class WorldSessionService(
    IGameLiftGateway gameLift,
    ISubscriptionService subscriptions,
    ICharacterStore characters,
    IGuildStore guilds,
    IGuildService guildService,
    IAccountStore accounts,
    IFriendStore friendStore,
    IFriendService friendService,
    FriendWorldService whereabouts,
    TimeProvider timeProvider,
    IOptions<SessionsOptions> options)
{
    // Serialises find-or-create per instance so concurrent joins don't start duplicate game sessions.
    // Only covers a single API instance; multiple instances will need a distributed lock.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InstanceLocks = new();

    public IReadOnlyList<WorldDefinition> Worlds => options.Value.Worlds;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;


    /// <summary>Joins a shared world by id (one session for everyone).</summary>
    public async Task<JoinWorldResult> JoinAsync(string worldId, string playerId, CancellationToken cancellationToken)
    {
        var world = FindWorld(worldId);
        if (world is null || world.IsPerGuild)
        {
            // A guild's own world is entered with a character (enter, travel), never by its id alone.
            return JoinWorldResult.UnknownWorld();
        }

        if (!await subscriptions.HasActiveSubscriptionAsync(playerId, cancellationToken))
        {
            return JoinWorldResult.NoSubscription();
        }

        return await JoinInstanceAsync(world, world.GetSessionName(null), guildId: null, playerId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts <paramref name="characterId"/>, played by <paramref name="accountId"/>, into the world: back into the
    /// instance it just left if that's still running and it left within <see cref="SessionsOptions.ReturnWindow"/>,
    /// otherwise its guild's hub. Renews the account's claim on the character and records where it's going.
    /// </summary>
    public async Task<JoinWorldResult> EnterWorldAsync(string accountId, string characterId, CancellationToken cancellationToken)
    {
        var character = Character.IsValidId<Character>(characterId)
            ? await characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false)
            : null;
        if (character is null)
        {
            return JoinWorldResult.CharacterNotFound();
        }

        var guild = await guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
        if (guild is null || !string.Equals(guild.GetPlayerOf(character.Id), accountId, StringComparison.Ordinal))
        {
            return JoinWorldResult.NotYourCharacter();
        }

        if (!await subscriptions.HasActiveSubscriptionAsync(accountId, cancellationToken))
        {
            return JoinWorldResult.NoSubscription();
        }

        // Where to: the instance it just left, if it may return there, else the guild's hub.
        var (world, sessionName) = await GetReturnInstanceAsync(character, cancellationToken).ConfigureAwait(false);
        if (world is null)
        {
            world = Worlds.FirstOrDefault(w => w.IsGuildHub);
            if (world is null)
            {
                return JoinWorldResult.NoHub();
            }

            sessionName = world.GetSessionName(guild.Id);
        }

        // Playing keeps the claim on the character fresh.
        await guildService.AssignPlayerAsync(guild.Id, character.Id, new AssignPlayerRequest { AccountId = accountId }, cancellationToken).ConfigureAwait(false);

        var result = await JoinInstanceAsync(world, sessionName!, guild.Id, character.Id, cancellationToken).ConfigureAwait(false);
        if (result.Status == JoinWorldStatus.Ready)
        {
            await SetLocationAsync(character, new CharacterLocation { WorldId = world.Id, SessionName = sessionName!, EnteredAt = Now }, cancellationToken)
                .ConfigureAwait(false);
        }

        return result with { SessionName = sessionName };
    }

    /// <summary>A game server reports that a character left its world (logged out or lost the connection).</summary>
    /// <summary>
    /// Takes a character its player is playing from where it is to a shared world, such as the level of a case: the
    /// carriage from the hub. As <see cref="JoinAsync"/>, but for a character, so the world becomes where the character
    /// is (and its voice room).
    /// </summary>
    public async Task<JoinWorldResult> TravelAsync(string accountId, string characterId, string worldId, CancellationToken cancellationToken)
    {
        // Any world can be travelled to, the guild's hub included: that is the carriage home.
        var world = FindWorld(worldId);
        if (world is null)
        {
            return JoinWorldResult.UnknownWorld();
        }

        var character = Character.IsValidId<Character>(characterId)
            ? await characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false)
            : null;
        if (character is null)
        {
            return JoinWorldResult.CharacterNotFound();
        }

        var guild = await guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
        if (guild is null || !string.Equals(guild.GetPlayerOf(character.Id), accountId, StringComparison.Ordinal))
        {
            return JoinWorldResult.NotYourCharacter();
        }

        if (!await subscriptions.HasActiveSubscriptionAsync(accountId, cancellationToken))
        {
            return JoinWorldResult.NoSubscription();
        }

        // The level of a mystery: the player must have bought it. Each player is asked as they travel, so everyone
        // who is there owns it. The run they come to is their guild's.
        if (!string.IsNullOrWhiteSpace(world.MysteryId)
            && (await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false))?.OwnsMystery(world.MysteryId) != true)
        {
            return JoinWorldResult.MysteryNotOwned(world);
        }

        var sessionName = world.GetSessionName(guild.Id);
        var result = await JoinInstanceAsync(world, sessionName, guild.Id, character.Id, cancellationToken).ConfigureAwait(false);
        if (result.Status == JoinWorldStatus.Ready)
        {
            await SetLocationAsync(character, new CharacterLocation { WorldId = world.Id, SessionName = sessionName, EnteredAt = Now }, cancellationToken)
                .ConfigureAwait(false);
        }

        return result with { SessionName = sessionName };
    }

    /// <summary>
    /// Takes a character its player is playing to where a friend is: that very instance, which must be running. The
    /// same is asked as for travelling there. For a guild's own world the character must be of that guild; someone who
    /// is not in it, and whom the friend has asked to come, is invited to the guild when the friend may do that.
    /// </summary>
    public async Task<JoinWorldResult> JoinFriendAsync(Account caller, string friendId, string characterId, CancellationToken cancellationToken)
    {
        var link = Account.IsValidId<Account>(friendId)
            ? (await friendStore.GetLinksAsync([FriendLink.IdFor(caller.Id, friendId)], cancellationToken).ConfigureAwait(false)).FirstOrDefault()
            : null;
        if (link is not { State: FriendState.Friends }
            || await accounts.GetAsync(friendId, cancellationToken).ConfigureAwait(false) is not { } friend)
        {
            return JoinWorldResult.Refused(FriendService.NotFriends, "You are not friends with this player.");
        }

        // Who looks offline is not to be found by trying to join them, unless they asked the caller to come.
        var invited = link.InviteAt(Now) is not null;
        var presence = (await friendStore.GetPresencesAsync([Presence.IdFor(friendId)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        var where = !invited && presence?.Choice == StatusChoice.Invisible
            ? null
            : await whereabouts.FindAsync(friendId, cancellationToken).ConfigureAwait(false);
        if (where is null
            || !where.World.OwnsSession(where.SessionName)
            || await gameLift.FindWorldSessionAsync(where.SessionName, cancellationToken).ConfigureAwait(false) is null)
        {
            return JoinWorldResult.Refused("friend_not_in_world", $"{friend.Username} is not in the world right now.");
        }

        if (where.World.IsPerGuild && !where.Guild.IsMember(caller.Id))
        {
            return await AskIntoGuildAsync(caller, friend, where.Guild, invited, cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(where.World.MysteryId) && !caller.OwnsMystery(where.World.MysteryId))
        {
            return JoinWorldResult.MysteryNotOwned(where.World);
        }

        // Asked before a character is chosen: that is all that is missing.
        if (string.IsNullOrEmpty(characterId) && !where.World.IsPerGuild)
        {
            return JoinWorldResult.Refused("character_needed", $"Choose a character to join {friend.Username}.");
        }

        var character = Character.IsValidId<Character>(characterId)
            ? await characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false)
            : null;
        if (character is null && !string.IsNullOrEmpty(characterId))
        {
            return JoinWorldResult.CharacterNotFound();
        }

        if (character is null || (where.World.IsPerGuild && character.GuildId != where.Guild.Id))
        {
            return JoinWorldResult.Refused("other_character_needed",
                $"{friend.Username} is playing with the guild {where.Guild.Name}. Choose a character in that guild to join them.");
        }

        var guild = await guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
        if (guild is null || !string.Equals(guild.GetPlayerOf(character.Id), caller.Id, StringComparison.Ordinal))
        {
            return JoinWorldResult.NotYourCharacter();
        }

        if (!await subscriptions.HasActiveSubscriptionAsync(caller.Id, cancellationToken))
        {
            return JoinWorldResult.NoSubscription();
        }

        await guildService.AssignPlayerAsync(guild.Id, character.Id, new AssignPlayerRequest { AccountId = caller.Id }, cancellationToken).ConfigureAwait(false);
        var result = await JoinInstanceAsync(where.World, where.SessionName, guild.Id, character.Id, cancellationToken).ConfigureAwait(false);
        if (result.Status == JoinWorldStatus.Ready)
        {
            await SetLocationAsync(character, new CharacterLocation { WorldId = where.World.Id, SessionName = where.SessionName, EnteredAt = Now }, cancellationToken)
                .ConfigureAwait(false);
            if (link.InvitedAt is not null)
            {
                await friendService.AnswerInviteAsync(caller, friendId, cancellationToken).ConfigureAwait(false);
            }
        }

        return result with { SessionName = where.SessionName };
    }

    /// <summary>What someone outside the guild is told, after the guild master's invitation to come was made one to the guild.</summary>
    private async Task<JoinWorldResult> AskIntoGuildAsync(Account caller, Account friend, Guild guild, bool invited, CancellationToken cancellationToken)
    {
        var asked = guild.IsInvited(caller.Id)
            || (invited && guild.IsGuildMaster(friend.Id)
                && (await guildService.InviteAsync(guild.Id, new InviteMemberRequest { InvitedByAccountId = friend.Id, Username = caller.Username }, cancellationToken)
                    .ConfigureAwait(false)).Success);
        return asked
            ? JoinWorldResult.Refused("guild_invitation_sent",
                $"{friend.Username} is playing with the guild {guild.Name}, which has invited you. Accept the invitation and make a character there to join them.")
            : JoinWorldResult.Refused("guild_required",
                $"{friend.Username} is playing with the guild {guild.Name}. Ask its guild master to invite you to join them.");
    }

    /// <summary>
    /// A game server reports that a character left it. <paramref name="sessionName"/> is the instance the server runs,
    /// where it knows it: a character that travelled between worlds enters the new one before the old one's server
    /// reports it gone, and that late report must not close its new location or free it for another player.
    /// </summary>
    public async Task<bool> CharacterLeftAsync(string characterId, string? sessionName, CancellationToken cancellationToken)
    {
        var character = await characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (character is null)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(sessionName) && character.LastLocation is { LeftAt: null } current
            && !string.Equals(current.SessionName, sessionName, StringComparison.Ordinal))
        {
            // It left that server for another instance, where it still is.
            return true;
        }

        if (character.LastLocation is { LeftAt: null } location)
        {
            location.LeftAt = Now;
            await SetLocationAsync(character, location, cancellationToken).ConfigureAwait(false);
        }

        // Free the character for the guild's other members; Play claims it again when its player comes back.
        await guildService.ReleasePlayerAsync(character.GuildId, character.Id, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>A game server reports the characters that are in its world: their players' claims stay fresh.</summary>
    public async Task HeartbeatAsync(IReadOnlyCollection<string> characterIds, CancellationToken cancellationToken)
    {
        foreach (var character in await characters.GetManyAsync(characterIds, cancellationToken).ConfigureAwait(false))
        {
            var guild = await guilds.GetAsync(character.GuildId, cancellationToken).ConfigureAwait(false);
            var player = guild?.GetPlayerOf(character.Id);
            if (player is not null)
            {
                await guildService.AssignPlayerAsync(guild!.Id, character.Id, new AssignPlayerRequest { AccountId = player }, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<(WorldDefinition? World, string? SessionName)> GetReturnInstanceAsync(Character character, CancellationToken cancellationToken)
    {
        var location = character.LastLocation;
        if (location is null || (location.LeftAt is { } leftAt && Now - leftAt > options.Value.ReturnWindow))
        {
            return (null, null);
        }

        var world = FindWorld(location.WorldId);
        if (world is null || !world.OwnsSession(location.SessionName))
        {
            return (null, null);
        }

        // Only while it's still running: a closed instance (a finished dungeon) can't be returned to.
        var session = await gameLift.FindWorldSessionAsync(location.SessionName, cancellationToken).ConfigureAwait(false);
        return session is null ? (null, null) : (world, location.SessionName);
    }

    private async Task<JoinWorldResult> JoinInstanceAsync(WorldDefinition world, string sessionName, string? guildId, string playerId, CancellationToken cancellationToken)
    {
        var instanceLock = InstanceLocks.GetOrAdd(sessionName, _ => new SemaphoreSlim(1, 1));
        GameSessionInfo session;
        await instanceLock.WaitAsync(cancellationToken);
        try
        {
            session = await gameLift.FindWorldSessionAsync(sessionName, cancellationToken)
                ?? await gameLift.CreateWorldSessionAsync(world, sessionName, guildId, cancellationToken);
        }
        finally
        {
            instanceLock.Release();
        }

        if (session.State != GameSessionState.Active)
        {
            return JoinWorldResult.Starting(world);
        }

        var playerSession = await gameLift.CreatePlayerSessionAsync(session.GameSessionId, playerId, cancellationToken);
        return playerSession is null
            ? JoinWorldResult.Full(world)
            : JoinWorldResult.Ready(world, playerSession);
    }

    private async Task SetLocationAsync(Character character, CharacterLocation location, CancellationToken cancellationToken)
    {
        character.LastLocation = location;
        character.UpdatedAt = Now;
        await characters.UpdateAsync(character, character.Name, cancellationToken).ConfigureAwait(false);
    }

    private WorldDefinition? FindWorld(string worldId) =>
        Worlds.FirstOrDefault(w => string.Equals(w.Id, worldId, StringComparison.OrdinalIgnoreCase));
}

public enum JoinWorldStatus
{
    Ready,
    Starting,
    Full,
    UnknownWorld,
    NoSubscription,
    CharacterNotFound,
    NotYourCharacter,
    NoHub,
    MysteryNotOwned,

    /// <summary>For a reason that is said with a code of its own (<see cref="JoinWorldResult.Reason"/>).</summary>
    Refused,
}

public sealed record JoinWorldResult(JoinWorldStatus Status, WorldDefinition? World, PlayerSessionInfo? PlayerSession)
{
    /// <summary>The instance (game session name) entered, for EnterWorld.</summary>
    public string? SessionName { get; init; }

    /// <summary>For <see cref="JoinWorldStatus.Refused"/>: the error code, and what to tell the player.</summary>
    public (string Code, string Message)? Reason { get; init; }

    public static JoinWorldResult Refused(string code, string message) => new(JoinWorldStatus.Refused, null, null) { Reason = (code, message) };

    public static JoinWorldResult Ready(WorldDefinition world, PlayerSessionInfo session) => new(JoinWorldStatus.Ready, world, session);
    public static JoinWorldResult Starting(WorldDefinition world) => new(JoinWorldStatus.Starting, world, null);
    public static JoinWorldResult Full(WorldDefinition world) => new(JoinWorldStatus.Full, world, null);
    public static JoinWorldResult UnknownWorld() => new(JoinWorldStatus.UnknownWorld, null, null);
    public static JoinWorldResult NoSubscription() => new(JoinWorldStatus.NoSubscription, null, null);
    public static JoinWorldResult CharacterNotFound() => new(JoinWorldStatus.CharacterNotFound, null, null);
    public static JoinWorldResult NotYourCharacter() => new(JoinWorldStatus.NotYourCharacter, null, null);
    public static JoinWorldResult MysteryNotOwned(WorldDefinition world) => new(JoinWorldStatus.MysteryNotOwned, world, null);
    public static JoinWorldResult NoHub() => new(JoinWorldStatus.NoHub, null, null);
}
