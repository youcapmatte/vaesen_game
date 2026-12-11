using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for <see cref="ProblemReport"/>.</summary>
public interface IProblemReportStore
{
    Task<ResultBase> CreateAsync(ProblemReport report, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProblemReport>> ListReportsAsync(string accountId, CancellationToken cancellationToken = default);

    Task EraseReportsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);
}

/// <summary>
/// Problem reports in the Vaesen table:
///   {problemReportId} / ITEM                                  the report
///   GSI1: ACCOUNT#{accountId} / PROBLEMREPORT#{reportId}      an account's reports
/// </summary>
public sealed class ProblemReportRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
    : BaseRepository<ProblemReport>(dynamoDb, options, timeProvider), IProblemReportStore
{
    private const string IndexSortPrefix = "PROBLEMREPORT#";

    public async Task<ResultBase> CreateAsync(ProblemReport report, CancellationToken cancellationToken = default)
    {
        var saved = await CreateItemAsync(report, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public Task<IReadOnlyList<ProblemReport>> ListReportsAsync(string accountId, CancellationToken cancellationToken = default) =>
        QueryIndexAsync(PurchaseRepository.AccountIndexKey(accountId), IndexSortPrefix, cancellationToken);

    public Task EraseReportsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        EraseItemsAsync(ids, cancellationToken);

    protected override (string PartitionKey, string SortKey)? GetIndexKeys(ProblemReport item) =>
        (PurchaseRepository.AccountIndexKey(item.AccountId), IndexSortPrefix + item.Id);
}
