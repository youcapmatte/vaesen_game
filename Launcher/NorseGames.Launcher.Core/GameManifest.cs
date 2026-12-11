using System.Text.Json;
using System.Text.Json.Serialization;

namespace NorseGames.Launcher.Core;

/// <summary>One published game build for one platform: its version and every file in it.</summary>
public sealed record GameManifest
{
    public int FormatVersion { get; init; } = 1;
    public string Version { get; init; } = "";
    /// <summary>Unreal platform name: Win64, Mac or Linux.</summary>
    public string Platform { get; init; } = "";
    /// <summary>Path of the file to start, relative to the install folder.</summary>
    public string Executable { get; init; } = "";
    /// <summary>Command line the game is always started with.</summary>
    public string Arguments { get; init; } = "";
    public List<ManifestFile> Files { get; init; } = [];

    [JsonIgnore]
    public long TotalSize => Files.Sum(f => f.Size);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static GameManifest FromJson(string json)
    {
        var manifest = JsonSerializer.Deserialize<GameManifest>(json, JsonOptions)
            ?? throw new InvalidDataException("The manifest is empty.");
        if (manifest.FormatVersion != 1)
            throw new InvalidDataException(Texts.T("This version is newer than this launcher understands. Update the launcher."));
        if (string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.Executable))
            throw new InvalidDataException("The manifest has no version or no executable.");
        return manifest;
    }
}

public sealed record ManifestFile
{
    /// <summary>Path relative to the install folder, with forward slashes.</summary>
    public string Path { get; init; } = "";
    public long Size { get; init; }
    /// <summary>Lowercase hex SHA-256 of the content; also the name it is stored under on the update host.</summary>
    public string Sha256 { get; init; } = "";
    /// <summary>Needs the execute bit on macOS and Linux.</summary>
    public bool Executable { get; init; }
}

/// <summary>A version that is uploaded and comes out later.</summary>
public sealed record UpcomingBuild(int FormatVersion, string Version, DateTimeOffset ReleaseAt)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Null for anything that is not a plain version: it becomes part of an address.</summary>
    public static async Task<UpcomingBuild?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        try
        {
            var upcoming = await JsonSerializer.DeserializeAsync<UpcomingBuild>(stream, JsonOptions, ct);
            return upcoming is { FormatVersion: 1, Version.Length: > 0 } && System.Version.TryParse(upcoming.Version, out _) ? upcoming : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
