using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for <see cref="Purchase"/>, so the store can be tested without DynamoDB.</summary>
public interface IPurchaseStore
{
    Task<Purchase?> GetAsync(string purchaseId, CancellationToken cancellationToken = default);

    /// <summary>Every purchase of the account, whatever its status, ordered by product.</summary>
    Task<IReadOnlyList<Purchase>> ListByAccountAsync(string accountId, CancellationToken cancellationToken = default);

    Task<ResultBase> CreateAsync(Purchase purchase, CancellationToken cancellationToken = default);

    /// <summary>Fails with <see cref="ErrorCodes.Conflict"/> when the purchase was changed since it was read.</summary>
    Task<ResultBase> UpdateAsync(Purchase purchase, CancellationToken cancellationToken = default);
}

/// <summary>
/// Purchases in the Vaesen table:
///   {purchaseId} / ITEM                                              the purchase
///   GSI1: ACCOUNT#{accountId} / PURCHASE#{productId}#{purchaseId}    an account's purchases
/// </summary>
public sealed class PurchaseRepository : BaseRepository<Purchase>, IPurchaseStore
{
    private const string IndexSortPrefix = "PURCHASE#";

    public PurchaseRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : base(dynamoDb, options, timeProvider)
    {
    }

    public static string AccountIndexKey(string accountId) => $"ACCOUNT#{accountId}";

    public Task<Purchase?> GetAsync(string purchaseId, CancellationToken cancellationToken = default) =>
        GetItemAsync(purchaseId, cancellationToken);

    public Task<IReadOnlyList<Purchase>> ListByAccountAsync(string accountId, CancellationToken cancellationToken = default) =>
        QueryIndexAsync(AccountIndexKey(accountId), IndexSortPrefix, cancellationToken);

    public async Task<ResultBase> CreateAsync(Purchase purchase, CancellationToken cancellationToken = default)
    {
        var saved = await CreateItemAsync(purchase, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase> UpdateAsync(Purchase purchase, CancellationToken cancellationToken = default)
    {
        var saved = await UpdateItemAsync(purchase, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    protected override (string PartitionKey, string SortKey)? GetIndexKeys(Purchase item) =>
        (AccountIndexKey(item.AccountId), $"{IndexSortPrefix}{item.ProductId}#{item.Id}");
}
