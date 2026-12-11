using System.Text.Json;
using System.Text.Json.Serialization;

namespace NorseGames.Launcher.Core;

/// <summary>One game the launcher can install, update and start. Comes from the <see cref="GameCatalog"/>.</summary>
public sealed record GameDefinition
{
    /// <summary>Lowercase, never changes: the key of the game's settings and the name of its folder on the update host.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Tagline { get; init; } = "";

    /// <summary>
    /// The folder on the update host that holds the game's channels, without slashes at the ends: "games/{id}"
    /// unless the catalog says otherwise. The catalog does for the one game that was on the host before there was
    /// more than one, which stays at the root ("").
    /// </summary>
    public string HostPath
    {
        get => field ?? "games/" + Id;
        init;
    }

    /// <summary>The name of the folder the game keeps its logs and crashes under, for problem reports. Empty: it has none.</summary>
    public string SavedAs { get; init; } = "";

    /// <summary>Unreal platform names (Win64, Mac, Linux) the game exists for. Empty means all.</summary>
    public List<string> Platforms { get; init; } = [];
    /// <summary>Lower comes first in the launcher's list.</summary>
    public int SortOrder { get; init; }
    /// <summary>A game that is in the catalog but not shown yet.</summary>
    public bool Visible { get; init; } = true;
    /// <summary>Announced but not out: the launcher shows it and its shop, and has nothing to install.</summary>
    public bool ComingSoon { get; init; }

    public bool Equals(GameDefinition? other) =>
        other is not null && Id == other.Id && Name == other.Name && Tagline == other.Tagline && HostPath == other.HostPath
        && SortOrder == other.SortOrder && Visible == other.Visible && ComingSoon == other.ComingSoon && SavedAs == other.SavedAs && Platforms.SequenceEqual(other.Platforms);

    public override int GetHashCode() => HashCode.Combine(Id, Name, HostPath);
}

/// <summary>
/// The games of Norse Games on one channel. A document on the update host, <c>catalog/{channel}.json</c>: a new game
/// is a new entry there and builds published under its folder, with no new launcher.
/// </summary>
public sealed record GameCatalog
{
    public int FormatVersion { get; init; } = 1;
    public string Channel { get; init; } = "live";
    public List<GameDefinition> Games { get; init; } = [];

    public static string PathFor(string channel) => $"catalog/{channel}.json";

    public GameDefinition? Find(string? id) =>
        Games.FirstOrDefault(game => string.Equals(game.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The games to list on a machine of <paramref name="platform"/>, in the order to list them.</summary>
    public IReadOnlyList<GameDefinition> GamesFor(string platform) =>
        [.. Games
            .Where(game => game.Visible && (game.Platforms.Count == 0 || game.Platforms.Contains(platform, StringComparer.OrdinalIgnoreCase)))
            .OrderBy(game => game.SortOrder)];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static GameCatalog FromJson(string json)
    {
        GameCatalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<GameCatalog>(json, JsonOptions);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The catalog cannot be read: " + e.Message, e);
        }
        if (catalog?.Games is null)
            throw new InvalidDataException("The catalog is empty.");
        if (catalog.FormatVersion != 1)
            throw new InvalidDataException($"Catalog format {catalog.FormatVersion} is newer than this launcher understands. Update the launcher.");
        foreach (var game in catalog.Games)
        {
            if (game is null || string.IsNullOrWhiteSpace(game.Id) || string.IsNullOrWhiteSpace(game.Name) || game.Platforms is null)
                throw new InvalidDataException("A game in the catalog has no id or no name.");
            // Ids become folder names and setting keys; host paths become part of an address.
            if (game.Id.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')))
                throw new InvalidDataException($"The game id '{game.Id}' may only have lowercase letters, digits and '-'.");
            if (game.SavedAs is null || game.SavedAs.Any(c => !char.IsAsciiLetterOrDigit(c)))
                throw new InvalidDataException($"The folder '{game.Id}' saves under may only have letters and digits.");
            if (game.HostPath.Contains("..") || game.HostPath.Contains('\\') || game.HostPath.StartsWith('/') || game.HostPath.EndsWith('/'))
                throw new InvalidDataException($"The host path of '{game.Id}' is not a plain folder path.");
        }
        if (catalog.Games.Select(game => game.Id).Distinct().Count() != catalog.Games.Count)
            throw new InvalidDataException("Two games in the catalog have the same id.");
        return catalog;
    }
}

/// <summary>
/// Reads the catalog from the update host and keeps the last one read on this machine, so the launcher opens with its
/// games at once and still lists them when the host cannot be reached.
/// </summary>
public sealed class CatalogStore(string cacheDirectory)
{
    public static string DefaultCacheDirectory => Path.GetDirectoryName(LauncherSettings.DefaultPath)!;

    private string CachePath(string channel) => Path.Combine(cacheDirectory, $"catalog-{channel}.json");

    /// <summary>The catalog as it was last read from the host, or null when it never was.</summary>
    public GameCatalog? LoadCached(string channel)
    {
        try
        {
            var path = CachePath(channel);
            return File.Exists(path) ? GameCatalog.FromJson(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The catalog on the host, kept for next time. Null when the host has none. Throws what reading from the host
    /// throws, and <see cref="InvalidDataException"/> for a catalog that makes no sense.
    /// </summary>
    public async Task<GameCatalog?> FetchAsync(IUpdateSource source, string channel, CancellationToken ct = default)
    {
        await using var stream = await source.OpenFileAsync(GameCatalog.PathFor(channel), ct);
        if (stream is null)
            return null;
        using var reader = new StreamReader(stream);
        var json = await reader.ReadToEndAsync(ct);
        var catalog = GameCatalog.FromJson(json);
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            await File.WriteAllTextAsync(CachePath(channel), json, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the copy the launcher only starts slower next time.
        }
        return catalog;
    }
}
