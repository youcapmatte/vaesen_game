using System.Globalization;
using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for friends, their messages and who is online.</summary>
public interface IFriendStore
{
    /// <summary>Those of the links that exist, by <see cref="FriendLink.IdFor"/>.</summary>
    Task<IReadOnlyList<FriendLink>> GetLinksAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Every link the account owns. May be a moment behind the latest change.</summary>
    Task<IReadOnlyList<FriendLink>> ListLinksAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the links and inboxes, new or changed, and the message if there is one: all or nothing. Fails with
    /// <see cref="ErrorCodes.Conflict"/> when a link or an inbox was changed since it was read.
    /// </summary>
    Task<ResultBase> SaveAsync(
        IReadOnlyList<FriendLink> links, ChatMessage? message = null, IReadOnlyList<Inbox>? inboxes = null, CancellationToken cancellationToken = default);

    /// <summary>Those of the inboxes that exist, by <see cref="Inbox.IdFor"/>.</summary>
    Task<IReadOnlyList<Inbox>> GetInboxesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>The newest messages between two accounts, oldest of them first; those sent before <paramref name="before"/> when given.</summary>
    Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(string accountId, string otherId, int limit, DateTime? before, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Presence>> GetPresencesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Saves a new or changed presence. False when another save came first: for a sign of life that is no loss.</summary>
    Task<bool> SavePresenceAsync(Presence presence, CancellationToken cancellationToken = default);

    /// <summary>Removes links, messages, presences and inboxes by their ids, for an account that is deleted.</summary>
    Task EraseAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);
}

/// <summary>
/// Friends in the Vaesen table:
///   {friendLinkId} / ITEM                                   how one account stands to another
///   GSI1: ACCOUNT#{ownerId} / FRIEND#{otherId}              an account's links
///   {chatMessageId} / ITEM                                  a message
///   GSI1: CHAT#{lower account id}#{higher} / {sentAt}#{id}  the messages between two accounts, in order
///   presence-{account's guid} / ITEM                        when the account's launcher was last heard from
///   inbox-{account's guid} / ITEM                           the account's latest notifications
/// </summary>
public sealed class FriendRepository : BaseRepository<FriendLink>, IFriendStore
{
    private const string IndexSortPrefix = "FRIEND#";

    private readonly Messages _messages;
    private readonly BaseRepository<Presence> _presences;
    private readonly BaseRepository<Inbox> _inboxes;

    public FriendRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : base(dynamoDb, options, timeProvider)
    {
        _messages = new Messages(dynamoDb, options, timeProvider);
        _presences = new BaseRepository<Presence>(dynamoDb, options, timeProvider);
        _inboxes = new BaseRepository<Inbox>(dynamoDb, options, timeProvider);
    }

    public Task<IReadOnlyList<FriendLink>> GetLinksAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        GetItemsAsync(ids, cancellationToken);

    public Task<IReadOnlyList<FriendLink>> ListLinksAsync(string ownerId, CancellationToken cancellationToken = default) =>
        QueryIndexAsync(PurchaseRepository.AccountIndexKey(ownerId), IndexSortPrefix, cancellationToken);

    public Task<IReadOnlyList<Inbox>> GetInboxesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        _inboxes.GetItemsAsync(ids, cancellationToken);

    public Task<ResultBase> SaveAsync(
        IReadOnlyList<FriendLink> links, ChatMessage? message = null, IReadOnlyList<Inbox>? inboxes = null, CancellationToken cancellationToken = default)
    {
        var writes = links.Select(link => link.Version == 0 ? PrepareCreate(link) : PrepareUpdate(link)).ToList();
        if (message is not null)
        {
            writes.Add(_messages.PrepareCreate(message));
        }

        writes.AddRange((inboxes ?? []).Select(inbox => inbox.Version == 0 ? _inboxes.PrepareCreate(inbox) : _inboxes.PrepareUpdate(inbox)));

        return DataTransaction.ExecuteAsync(DynamoDb, writes, cancellationToken);
    }

    public Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(string accountId, string otherId, int limit, DateTime? before, CancellationToken cancellationToken = default) =>
        _messages.ListAsync(accountId, otherId, limit, before, cancellationToken);

    public Task<IReadOnlyList<Presence>> GetPresencesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        _presences.GetItemsAsync(ids, cancellationToken);

    public async Task<bool> SavePresenceAsync(Presence presence, CancellationToken cancellationToken = default) =>
        (presence.Version == 0
            ? await _presences.CreateItemAsync(presence, cancellationToken).ConfigureAwait(false)
            : await _presences.UpdateItemAsync(presence, cancellationToken).ConfigureAwait(false)).Success;

    public Task EraseAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        EraseItemsAsync(ids, cancellationToken);

    protected override (string PartitionKey, string SortKey)? GetIndexKeys(FriendLink item) =>
        (PurchaseRepository.AccountIndexKey(item.OwnerId), IndexSortPrefix + item.OtherId);

    private sealed class Messages(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : BaseRepository<ChatMessage>(dynamoDb, options, timeProvider)
    {
        public async Task<IReadOnlyList<ChatMessage>> ListAsync(string accountId, string otherId, int limit, DateTime? before, CancellationToken cancellationToken)
        {
            var newestFirst = await QueryIndexNewestAsync(
                ChatKey(accountId, otherId), limit, before is { } at ? SortKey(at) : null, cancellationToken).ConfigureAwait(false);
            return Enumerable.Reverse(newestFirst).ToList();
        }

        protected override (string PartitionKey, string SortKey)? GetIndexKeys(ChatMessage item) =>
            (ChatKey(item.FromId, item.ToId), $"{SortKey(item.SentAt)}#{item.Id}");

        private static string ChatKey(string one, string other) =>
            string.CompareOrdinal(one, other) < 0 ? $"CHAT#{one}#{other}" : $"CHAT#{other}#{one}";

        /// <summary>Always as many digits, so the keys sort by time.</summary>
        private static string SortKey(DateTime at) => at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);
    }
}
