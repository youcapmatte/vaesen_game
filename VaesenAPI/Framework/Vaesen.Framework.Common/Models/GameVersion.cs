using Newtonsoft.Json;

namespace Vaesen.Framework.Common.Models;

/// <summary>The platforms the game is released on, by Unreal's names. Consoles are added here when they come.</summary>
public static class GamePlatforms
{
    public const string Win64 = "Win64";
    public const string Mac = "Mac";
    public const string Linux = "Linux";

    public static readonly IReadOnlyList<string> All = [Win64, Mac, Linux];

    /// <summary>The platform's name as it is stored ("win64" gives "Win64"), or null if it isn't one.</summary>
    public static string? Normalize(string? platform) =>
        All.FirstOrDefault(p => string.Equals(p, platform?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Headers the game client sends with every request, so the API can turn away builds that are too old.</summary>
public static class ClientHeaders
{
    public const string Platform = "X-Vaesen-Platform";
    public const string Version = "X-Vaesen-Version";
}

/// <summary>
/// Stored as <c>Config&lt;GameVersion&gt;</c>: every client build released, per platform. Which version is the latest
/// and which is the oldest still allowed in follows from the releases (<see cref="PlatformReleases"/>).
/// </summary>
public sealed class GameVersion
{
    /// <summary>By platform name (<see cref="GamePlatforms"/>).</summary>
    [JsonProperty("platforms")]
    public Dictionary<string, PlatformReleases> Platforms { get; set; } = new(StringComparer.Ordinal);
}

public sealed class PlatformReleases
{
    [JsonProperty("releases")]
    public List<GameRelease> Releases { get; set; } = [];

    /// <summary>Releases players have: the release date has passed and the release was not withdrawn. Newest version first.</summary>
    public IEnumerable<GameRelease> Released(DateTime utcNow) => Releases
        .Where(r => !r.Withdrawn && r.ReleaseDate <= utcNow)
        .OrderByDescending(r => VersionNumber.Parse(r.Version));

    /// <summary>The newest version that is out, or null.</summary>
    public string? Latest(DateTime utcNow) => Released(utcNow).FirstOrDefault()?.Version;

    /// <summary>The oldest version still allowed into the game: the newest required release that is out. Null allows all.</summary>
    public string? Minimum(DateTime utcNow) => Released(utcNow).FirstOrDefault(r => r.Required)?.Version;
}

/// <summary>One client build that was published to the update host.</summary>
public sealed class GameRelease
{
    /// <summary>"major.minor.patch", the game's ProjectVersion.</summary>
    [JsonProperty("version")]
    public string Version { get; set; } = "";

    /// <summary>From when the release counts. Defaults to the moment it was registered; a later date schedules it.</summary>
    [JsonProperty("releaseDate")]
    public DateTime ReleaseDate { get; set; }

    /// <summary>Older clients can't enter the game once this release is out.</summary>
    [JsonProperty("required")]
    public bool Required { get; set; }

    /// <summary>Pulled back (a bad build): it no longer counts as latest or as required. Kept for the history.</summary>
    [JsonProperty("withdrawn")]
    public bool Withdrawn { get; set; }

    [JsonProperty("notes")]
    public string Notes { get; set; } = "";

    /// <summary>Size of the whole build, for display.</summary>
    [JsonProperty("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonProperty("fileCount")]
    public int FileCount { get; set; }

    /// <summary>When and by whom it was registered.</summary>
    [JsonProperty("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonProperty("createdBy")]
    public string? CreatedBy { get; set; }
}

/// <summary>What the API answers for one platform.</summary>
public sealed class PlatformVersionInfo
{
    [JsonProperty("platform")]
    public string Platform { get; set; } = "";

    /// <summary>The newest version that is out, or null when nothing is released.</summary>
    [JsonProperty("latest")]
    public string? Latest { get; set; }

    /// <summary>The oldest version still allowed into the game, or null when every version is.</summary>
    [JsonProperty("minimum")]
    public string? Minimum { get; set; }

    /// <summary>Every release, also scheduled and withdrawn ones. Newest version first.</summary>
    [JsonProperty("releases")]
    public IReadOnlyList<GameRelease> Releases { get; set; } = [];
}

public sealed class GameVersionInfo
{
    /// <summary>One entry per platform in <see cref="GamePlatforms.All"/>, also those without releases.</summary>
    [JsonProperty("platforms")]
    public IReadOnlyList<PlatformVersionInfo> Platforms { get; set; } = [];
}

public sealed class AddReleaseRequest
{
    [JsonProperty("version")]
    public string Version { get; set; } = "";

    /// <summary>Omit to release now.</summary>
    [JsonProperty("releaseDate")]
    public DateTime? ReleaseDate { get; set; }

    [JsonProperty("required")]
    public bool Required { get; set; }

    [JsonProperty("notes")]
    public string? Notes { get; set; }

    [JsonProperty("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonProperty("fileCount")]
    public int FileCount { get; set; }
}

/// <summary>Only the fields that are set change.</summary>
public sealed class UpdateReleaseRequest
{
    [JsonProperty("releaseDate")]
    public DateTime? ReleaseDate { get; set; }

    [JsonProperty("required")]
    public bool? Required { get; set; }

    [JsonProperty("withdrawn")]
    public bool? Withdrawn { get; set; }

    [JsonProperty("notes")]
    public string? Notes { get; set; }
}

/// <summary>Version numbers as "major.minor[.patch[.build]]", compared part by part ("0.10.0" is newer than "0.9.0").</summary>
public static class VersionNumber
{
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (!Version.TryParse(text?.Trim(), out var parsed))
        {
            return false;
        }

        // Missing parts count as 0, so "1.2" equals "1.2.0".
        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }

    /// <summary>Unreadable text sorts as 0.0.</summary>
    public static Version Parse(string? text) => TryParse(text, out var version) ? version : new Version(0, 0, 0, 0);
}
