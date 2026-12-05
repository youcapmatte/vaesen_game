using System.Collections.Concurrent;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>Case runs in memory, with the database's rule: a run changed by someone else since it was read is not overwritten.</summary>
public sealed class InMemoryCaseRunStore : ICaseRunStore
{
    private readonly ConcurrentDictionary<string, string> _runs = new(StringComparer.Ordinal);

    public Task<CaseRun?> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_runs.TryGetValue(CaseRun.IdFor(societyId, mysteryId), out var json) ? JsonConvert.DeserializeObject<CaseRun>(json) : null);

    public Task<ResultBase> SaveAsync(CaseRun run, CancellationToken cancellationToken = default)
    {
        var id = CaseRun.IdFor(run.SocietyId, run.MysteryId);
        lock (_runs)
        {
            var stored = _runs.TryGetValue(id, out var json) ? JsonConvert.DeserializeObject<CaseRun>(json)!.Version : 0;
            if (stored != run.Version)
            {
                return Task.FromResult(new ResultBase().Fail("The run was changed by someone else.", ErrorCodes.Conflict));
            }

            run.Id = id;
            run.Version++;
            _runs[id] = JsonConvert.SerializeObject(run);
        }

        return Task.FromResult(new ResultBase().Ok());
    }

    public Task<bool> DeleteAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_runs.TryRemove(CaseRun.IdFor(societyId, mysteryId), out _));
}
