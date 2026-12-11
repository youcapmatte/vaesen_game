using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// Friends, across every Norse Games game: asking, answering, blocking, messages and who is online. A person is
/// found by their NorseID, which is their account's username. The acting account is always the signed-in caller's.
/// </summary>
public interface IFriendService
{
    /// <summary>
    /// The caller's friends list. Asked for every few seconds by an open launcher, which is also how others see that
    /// the caller is online and what they play.
    /// </summary>
    /// <param name="idle">How long ago the caller last touched their computer: long enough makes them away.</param>
    Task<ResultBase<FriendsView>> SyncAsync(Account caller, string? playing, TimeSpan idle, CancellationToken cancellationToken = default);

    /// <summary>The caller closes their launcher or signs out: they are offline at once, not only when the silence is noticed.</summary>
    Task<ResultBase<bool>> LeaveAsync(Account caller, CancellationToken cancellationToken = default);

    /// <summary>Asks someone to be friends. When they have asked the caller already, the two are friends at once.</summary>
    Task<ResultBase<FriendsView>> RequestAsync(Account caller, string norseId, CancellationToken cancellationToken = default);

    /// <summary>Whether others may ask the caller to be friends. Those who have asked already still wait for an answer.</summary>
    Task<ResultBase<FriendsView>> SetUsersCanAddAsync(Account caller, bool usersCanAdd, CancellationToken cancellationToken = default);

    /// <summary>How the caller looks to their friends, until they choose something else.</summary>
    Task<ResultBase<FriendsView>> SetStatusAsync(Account caller, StatusChoice choice, CancellationToken cancellationToken = default);

    Task<ResultBase<FriendsView>> AcceptAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    /// <summary>Ends a friendship, declines a request or takes the caller's own back. Nothing between them: nothing happens.</summary>
    Task<ResultBase<FriendsView>> RemoveAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    /// <summary>Ends whatever is between them, and hides what the other sends from then on. The other is not told.</summary>
    Task<ResultBase<FriendsView>> BlockAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    Task<ResultBase<FriendsView>> UnblockAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    /// <summary>The newest messages with a friend, oldest of them first; earlier ones with <paramref name="before"/>.</summary>
    Task<ResultBase<IReadOnlyList<ChatMessageView>>> ListMessagesAsync(Account caller, string otherId, DateTime? before, CancellationToken cancellationToken = default);

    Task<ResultBase<ChatMessageView>> SendAsync(Account caller, string otherId, string text, CancellationToken cancellationToken = default);

    /// <summary>The caller has seen every message from this friend.</summary>
    Task<ResultBase<FriendsView>> MarkReadAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    /// <summary>The caller has looked at their notifications. They stay in the list.</summary>
    Task<ResultBase<FriendsView>> ReadNotificationsAsync(Account caller, CancellationToken cancellationToken = default);

    /// <summary>Empties the caller's list of notifications. Requests stay to be answered.</summary>
    Task<ResultBase<FriendsView>> ClearNotificationsAsync(Account caller, CancellationToken cancellationToken = default);

    /// <summary>Asks a friend to come and play. Holds for <see cref="FriendLink.InviteLasts"/>; asking again starts it anew.</summary>
    Task<ResultBase<FriendsView>> InviteAsync(Account caller, string otherId, string? gameId, CancellationToken cancellationToken = default);

    /// <summary>The caller says no thanks to a friend's invitation, or has followed it. The friend is not told.</summary>
    Task<ResultBase<FriendsView>> AnswerInviteAsync(Account caller, string otherId, CancellationToken cancellationToken = default);

    /// <summary>Tells an account that someone gave it something.</summary>
    Task NotifyGiftAsync(string accountId, Account from, string productName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes an account's NorseID, as it is now, wherever it was copied: its friends' lists and their notifications.
    /// May be run again: what is right already is left alone.
    /// </summary>
    Task FollowNameAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes everything about an account: what is between it and others, on both sides, the messages, its inbox,
    /// its presence, and what others' inboxes say about it. May be run again after stopping half-way.
    /// </summary>
    Task EraseAccountAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>Everyone the account has something with and every message, its notifications and its presence, for its owner to have.</summary>
    Task<(List<FriendData> Friends, List<Notification> Notifications, Presence? Presence)> CollectAsync(Account account, CancellationToken cancellationToken = default);
}

/// <summary>Where friends are in a game's world: what the game's own part of the API knows.</summary>
public interface IFriendWorlds
{
    /// <summary>Those of the friends who are in a world that the caller could go to now.</summary>
    Task<IReadOnlySet<string>> WhomCanJoinAsync(Account caller, IReadOnlyCollection<string> friendIds, CancellationToken cancellationToken = default);
}

/// <summary>For an API without a game's worlds: nobody is anywhere.</summary>
public sealed class NoFriendWorlds : IFriendWorlds
{
    public Task<IReadOnlySet<string>> WhomCanJoinAsync(Account caller, IReadOnlyCollection<string> friendIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
}

public sealed class FriendService(IFriendStore friends, IAccountStore accounts, IFriendWorlds worlds, TimeProvider timeProvider) : IFriendService
{
    public const string NotFriends = "not_friends";
    public const string AlreadyFriends = "already_friends";
    public const string TooManyFriends = "too_many_friends";
    public const string CannotBeAdded = "cannot_be_added";

    public const int MaxFriends = 200;

    /// <summary>Requests one person may have waiting for an answer.</summary>
    public const int MaxRequests = 50;

    public const int MaxMessageLength = 1000;
    public const int MessagesPerPage = 50;

    /// <summary>A sign of life is only written down when the last one is this old, or others would see a difference.</summary>
    private static readonly TimeSpan PresenceWrittenEvery = TimeSpan.FromSeconds(20);

    private const int Attempts = 8;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<ResultBase<FriendsView>> SyncAsync(Account caller, string? playing, TimeSpan idle, CancellationToken cancellationToken = default)
    {
        playing = string.IsNullOrWhiteSpace(playing) || playing.Length > 64 ? null : playing.Trim();
        var id = Presence.IdFor(caller.Id);
        var presence = (await friends.GetPresencesAsync([id], cancellationToken).ConfigureAwait(false)).FirstOrDefault() ?? new Presence { Id = id };
        var now = Now;
        var before = (presence.StatusAt(now), presence.Playing, presence.Left);
        var old = presence.Version == 0 || now - presence.SeenAt >= PresenceWrittenEvery;

        // The latest of what every open launcher has told: a computer left on at home makes nobody away.
        var activeAt = now - (idle < TimeSpan.Zero ? TimeSpan.Zero : idle > TimeSpan.FromDays(30) ? TimeSpan.FromDays(30) : idle);
        presence.ActiveAt = activeAt > presence.ActiveAt ? activeAt : presence.ActiveAt;
        presence.SeenAt = now;
        presence.Playing = playing;
        presence.Left = false;
        if (old || before != (presence.StatusAt(now), presence.Playing, presence.Left))
        {
            await friends.SavePresenceAsync(presence, cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(caller, null, cancellationToken, presence).ConfigureAwait(false);
    }

    public async Task<ResultBase<bool>> LeaveAsync(Account caller, CancellationToken cancellationToken = default)
    {
        var presence = (await friends.GetPresencesAsync([Presence.IdFor(caller.Id)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        if (presence is { Left: false })
        {
            presence.Left = true;
            presence.SeenAt = Now;
            presence.Playing = null;
            await friends.SavePresenceAsync(presence, cancellationToken).ConfigureAwait(false);
        }

        return new ResultBase<bool>().Ok(true);
    }

    public async Task<ResultBase<FriendsView>> RequestAsync(Account caller, string norseId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<FriendsView>();
        norseId = (norseId ?? "").Trim();
        if (norseId.Length == 0)
        {
            return ret.Fail("Enter the NorseID of the player to add.", ErrorCodes.Invalid);
        }

        var other = norseId.Length > 64 ? null : await accounts.GetByUsernameAsync(norseId, cancellationToken).ConfigureAwait(false);
        if (other is null)
        {
            return ret.Fail("There is no player with that NorseID.", ErrorCodes.NotFound);
        }

        if (other.Id == caller.Id)
        {
            return ret.Fail("That is your own NorseID.", ErrorCodes.Invalid);
        }

        var links = await friends.ListLinksAsync(caller.Id, cancellationToken).ConfigureAwait(false);
        if (links.Count(l => l.State == FriendState.Friends) >= MaxFriends)
        {
            return ret.Fail($"You can have {MaxFriends} friends.", TooManyFriends);
        }

        if (links.Count(l => l.State == FriendState.Requested) >= MaxRequests)
        {
            return ret.Fail("Too many of your requests are waiting for an answer. Take one back first.", TooManyFriends);
        }

        return await ChangeAsync(caller, other, (mine, theirs) =>
        {
            switch (mine.State)
            {
                case FriendState.Friends:
                    return new ResultBase().Fail($"You and {other.Username} are friends already.", AlreadyFriends);
                case FriendState.Blocked:
                    return new ResultBase().Fail($"You have blocked {other.Username}. Unblock them first.", ErrorCodes.Invalid);
                case FriendState.Requested:
                    return new ResultBase().Ok();
                case FriendState.Asked:
                    mine.State = theirs.State = FriendState.Friends;
                    return new ResultBase().Ok();
                default:
                    // Said before a block is looked at, so that the answer does not give one away.
                    if (!other.UsersCanAdd)
                    {
                        return new ResultBase().Fail($"{other.Username} does not take friend requests.", CannotBeAdded);
                    }

                    mine.State = FriendState.Requested;

                    // Whoever has blocked the caller sees nothing, and the caller is not told.
                    if (theirs.State != FriendState.Blocked)
                    {
                        theirs.State = FriendState.Asked;
                    }

                    return new ResultBase().Ok();
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<FriendsView>> SetUsersCanAddAsync(Account caller, bool usersCanAdd, CancellationToken cancellationToken = default)
    {
        var account = caller;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (account.UsersCanAdd == usersCanAdd)
            {
                return await ViewAsync(account, null, cancellationToken).ConfigureAwait(false);
            }

            account.UsersCanAdd = usersCanAdd;
            account.UpdatedBy = caller.Id;
            var saved = await accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return await ViewAsync(account, null, cancellationToken).ConfigureAwait(false);
            }

            // Something else on the account was changed meanwhile, such as a guild: again, from what it is now.
            if (saved.ErrorCode != ErrorCodes.Conflict
                || await accounts.GetAsync(caller.Id, cancellationToken).ConfigureAwait(false) is not { } current)
            {
                return new ResultBase<FriendsView>().Fail(saved.ErrorMessage, saved.ErrorCode);
            }

            account = current;
        }

        return new ResultBase<FriendsView>().Fail("The data was changed by someone else at the same time. Try again.", ErrorCodes.Conflict);
    }

    public async Task<ResultBase<FriendsView>> SetStatusAsync(Account caller, StatusChoice choice, CancellationToken cancellationToken = default)
    {
        var id = Presence.IdFor(caller.Id);
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var presence = (await friends.GetPresencesAsync([id], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (choice == (presence?.Choice ?? StatusChoice.Online))
            {
                return await ViewAsync(caller, null, cancellationToken, presence).ConfigureAwait(false);
            }

            // Never heard from: gone, until the launcher asks for the list.
            presence ??= new Presence { Id = id, Left = true };
            if (choice == StatusChoice.Invisible)
            {
                presence.VisibleAt = presence.StatusAt(Now) != OnlineStatus.Offline ? Now : presence.ShownSeenAt;
            }

            presence.Choice = choice;
            if (await friends.SavePresenceAsync(presence, cancellationToken).ConfigureAwait(false))
            {
                return await ViewAsync(caller, null, cancellationToken, presence).ConfigureAwait(false);
            }
        }

        return new ResultBase<FriendsView>().Fail("The data was changed by someone else at the same time. Try again.", ErrorCodes.Conflict);
    }

    public Task<ResultBase<FriendsView>> AcceptAsync(Account caller, string otherId, CancellationToken cancellationToken = default) =>
        ChangeAsync(caller, otherId, (mine, theirs) =>
        {
            if (mine.State == FriendState.Friends)
            {
                return new ResultBase().Ok();
            }

            if (mine.State != FriendState.Asked)
            {
                return new ResultBase().Fail("That request has been taken back.", ErrorCodes.NotFound);
            }

            mine.State = theirs.State = FriendState.Friends;
            return new ResultBase().Ok();
        }, cancellationToken);

    public Task<ResultBase<FriendsView>> RemoveAsync(Account caller, string otherId, CancellationToken cancellationToken = default) =>
        ChangeAsync(caller, otherId, (mine, theirs) =>
        {
            if (mine.State != FriendState.Blocked)
            {
                End(mine);
                if (theirs.State != FriendState.Blocked)
                {
                    End(theirs);
                }
            }

            return new ResultBase().Ok();
        }, cancellationToken);

    public Task<ResultBase<FriendsView>> BlockAsync(Account caller, string otherId, CancellationToken cancellationToken = default) =>
        ChangeAsync(caller, otherId, (mine, theirs) =>
        {
            End(mine);
            mine.State = FriendState.Blocked;
            if (theirs.State != FriendState.Blocked)
            {
                End(theirs);
            }

            return new ResultBase().Ok();
        }, cancellationToken);

    public Task<ResultBase<FriendsView>> UnblockAsync(Account caller, string otherId, CancellationToken cancellationToken = default) =>
        ChangeAsync(caller, otherId, (mine, theirs) =>
        {
            if (mine.State == FriendState.Blocked)
            {
                End(mine);

                // What they asked meanwhile was never seen: they may ask again.
                if (theirs.State == FriendState.Requested)
                {
                    End(theirs);
                }
            }

            return new ResultBase().Ok();
        }, cancellationToken);

    public async Task<ResultBase<IReadOnlyList<ChatMessageView>>> ListMessagesAsync(
        Account caller, string otherId, DateTime? before, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<IReadOnlyList<ChatMessageView>>();
        if (await FriendAsync(caller, otherId, cancellationToken).ConfigureAwait(false) is null)
        {
            return ret.Fail("You are not friends with this player.", NotFriends);
        }

        var messages = await friends.ListMessagesAsync(caller.Id, otherId, MessagesPerPage, before, cancellationToken).ConfigureAwait(false);
        return ret.Ok(messages.Select(m => Show(m, caller)).ToList());
    }

    public async Task<ResultBase<ChatMessageView>> SendAsync(Account caller, string otherId, string text, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<ChatMessageView>();
        text = (text ?? "").Trim();
        if (text.Length is 0 or > MaxMessageLength)
        {
            return ret.Fail(text.Length == 0 ? "Write something first." : $"A message can be {MaxMessageLength} characters long.", ErrorCodes.Invalid);
        }

        var saved = new ResultBase();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            // Friendship always goes both ways, so the other's side says both that they are friends and whom to tell.
            var theirs = (await friends.GetLinksAsync([FriendLink.IdFor(otherId, caller.Id)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (theirs is not { State: FriendState.Friends })
            {
                return ret.Fail("You are not friends with this player.", NotFriends);
            }

            theirs.Unread++;
            var message = new ChatMessage { FromId = caller.Id, ToId = otherId, Text = text, SentAt = Now, CreatedBy = caller.Id };
            saved = await friends.SaveAsync([theirs], message, null, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return ret.Ok(Show(message, caller));
            }

            if (saved.ErrorCode != ErrorCodes.Conflict)
            {
                break;
            }
        }

        return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<FriendsView>> MarkReadAsync(Account caller, string otherId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<FriendsView>();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (await FriendAsync(caller, otherId, cancellationToken).ConfigureAwait(false) is not { } mine)
            {
                return ret.Fail("You are not friends with this player.", NotFriends);
            }

            if (mine.Unread == 0)
            {
                return await ViewAsync(caller, mine, cancellationToken).ConfigureAwait(false);
            }

            mine.Unread = 0;
            if ((await friends.SaveAsync([mine], null, null, cancellationToken).ConfigureAwait(false)).Success)
            {
                return await ViewAsync(caller, mine, cancellationToken).ConfigureAwait(false);
            }
        }

        return ret.Fail("The data was changed by someone else at the same time. Try again.", ErrorCodes.Conflict);
    }

    public Task<ResultBase<FriendsView>> ReadNotificationsAsync(Account caller, CancellationToken cancellationToken = default) =>
        ChangeInboxAsync(caller, inbox =>
        {
            var unread = inbox.Notifications.Where(n => !n.Read).ToList();
            unread.ForEach(n => n.Read = true);
            return unread.Count > 0;
        }, cancellationToken);

    public Task<ResultBase<FriendsView>> ClearNotificationsAsync(Account caller, CancellationToken cancellationToken = default) =>
        ChangeInboxAsync(caller, inbox =>
        {
            var any = inbox.Notifications.Count > 0;
            inbox.Notifications.Clear();
            return any;
        }, cancellationToken);

    public async Task<ResultBase<FriendsView>> InviteAsync(Account caller, string otherId, string? gameId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<FriendsView>();
        gameId = (gameId ?? "").Trim();
        if (gameId.Length is 0 or > 64)
        {
            return ret.Fail("Expected gameId: the game to come to.", ErrorCodes.Invalid);
        }

        var saved = new ResultBase();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var theirs = (await friends.GetLinksAsync([FriendLink.IdFor(otherId, caller.Id)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (theirs is not { State: FriendState.Friends })
            {
                return ret.Fail("You are not friends with this player.", NotFriends);
            }

            theirs.InvitedToGame = gameId;
            theirs.InvitedAt = Now;
            var inbox = (await InboxesAsync([otherId], cancellationToken).ConfigureAwait(false))[0];
            inbox.Add(NotificationKind.GameInvite, caller, Now).GameId = gameId;
            saved = await friends.SaveAsync([theirs], null, [inbox], cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return await ViewAsync(caller, null, cancellationToken).ConfigureAwait(false);
            }

            if (saved.ErrorCode != ErrorCodes.Conflict)
            {
                break;
            }
        }

        return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<FriendsView>> AnswerInviteAsync(Account caller, string otherId, CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var mine = await FriendAsync(caller, otherId, cancellationToken).ConfigureAwait(false);
            var inbox = (await InboxesAsync([caller.Id], cancellationToken).ConfigureAwait(false))[0];
            var told = inbox.Remove(NotificationKind.GameInvite, otherId) > 0;
            if (mine?.InvitedAt is null && !told)
            {
                return await ViewAsync(caller, mine, cancellationToken, inbox: inbox).ConfigureAwait(false);
            }

            if (mine is not null)
            {
                mine.InvitedToGame = null;
                mine.InvitedAt = null;
            }

            if ((await friends.SaveAsync(mine is null ? [] : [mine], null, told ? [inbox] : [], cancellationToken).ConfigureAwait(false)).Success)
            {
                return await ViewAsync(caller, mine, cancellationToken, inbox: inbox).ConfigureAwait(false);
            }
        }

        return new ResultBase<FriendsView>().Fail("The data was changed by someone else at the same time. Try again.", ErrorCodes.Conflict);
    }

    public Task NotifyGiftAsync(string accountId, Account from, string productName, CancellationToken cancellationToken = default) =>
        EditInboxAsync(accountId, inbox =>
        {
            inbox.Add(NotificationKind.Gift, from, Now).ProductName = productName;
            return true;
        }, cancellationToken);

    public async Task FollowNameAsync(Account account, CancellationToken cancellationToken = default)
    {
        foreach (var otherId in (await friends.ListLinksAsync(account.Id, cancellationToken).ConfigureAwait(false)).Select(link => link.OtherId))
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var theirs = (await friends.GetLinksAsync([FriendLink.IdFor(otherId, account.Id)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
                if (theirs is null || theirs.OtherName == account.Username)
                {
                    break;
                }

                theirs.OtherName = account.Username;
                if ((await friends.SaveAsync([theirs], null, null, cancellationToken).ConfigureAwait(false)).Success)
                {
                    break;
                }
            }

            await EditInboxAsync(otherId, inbox =>
            {
                var old = inbox.Notifications.Where(n => n.AccountId == account.Id && n.NorseId != account.Username).ToList();
                old.ForEach(n => n.NorseId = account.Username);
                return old.Count > 0;
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task EraseAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        foreach (var otherId in (await friends.ListLinksAsync(accountId, cancellationToken).ConfigureAwait(false)).Select(link => link.OtherId))
        {
            var messages = await AllMessagesAsync(accountId, otherId, cancellationToken).ConfigureAwait(false);
            await friends.EraseAsync(messages.Select(m => m.Id).ToList(), cancellationToken).ConfigureAwait(false);
            await EditInboxAsync(otherId, inbox => inbox.Notifications.RemoveAll(n => n.AccountId == accountId) > 0, cancellationToken).ConfigureAwait(false);

            // The account's own side last: it is what leads here again if this stops half-way.
            await friends.EraseAsync([FriendLink.IdFor(otherId, accountId)], cancellationToken).ConfigureAwait(false);
            await friends.EraseAsync([FriendLink.IdFor(accountId, otherId)], cancellationToken).ConfigureAwait(false);
        }

        await friends.EraseAsync([Presence.IdFor(accountId), Inbox.IdFor(accountId)], cancellationToken).ConfigureAwait(false);
    }

    public async Task<(List<FriendData> Friends, List<Notification> Notifications, Presence? Presence)> CollectAsync(Account account, CancellationToken cancellationToken = default)
    {
        var people = new List<FriendData>();
        foreach (var link in (await friends.ListLinksAsync(account.Id, cancellationToken).ConfigureAwait(false)).OrderBy(l => l.OtherName, StringComparer.OrdinalIgnoreCase))
        {
            people.Add(new FriendData
            {
                NorseId = link.OtherName,
                State = link.State.ToString(),
                Messages = (await AllMessagesAsync(account.Id, link.OtherId, cancellationToken).ConfigureAwait(false)).Select(m => Show(m, account)).ToList(),
            });
        }

        return (
            people,
            (await InboxesAsync([account.Id], cancellationToken).ConfigureAwait(false))[0].Notifications,
            (await friends.GetPresencesAsync([Presence.IdFor(account.Id)], cancellationToken).ConfigureAwait(false)).FirstOrDefault());
    }

    /// <summary>Every message between two accounts, oldest first.</summary>
    private async Task<List<ChatMessage>> AllMessagesAsync(string accountId, string otherId, CancellationToken cancellationToken)
    {
        const int page = 200;
        var all = new Dictionary<string, ChatMessage>(StringComparer.Ordinal);
        DateTime? before = null;
        while (true)
        {
            var found = await friends.ListMessagesAsync(accountId, otherId, page, before, cancellationToken).ConfigureAwait(false);
            var added = found.Count(m => all.TryAdd(m.Id, m));
            if (found.Count < page || added == 0)
            {
                return all.Values.OrderBy(m => m.SentAt).ToList();
            }

            // A tick later than the oldest, so that others sent in that very moment are not skipped.
            before = found[0].SentAt.AddTicks(1);
        }
    }

    /// <param name="change">False from it means that there is nothing to save.</param>
    private async Task EditInboxAsync(string accountId, Func<Inbox, bool> change, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var inbox = (await InboxesAsync([accountId], cancellationToken).ConfigureAwait(false))[0];
            if (!change(inbox) || (await friends.SaveAsync([], null, [inbox], cancellationToken).ConfigureAwait(false)).Success)
            {
                return;
            }
        }
    }

    /// <param name="change">False from it means that nothing had to change.</param>
    private async Task<ResultBase<FriendsView>> ChangeInboxAsync(Account caller, Func<Inbox, bool> change, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var inbox = (await InboxesAsync([caller.Id], cancellationToken).ConfigureAwait(false))[0];
            if (!change(inbox) || (await friends.SaveAsync([], null, [inbox], cancellationToken).ConfigureAwait(false)).Success)
            {
                return await ViewAsync(caller, null, cancellationToken, inbox: inbox).ConfigureAwait(false);
            }
        }

        return new ResultBase<FriendsView>().Fail("The data was changed by someone else at the same time. Try again.", ErrorCodes.Conflict);
    }

    /// <summary>The accounts' inboxes in that order; a new one for who has none.</summary>
    private async Task<List<Inbox>> InboxesAsync(IReadOnlyList<string> accountIds, CancellationToken cancellationToken)
    {
        var stored = await friends.GetInboxesAsync(accountIds.Select(Inbox.IdFor).ToList(), cancellationToken).ConfigureAwait(false);
        return accountIds.Select(Inbox.IdFor).Select(id => stored.FirstOrDefault(i => i.Id == id) ?? new Inbox { Id = id }).ToList();
    }

    /// <summary>
    /// What a change between two people means for one of them: a request or a yes is told, and a request that no longer
    /// waits for an answer is not shown any more.
    /// </summary>
    private bool Notify(Inbox inbox, FriendState before, FriendState now, Account about)
    {
        if (before == FriendState.Asked && now != FriendState.Asked)
        {
            inbox.Remove(NotificationKind.FriendRequest, about.Id);
        }
        else if (now == FriendState.Asked)
        {
            inbox.Add(NotificationKind.FriendRequest, about, Now);
        }
        else if (before == FriendState.Requested && now == FriendState.Friends)
        {
            inbox.Add(NotificationKind.FriendAccepted, about, Now);
        }
        else
        {
            return false;
        }

        return true;
    }

    private static void End(FriendLink link)
    {
        link.State = FriendState.None;
        link.Unread = 0;
        link.InvitedToGame = null;
        link.InvitedAt = null;
    }

    private async Task<FriendLink?> FriendAsync(Account caller, string otherId, CancellationToken cancellationToken) =>
        (await friends.GetLinksAsync([FriendLink.IdFor(caller.Id, otherId)], cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(link => link.State == FriendState.Friends);

    private async Task<ResultBase<FriendsView>> ChangeAsync(
        Account caller, string otherId, Func<FriendLink, FriendLink, ResultBase> change, CancellationToken cancellationToken)
    {
        var other = Account.IsValidId<Account>(otherId) ? await accounts.GetAsync(otherId, cancellationToken).ConfigureAwait(false) : null;
        return other is null || other.Id == caller.Id
            ? new ResultBase<FriendsView>().Fail("There is no such player.", ErrorCodes.NotFound)
            : await ChangeAsync(caller, other, change, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Changes both sides of what is between two accounts, again from the start when someone else changed it meanwhile.</summary>
    private async Task<ResultBase<FriendsView>> ChangeAsync(
        Account caller, Account other, Func<FriendLink, FriendLink, ResultBase> change, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<FriendsView>();
        var saved = new ResultBase();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var mine = FriendLink.Between(caller, other);
            var theirs = FriendLink.Between(other, caller);
            var stored = await friends.GetLinksAsync([mine.Id, theirs.Id], cancellationToken).ConfigureAwait(false);
            mine = stored.FirstOrDefault(link => link.Id == mine.Id) ?? mine;
            theirs = stored.FirstOrDefault(link => link.Id == theirs.Id) ?? theirs;

            var before = (mine.State, theirs.State);
            var changed = change(mine, theirs);
            if (!changed.Success)
            {
                return ret.Fail(changed.ErrorMessage, changed.ErrorCode);
            }

            if (before == (mine.State, theirs.State))
            {
                return await ViewAsync(caller, mine, cancellationToken).ConfigureAwait(false);
            }

            mine.OtherName = other.Username;
            theirs.OtherName = caller.Username;
            mine.UpdatedBy = theirs.UpdatedBy = caller.Id;
            var inboxes = await InboxesAsync([caller.Id, other.Id], cancellationToken).ConfigureAwait(false);
            var told = new List<Inbox>();
            if (before.Item1 != mine.State && Notify(inboxes[0], before.Item1, mine.State, other))
            {
                told.Add(inboxes[0]);
            }

            if (before.Item2 != theirs.State && Notify(inboxes[1], before.Item2, theirs.State, caller))
            {
                told.Add(inboxes[1]);
            }

            saved = await friends.SaveAsync([mine, theirs], null, told, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return await ViewAsync(caller, mine, cancellationToken, inbox: inboxes[0]).ConfigureAwait(false);
            }

            if (saved.ErrorCode != ErrorCodes.Conflict)
            {
                break;
            }
        }

        return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    /// <param name="justSaved">A link read or written a moment ago, which the list may not have caught up with.</param>
    /// <param name="own">The caller's presence when it is known already.</param>
    /// <param name="inbox">The caller's inbox when it is known already.</param>
    private async Task<ResultBase<FriendsView>> ViewAsync(
        Account caller, FriendLink? justSaved, CancellationToken cancellationToken, Presence? own = null, Inbox? inbox = null)
    {
        inbox ??= (await InboxesAsync([caller.Id], cancellationToken).ConfigureAwait(false))[0];
        var now = Now;
        var ownId = Presence.IdFor(caller.Id);
        var links = (await friends.ListLinksAsync(caller.Id, cancellationToken).ConfigureAwait(false))
            .Where(link => link.Id != justSaved?.Id)
            .Concat(justSaved is null ? [] : [justSaved])
            .OrderBy(link => link.OtherName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var mates = links.Where(link => link.State == FriendState.Friends).ToList();
        var wanted = mates.Select(link => Presence.IdFor(link.OtherId)).Concat(own is null ? [ownId] : []).ToList();
        var presenceById = wanted.Count == 0
            ? []
            : (await friends.GetPresencesAsync(wanted, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id, StringComparer.Ordinal);

        List<PersonView> People(FriendState state) =>
            links.Where(link => link.State == state).Select(link => new PersonView { AccountId = link.OtherId, NorseId = link.OtherName }).ToList();

        own ??= presenceById.GetValueOrDefault(ownId);
        var playing = mates.Select(link => link.OtherId)
            .Where(id => presenceById.GetValueOrDefault(Presence.IdFor(id)) is { Playing: not null } presence && presence.StatusAt(now) != OnlineStatus.Offline)
            .ToList();
        var reachable = playing.Count == 0 ? new HashSet<string>() : await worlds.WhomCanJoinAsync(caller, playing, cancellationToken).ConfigureAwait(false);
        return new ResultBase<FriendsView>().Ok(new FriendsView
        {
            NorseId = caller.Username,
            UsersCanAdd = caller.UsersCanAdd,
            Status = own?.StatusAt(now) ?? OnlineStatus.Offline,
            Choice = own?.Choice ?? StatusChoice.Online,
            Friends = mates.Select(link =>
            {
                var presence = presenceById.GetValueOrDefault(Presence.IdFor(link.OtherId));
                var status = presence?.StatusAt(now) ?? OnlineStatus.Offline;
                return new FriendView
                {
                    AccountId = link.OtherId,
                    NorseId = link.OtherName,
                    Status = status,
                    Busy = status != OnlineStatus.Offline && presence!.Choice == StatusChoice.Busy,
                    Playing = status == OnlineStatus.Offline ? null : presence!.Playing,
                    SeenAt = presence?.ShownSeenAt,
                    Unread = link.Unread,
                    CanJoin = reachable.Contains(link.OtherId),
                    InvitedYou = link.InviteAt(now),
                };
            }).OrderByDescending(friend => friend.Status).ToList(),
            Incoming = People(FriendState.Asked),
            Outgoing = People(FriendState.Requested),
            Blocked = People(FriendState.Blocked),
            Notifications = inbox.Notifications,
        });
    }

    private static ChatMessageView Show(ChatMessage message, Account caller) => new()
    {
        Id = message.Id,
        Mine = message.FromId == caller.Id,
        Text = message.Text,
        SentAt = message.SentAt,
    };
}
