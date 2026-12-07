using System.Collections.Concurrent;
using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Data;

/// <summary>
/// Where case runs are kept. A save fails with <see cref="ErrorCodes.Conflict"/> when someone else saved the same run
/// since it was read; <see cref="CaseRuns"/> reads again and repeats the change.
/// </summary>
public interface ICaseRunStore
{
    /// <summary>The run, or null if this Society has not played the case yet.</summary>
    Task<CaseRun?> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default);

    Task<ResultBase> SaveAsync(CaseRun run, CancellationToken cancellationToken = default);

    /// <summary>Removes the run, so the case starts over for that Society. True if there was one.</summary>
    Task<bool> DeleteAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Case runs in the Vaesen table (DynamoDB), one item each: {caserun-societyId-mysteryId} / ITEM. This is what the
/// API uses, so a group's run is in the same database as its guild and characters.
/// </summary>
public sealed class CaseRunRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
    : BaseRepository<CaseRun>(dynamoDb, options, timeProvider), ICaseRunStore
{
    public async Task<CaseRun?> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var run = await GetItemAsync(CaseRun.IdFor(societyId, mysteryId), cancellationToken).ConfigureAwait(false);
        return run is { IsDeleted: false } ? run : null;
    }

    public async Task<ResultBase> SaveAsync(CaseRun run, CancellationToken cancellationToken = default)
    {
        run.Id = CaseRun.IdFor(run.SocietyId, run.MysteryId);
        // Version 0 is a run that has never been saved.
        var saved = run.Version == 0
            ? await CreateItemAsync(run, cancellationToken).ConfigureAwait(false)
            : await UpdateItemAsync(run, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode ?? ErrorCodes.Conflict);
    }

    public async Task<bool> DeleteAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        // Not a soft delete: a run that starts over must be creatable again under the same id.
        var id = CaseRun.IdFor(societyId, mysteryId);
        if (await GetItemAsync(id, cancellationToken).ConfigureAwait(false) is null)
        {
            return false;
        }

        await DynamoDb.DeleteItemAsync(TableName, new Dictionary<string, Amazon.DynamoDBv2.Model.AttributeValue>
        {
            ["PK"] = new(id),
            ["SK"] = new(ItemSortKey),
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

/// <summary>
/// Case runs as JSON files: {cases}/../runs/{societyId}/{mysteryId}.json. For CaseLab, tests and running the API
/// without a database (Mystery:RunStore = "File").
/// </summary>
public sealed class FileCaseRunStore(IOptions<MysteryOptions> options) : ICaseRunStore
{
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    private string Folder => Path.Combine(
        string.IsNullOrWhiteSpace(options.Value.CasePacketPath) ? Path.Combine(Directory.GetCurrentDirectory(), ".data", "cases") : options.Value.CasePacketPath,
        "..", "runs");

    private string? PathFor(string societyId, string mysteryId) =>
        Safe(societyId) && Safe(mysteryId) ? Path.Combine(Folder, societyId, mysteryId + ".json") : null;

    private static bool Safe(string id) => !string.IsNullOrWhiteSpace(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public Task<CaseRun?> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var path = PathFor(societyId, mysteryId);
        if (path is null || !File.Exists(path))
        {
            return Task.FromResult<CaseRun?>(null);
        }

        lock (Gates.GetOrAdd(path, _ => new object()))
        {
            try
            {
                return Task.FromResult(JsonConvert.DeserializeObject<CaseRun>(File.ReadAllText(path)));
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
            {
                return Task.FromResult<CaseRun?>(null);
            }
        }
    }

    public Task<ResultBase> SaveAsync(CaseRun run, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase();
        var path = PathFor(run.SocietyId, run.MysteryId);
        if (path is null)
        {
            return Task.FromResult(ret.Fail("societyId and mysteryId are required.", ErrorCodes.Invalid));
        }

        lock (Gates.GetOrAdd(path, _ => new object()))
        {
            // The same rule as the database: a run changed by someone else since it was read is not overwritten.
            var onDisk = File.Exists(path) ? JsonConvert.DeserializeObject<CaseRun>(File.ReadAllText(path))?.Version ?? 0 : 0;
            if (onDisk != run.Version)
            {
                return Task.FromResult(ret.Fail("The run was changed by someone else. Reload and try again.", ErrorCodes.Conflict));
            }

            run.Id = CaseRun.IdFor(run.SocietyId, run.MysteryId);
            run.Version++;
            run.UpdatedAt = DateTime.UtcNow;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonConvert.SerializeObject(run, Formatting.Indented));
        }

        return Task.FromResult(ret.Ok());
    }

    public Task<bool> DeleteAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var path = PathFor(societyId, mysteryId);
        if (path is null || !File.Exists(path))
        {
            return Task.FromResult(false);
        }

        File.Delete(path);
        return Task.FromResult(true);
    }
}

/// <summary>
/// Reads and changes case runs. Every change goes through <see cref="ChangeAsync"/>: read, change, save, and again
/// from the start if someone else saved in between (the director, the game server and the API all write to a run).
/// </summary>
public sealed class CaseRuns(ICaseRunStore store)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    /// <summary>The run as it is saved, or a new one that has not been saved yet.</summary>
    public async Task<CaseRun> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default) =>
        await store.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false) ?? new CaseRun { SocietyId = societyId, MysteryId = mysteryId };

    /// <summary>
    /// Applies a change to the run and saves it. The change returns whether anything changed; nothing is written if
    /// not. It may run more than once, so it must depend only on the run it is given.
    /// </summary>
    public async Task<ResultBase<CaseRun>> ChangeAsync(string societyId, string mysteryId, Func<CaseRun, bool> change, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CaseRun>();
        if (string.IsNullOrWhiteSpace(societyId) || string.IsNullOrWhiteSpace(mysteryId))
        {
            return ret.Fail("societyId and mysteryId are required.", ErrorCodes.Invalid);
        }

        var gate = Gates.GetOrAdd(CaseRun.IdFor(societyId, mysteryId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var run = await GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
                if (!change(run))
                {
                    return ret.Ok(run);
                }

                var saved = await store.SaveAsync(run, cancellationToken).ConfigureAwait(false);
                if (saved.Success)
                {
                    return ret.Ok(run);
                }

                if (saved.ErrorCode != ErrorCodes.Conflict)
                {
                    return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
                }
            }

            return ret.Fail("The run kept changing under us; it was not saved.", ErrorCodes.Conflict);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Starts the case over for this Society.</summary>
    public Task<bool> ResetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default) =>
        store.DeleteAsync(societyId, mysteryId, cancellationToken);
}
