using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for <see cref="PlayTerms"/> and <see cref="PlayTermsAcceptance"/>. Both are only ever added to.</summary>
public interface IPlayTermsStore
{
    /// <summary>Every published version of every agreement, by agreement and then number.</summary>
    Task<IReadOnlyList<PlayTerms>> ListTermsAsync(CancellationToken cancellationToken = default);

    /// <summary>Fails with <see cref="ErrorCodes.Conflict"/> when the agreement already has a version with this number.</summary>
    Task<ResultBase> PublishAsync(PlayTerms terms, CancellationToken cancellationToken = default);

    /// <summary>Those of the acceptances that exist.</summary>
    Task<IReadOnlyList<PlayTermsAcceptance>> GetAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Everything the account has accepted, by agreement and then number.</summary>
    Task<IReadOnlyList<PlayTermsAcceptance>> ListAcceptancesAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>Fails with <see cref="ErrorCodes.Conflict"/> when the account already accepted this version.</summary>
    Task<ResultBase> AcceptAsync(PlayTermsAcceptance acceptance, CancellationToken cancellationToken = default);

    /// <summary>Removes the acceptances of an account that is deleted.</summary>
    Task EraseAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);
}

/// <summary>
/// Terms for playing in the Vaesen table:
///   {playTermsId} / ITEM                                               a version of an agreement
///   PLAYTERMS#{key}#{number} / PLAYTERMS                               reserves the number
///   GSI1: PLAYTERMS / {key}#{number, six digits}                       all versions
///   {acceptanceId} / ITEM                                              an account's acceptance of one version
///   GSI1: ACCOUNT#{accountId} / PLAYTERMS#{key}#{number, six digits}   an account's acceptances
/// </summary>
public sealed class PlayTermsRepository : BaseRepository<PlayTerms>, IPlayTermsStore
{
    private const string Kind = "PLAYTERMS";

    private readonly Acceptances _acceptances;

    public PlayTermsRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : base(dynamoDb, options, timeProvider)
    {
        _acceptances = new Acceptances(dynamoDb, options, timeProvider);
    }

    public Task<IReadOnlyList<PlayTerms>> ListTermsAsync(CancellationToken cancellationToken = default) =>
        QueryIndexAsync(Kind, null, cancellationToken);

    public async Task<ResultBase> PublishAsync(PlayTerms terms, CancellationToken cancellationToken = default)
    {
        var number = new Reservation($"{Kind}#{terms.Key}#{terms.Number}", Kind, "Someone else just published a version of these terms.", ErrorCodes.Conflict);
        var saved = await CreateItemAsync(terms, [number], cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public Task<IReadOnlyList<PlayTermsAcceptance>> GetAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        _acceptances.GetItemsAsync(ids, cancellationToken);

    public Task<IReadOnlyList<PlayTermsAcceptance>> ListAcceptancesAsync(string accountId, CancellationToken cancellationToken = default) =>
        _acceptances.ListAsync(accountId, cancellationToken);

    public async Task<ResultBase> AcceptAsync(PlayTermsAcceptance acceptance, CancellationToken cancellationToken = default)
    {
        var saved = await _acceptances.CreateItemAsync(acceptance, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public Task EraseAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        _acceptances.EraseItemsAsync(ids, cancellationToken);

    protected override (string PartitionKey, string SortKey)? GetIndexKeys(PlayTerms item) => (Kind, $"{item.Key}#{item.Number:D6}");

    private sealed class Acceptances(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : BaseRepository<PlayTermsAcceptance>(dynamoDb, options, timeProvider)
    {
        public Task<IReadOnlyList<PlayTermsAcceptance>> ListAsync(string accountId, CancellationToken cancellationToken) =>
            QueryIndexAsync(PurchaseRepository.AccountIndexKey(accountId), $"{Kind}#", cancellationToken);

        protected override (string PartitionKey, string SortKey)? GetIndexKeys(PlayTermsAcceptance item) =>
            (PurchaseRepository.AccountIndexKey(item.AccountId), $"{Kind}#{item.Key}#{item.Number:D6}");
    }
}
