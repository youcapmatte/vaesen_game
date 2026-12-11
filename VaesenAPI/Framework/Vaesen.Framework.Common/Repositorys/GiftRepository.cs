using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for <see cref="Gift"/>, and for what a gift gives.</summary>
public interface IGiftStore
{
    Task<Gift?> GetAsync(string giftId, CancellationToken cancellationToken = default);

    /// <param name="code">As <see cref="GiftCodes.Normalize"/> gives it.</param>
    Task<Gift?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Gift>> ListByBuyerAsync(string accountId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Gift>> ListByCampaignAsync(string campaign, CancellationToken cancellationToken = default);

    /// <summary>Fails with <see cref="ErrorCodes.Conflict"/> when the gift is there already, or its code on another.</summary>
    Task<ResultBase> CreateAsync(Gift gift, CancellationToken cancellationToken = default);

    /// <summary>Fails with <see cref="ErrorCodes.Conflict"/> when the gift was changed since it was read.</summary>
    Task<ResultBase> UpdateAsync(Gift gift, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the gift, new or changed, together with the purchase that makes its product the receiver's: both or
    /// neither. Fails with <see cref="ErrorCodes.Conflict"/> when someone else used the code first, or the receiver
    /// got the product as a gift before.
    /// </summary>
    Task<ResultBase> GiveAsync(Gift gift, Purchase received, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gifts in the Vaesen table:
///   {giftId} / ITEM                                    the gift
///   GIFTCODE#{code} / GIFTCODE                         its code: reservation and lookup
///   GSI1: ACCOUNT#{buyer's accountId} / GIFT#{giftId}  what an account bought for others
///   GSI1: GIFTCAMPAIGN#{campaign} / GIFT#{giftId}      codes from us
/// </summary>
public sealed class GiftRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider, PurchaseRepository purchases)
    : BaseRepository<Gift>(dynamoDb, options, timeProvider), IGiftStore
{
    private const string CodeKind = "GIFTCODE";
    private const string IndexSortPrefix = "GIFT#";

    public Task<Gift?> GetAsync(string giftId, CancellationToken cancellationToken = default) => GetItemAsync(giftId, cancellationToken);

    public async Task<Gift?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var giftId = await GetReservationOwnerAsync(CodeKey(code), CodeKind, cancellationToken).ConfigureAwait(false);
        return giftId is null ? null : await GetItemAsync(giftId, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<Gift>> ListByBuyerAsync(string accountId, CancellationToken cancellationToken = default) =>
        QueryIndexAsync(PurchaseRepository.AccountIndexKey(accountId), IndexSortPrefix, cancellationToken);

    public Task<IReadOnlyList<Gift>> ListByCampaignAsync(string campaign, CancellationToken cancellationToken = default) =>
        QueryIndexAsync(CampaignKey(campaign), IndexSortPrefix, cancellationToken);

    public Task<ResultBase> CreateAsync(Gift gift, CancellationToken cancellationToken = default) =>
        DataTransaction.ExecuteAsync(DynamoDb, Creation(gift), cancellationToken);

    public async Task<ResultBase> UpdateAsync(Gift gift, CancellationToken cancellationToken = default)
    {
        var saved = await UpdateItemAsync(gift, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public Task<ResultBase> GiveAsync(Gift gift, Purchase received, CancellationToken cancellationToken = default) =>
        DataTransaction.ExecuteAsync(
            DynamoDb,
            [.. gift.Version == 0 ? Creation(gift) : [PrepareUpdate(gift)], purchases.PrepareCreate(received)],
            cancellationToken);

    protected override (string PartitionKey, string SortKey)? GetIndexKeys(Gift item) =>
        item.BoughtBy is not null ? (PurchaseRepository.AccountIndexKey(item.BoughtBy), IndexSortPrefix + item.Id)
        : item.Campaign is not null ? (CampaignKey(item.Campaign), IndexSortPrefix + item.Id)
        : null;

    private List<TransactWrite> Creation(Gift gift)
    {
        var writes = new List<TransactWrite> { PrepareCreate(gift) };
        if (gift.Code is not null)
        {
            writes.Add(PrepareReservation(new Reservation(CodeKey(gift.Code), CodeKind, "That code is on another gift.", ErrorCodes.Conflict), gift.Id));
        }

        return writes;
    }

    private static string CodeKey(string code) => $"GIFTCODE#{code}";

    private static string CampaignKey(string campaign) => $"GIFTCAMPAIGN#{campaign}";
}
