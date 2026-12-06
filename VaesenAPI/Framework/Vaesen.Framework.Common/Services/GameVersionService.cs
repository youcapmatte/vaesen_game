using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Services;

public interface IGameVersionService
{
    Task<ResultBase<GameVersionInfo>> GetAsync(CancellationToken cancellationToken = default);

    Task<ResultBase<PlatformVersionInfo>> GetPlatformAsync(string platform, CancellationToken cancellationToken = default);

    /// <summary>Records a build that was published. Fails with conflict if the platform already has that version.</summary>
    Task<ResultBase<PlatformVersionInfo>> AddReleaseAsync(string platform, AddReleaseRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reschedules, withdraws (or restores) a release, or changes whether it is required.</summary>
    Task<ResultBase<PlatformVersionInfo>> UpdateReleaseAsync(string platform, string version, UpdateReleaseRequest request, CancellationToken cancellationToken = default);

    /// <summary>May a client of this platform and version enter the game?</summary>
    Task<ClientVersionCheck> CheckClientAsync(string? platform, string? version, CancellationToken cancellationToken = default);
}

/// <param name="Minimum">The oldest version allowed, when the client was turned away.</param>
public sealed record ClientVersionCheck(bool Allowed, string? Minimum = null)
{
    public const string UpdateRequired = "update_required";

    public string Message => $"This version of Vaesen is too old. Update the game to version {Minimum} or later in the launcher.";
}

public sealed class GameVersionService(
    IConfigStore<GameVersion> store,
    ISecurityService security,
    TimeProvider timeProvider) : IGameVersionService
{
    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<ResultBase<GameVersionInfo>> GetAsync(CancellationToken cancellationToken = default)
    {
        var config = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        return new ResultBase<GameVersionInfo>().Ok(new GameVersionInfo
        {
            Platforms = GamePlatforms.All.Select(p => Describe(p, config?.Value)).ToList(),
        });
    }

    public async Task<ResultBase<PlatformVersionInfo>> GetPlatformAsync(string platform, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PlatformVersionInfo>();
        if (GamePlatforms.Normalize(platform) is not { } name)
        {
            return ret.Fail(UnknownPlatform(platform), ErrorCodes.NotFound);
        }

        var config = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        return ret.Ok(Describe(name, config?.Value));
    }

    public async Task<ResultBase<PlatformVersionInfo>> AddReleaseAsync(string platform, AddReleaseRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PlatformVersionInfo>();
        if (GamePlatforms.Normalize(platform) is not { } name)
        {
            return ret.Fail(UnknownPlatform(platform), ErrorCodes.NotFound);
        }

        if (!VersionNumber.TryParse(request.Version, out var number))
        {
            return ret.Fail("Version must look like 1.2.3.", ErrorCodes.Invalid);
        }

        var config = await store.GetAsync(cancellationToken).ConfigureAwait(false) ?? new Config<GameVersion> { CreatedBy = security.CurrentSubject };
        if (!config.Value.Platforms.TryGetValue(name, out var releases))
        {
            config.Value.Platforms[name] = releases = new PlatformReleases();
        }

        if (releases.Releases.Any(r => VersionNumber.Parse(r.Version) == number))
        {
            return ret.Fail($"Version {request.Version.Trim()} is already released on {name}.", ErrorCodes.Conflict);
        }

        var now = UtcNow;
        releases.Releases.Add(new GameRelease
        {
            Version = request.Version.Trim(),
            ReleaseDate = ToUtc(request.ReleaseDate) ?? now,
            Required = request.Required,
            Notes = request.Notes?.Trim() ?? "",
            SizeBytes = Math.Max(request.SizeBytes, 0),
            FileCount = Math.Max(request.FileCount, 0),
            CreatedAt = now,
            CreatedBy = security.CurrentSubject,
        });

        return await SaveAsync(config, name, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<PlatformVersionInfo>> UpdateReleaseAsync(string platform, string version, UpdateReleaseRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PlatformVersionInfo>();
        if (GamePlatforms.Normalize(platform) is not { } name)
        {
            return ret.Fail(UnknownPlatform(platform), ErrorCodes.NotFound);
        }

        var config = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        var release = VersionNumber.TryParse(version, out var number)
            ? config?.Value.Platforms.GetValueOrDefault(name)?.Releases.FirstOrDefault(r => VersionNumber.Parse(r.Version) == number)
            : null;
        if (config is null || release is null)
        {
            return ret.Fail($"Version {version} is not released on {name}.", ErrorCodes.NotFound);
        }

        release.ReleaseDate = ToUtc(request.ReleaseDate) ?? release.ReleaseDate;
        release.Required = request.Required ?? release.Required;
        release.Withdrawn = request.Withdrawn ?? release.Withdrawn;
        release.Notes = request.Notes?.Trim() ?? release.Notes;

        return await SaveAsync(config, name, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ClientVersionCheck> CheckClientAsync(string? platform, string? version, CancellationToken cancellationToken = default)
    {
        var config = await store.GetAsync(cancellationToken).ConfigureAwait(false);
        if (config is null)
        {
            return new ClientVersionCheck(true);
        }

        var now = UtcNow;
        if (GamePlatforms.Normalize(platform) is not { } name)
        {
            // A client that doesn't say what it is predates this check: it is too old as soon as any platform has a minimum.
            var anyMinimum = config.Value.Platforms.Values
                .Select(p => p.Minimum(now))
                .Where(m => m is not null)
                .MaxBy(VersionNumber.Parse);
            return new ClientVersionCheck(anyMinimum is null, anyMinimum);
        }

        var minimum = config.Value.Platforms.GetValueOrDefault(name)?.Minimum(now);
        if (minimum is null)
        {
            return new ClientVersionCheck(true);
        }

        var allowed = VersionNumber.TryParse(version, out var number) && number >= VersionNumber.Parse(minimum);
        return new ClientVersionCheck(allowed, minimum);
    }

    private async Task<ResultBase<PlatformVersionInfo>> SaveAsync(Config<GameVersion> config, string platform, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<PlatformVersionInfo>();
        config.UpdatedBy = security.CurrentSubject;
        var saved = await store.SaveAsync(config, cancellationToken).ConfigureAwait(false);
        return saved.Success
            ? ret.Ok(Describe(platform, config.Value))
            : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    private PlatformVersionInfo Describe(string platform, GameVersion? versions)
    {
        var releases = versions?.Platforms.GetValueOrDefault(platform) ?? new PlatformReleases();
        var now = UtcNow;
        return new PlatformVersionInfo
        {
            Platform = platform,
            Latest = releases.Latest(now),
            Minimum = releases.Minimum(now),
            Releases = releases.Releases.OrderByDescending(r => VersionNumber.Parse(r.Version)).ToList(),
        };
    }

    private static string UnknownPlatform(string platform) =>
        $"Unknown platform '{platform}'. Use one of: {string.Join(", ", GamePlatforms.All)}.";

    private static DateTime? ToUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc),
    };
}
