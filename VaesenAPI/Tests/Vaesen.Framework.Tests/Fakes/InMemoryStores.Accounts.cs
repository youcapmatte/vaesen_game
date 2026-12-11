using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>Gifts, problem reports, and what changing and deleting an account takes.</summary>
public sealed partial class InMemoryDatabase : IGiftStore, IProblemReportStore
{
    public Task<ResultBase> RenameAsync(Account account, string previousUsername, CancellationToken cancellationToken = default)
    {
        var (newKey, oldKey) = (account.Username.Trim().ToLowerInvariant(), previousUsername.Trim().ToLowerInvariant());
        return Task.FromResult(newKey == oldKey
            ? Commit([Update(account)], [])
            : Commit(
                [Update(account)],
                [("USERNAME", newKey, account.Id, "Username is taken.", AccountRepository.UsernameTaken)],
                releases: [("USERNAME", oldKey, account.Id)]));
    }

    public Task<ResultBase> EraseAsync(Account account, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(account.Id, out var stored) || stored.Version != account.Version)
            {
                return Task.FromResult(new ResultBase().Fail("The account was changed or removed by someone else. Reload and try again.", ErrorCodes.Conflict));
            }

            _items.Remove(account.Id);
            foreach (var key in _reservations.Where(r => r.Value == account.Id && !r.Key.StartsWith("AUTH0#", StringComparison.Ordinal)).Select(r => r.Key).ToList())
            {
                _reservations.Remove(key);
            }

            return Task.FromResult(new ResultBase().Ok());
        }
    }

    public Task EraseAcceptancesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) => Erase(ids);

    public Task EraseAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) => Erase(ids);

    public Task EraseReportsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) => Erase(ids);

    /// <summary>Every stored item as JSON, to see that nothing of someone is left.</summary>
    public IReadOnlyList<string> Everything()
    {
        lock (_lock)
        {
            return _items.Values.Select(item => item.GetType().Name + " " + Newtonsoft.Json.JsonConvert.SerializeObject(item)).ToList();
        }
    }

    private Task Erase(IEnumerable<string> ids)
    {
        lock (_lock)
        {
            foreach (var id in ids)
            {
                _items.Remove(id);
            }
        }

        return Task.CompletedTask;
    }

    // ---- Gifts ----------------------------------------------------------------------------------------------

    Task<Gift?> IGiftStore.GetAsync(string giftId, CancellationToken cancellationToken) => Task.FromResult(Read<Gift>(giftId));

    public Task<Gift?> GetByCodeAsync(string code, CancellationToken cancellationToken = default) => Task.FromResult(Read<Gift>(Owner("GIFTCODE", code)));

    public Task<IReadOnlyList<Gift>> ListByBuyerAsync(string accountId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<Gift>(g => g.BoughtBy == accountId, g => (g.Id, 0)));

    public Task<IReadOnlyList<Gift>> ListByCampaignAsync(string campaign, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<Gift>(g => g.Campaign == campaign, g => (g.Id, 0)));

    public Task<ResultBase> CreateAsync(Gift gift, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Create(gift)], CodeOf(gift)));

    public Task<ResultBase> UpdateAsync(Gift gift, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Update(gift)], []));

    public Task<ResultBase> GiveAsync(Gift gift, Purchase received, CancellationToken cancellationToken = default) =>
        Task.FromResult(gift.Version == 0
            ? Commit([Create(gift), Create(received)], CodeOf(gift))
            : Commit([Update(gift), Create(received)], []));

    private static List<(string, string, string, string, string)> CodeOf(Gift gift) =>
        gift.Code is null ? [] : [("GIFTCODE", gift.Code, gift.Id, "That code is on another gift.", ErrorCodes.Conflict)];

    // ---- Problem reports ------------------------------------------------------------------------------------

    public Task<ResultBase> CreateAsync(ProblemReport report, CancellationToken cancellationToken = default) =>
        Task.FromResult(Commit([Create(report)], []));

    public Task<IReadOnlyList<ProblemReport>> ListReportsAsync(string accountId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ListItems<ProblemReport>(r => r.AccountId == accountId, r => (r.Id, 0)));
}
