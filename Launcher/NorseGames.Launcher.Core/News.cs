using System.Security.Cryptography;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>The words of one entry, in one language.</summary>
public sealed record NewsText(string Title, string Summary, IReadOnlyList<string>? Items = null);

/// <summary>What is new in one version of a game, or of the launcher. Written on the Nexus site's "Video game" page.</summary>
/// <param name="Picture">A path under the update host's root ("news/pictures/…"), or null for the launcher's own picture.</param>
public sealed record NewsEntry(string Id, string Version, DateTimeOffset Published, string Title, string Summary,
    IReadOnlyList<string>? Items = null, string? Picture = null, IReadOnlyDictionary<string, NewsText>? Translations = null)
{
    /// <summary>The words in a language, or the English ones.</summary>
    public NewsText In(string language) =>
        Translations is not null && Translations.TryGetValue(language, out var text) && text is { Title.Length: > 0 }
            ? text with { Items = text.Items ?? [] }
            : new NewsText(Title, Summary, Items ?? []);
}

/// <summary>How the servers are, as the update host says it: a place that is there also when the servers are not.</summary>
/// <param name="Until">When it is expected to be over.</param>
public sealed record ServerStatus(ServerState State, string Message, DateTimeOffset? Until = null, IReadOnlyDictionary<string, string>? Translations = null)
{
    public static ServerStatus Well { get; } = new(ServerState.Ok, "");

    public string In(string language) =>
        Translations is not null && Translations.TryGetValue(language, out var text) && !string.IsNullOrWhiteSpace(text) ? text : Message;
}

public enum ServerState
{
    Ok,
    /// <summary>Taken down on purpose, for a while.</summary>
    Maintenance,
    /// <summary>Not working.</summary>
    Down,
}

/// <summary>
/// Reads the news, their pictures and the servers' status from the update host. News are kept on this machine, so a game's
/// page has them at once, and also without a network.
/// </summary>
public sealed class NewsService(Func<IUpdateSource> source, string cacheDirectory)
{
    /// <summary>The launcher's own news: not a game's id.</summary>
    public const string Launcher = "launcher";
    public const string StatusPath = "status.json";
    private const int MaxPictureBytes = 8 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record Feed(int FormatVersion, IReadOnlyList<NewsEntry?>? Entries);
    private sealed record StatusFile(int FormatVersion, string? State, string? Message, DateTimeOffset? Until, Dictionary<string, string>? Translations);

    public static string DefaultCacheDirectory => Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "news");
    public static string PathFor(string gameId) => $"news/{gameId}.json";

    /// <summary>The news as they were last read, newest first.</summary>
    public IReadOnlyList<NewsEntry> LoadCached(string gameId)
    {
        try
        {
            var path = Path.Combine(cacheDirectory, gameId + ".json");
            return File.Exists(path) ? Entries(File.ReadAllText(path)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return [];
        }
    }

    /// <summary>The news on the host, newest first. Null when they cannot be read now: what is shown stays.</summary>
    public async Task<IReadOnlyList<NewsEntry>?> FetchAsync(string gameId, CancellationToken ct = default)
    {
        try
        {
            var json = await ReadTextAsync(PathFor(gameId), ct);
            if (json is null)
                return [];
            var entries = Entries(json);
            Keep(gameId + ".json", System.Text.Encoding.UTF8.GetBytes(json));
            return entries;
        }
        catch (Exception e) when (IsUnreadable(e, ct))
        {
            return null;
        }
    }

    /// <summary>An entry's picture, or null when it has none of its own or it cannot be had.</summary>
    public async Task<byte[]?> GetPictureAsync(NewsEntry entry, CancellationToken ct = default)
    {
        // The path comes from the host: only a picture where pictures are, named by its content.
        if (entry.Picture is not { } path || PictureName(path) is not { } name)
            return null;
        try
        {
            var kept = Path.Combine(cacheDirectory, name);
            if (File.Exists(kept))
                return await File.ReadAllBytesAsync(kept, ct);
            await using var stream = await source().OpenFileAsync(path, ct);
            if (stream is null)
                return null;
            using var bytes = new MemoryStream();
            var buffer = new byte[1 << 16];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                bytes.Write(buffer, 0, read);
                if (bytes.Length > MaxPictureBytes)
                    return null;
            }
            var picture = bytes.ToArray();
            if (Convert.ToHexStringLower(SHA256.HashData(picture)) != Path.GetFileNameWithoutExtension(name))
                return null;
            Keep(name, picture);
            return picture;
        }
        catch (Exception e) when (IsUnreadable(e, ct))
        {
            return null;
        }
    }

    /// <summary>How the servers are. Null when the update host cannot be reached either: then nothing is known.</summary>
    public async Task<ServerStatus?> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await ReadTextAsync(StatusPath, ct);
            if (json is null)
                return ServerStatus.Well;
            var file = JsonSerializer.Deserialize<StatusFile>(json, JsonOptions);
            // A state this launcher does not know, or no state at all: better silent than wrong.
            return file is { FormatVersion: 1 } && Enum.TryParse<ServerState>(file.State, ignoreCase: true, out var state)
                ? new ServerStatus(state, file.Message?.Trim() ?? "", file.Until, file.Translations)
                : ServerStatus.Well;
        }
        catch (JsonException)
        {
            return ServerStatus.Well;
        }
        catch (Exception e) when (IsUnreadable(e, ct))
        {
            return null;
        }
    }

    private static string? PictureName(string path)
    {
        const string folder = "news/pictures/";
        if (!path.StartsWith(folder, StringComparison.Ordinal))
            return null;
        var name = path[folder.Length..];
        var dot = name.IndexOf('.');
        return dot == 64 && name[..dot].All(char.IsAsciiHexDigitLower) && name[(dot + 1)..] is "jpg" or "png" or "webp" ? name : null;
    }

    private async Task<string?> ReadTextAsync(string path, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await using var stream = await source().OpenFileAsync(path, timeout.Token);
        if (stream is null)
            return null;
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(timeout.Token);
    }

    private static IReadOnlyList<NewsEntry> Entries(string json)
    {
        try
        {
            var feed = JsonSerializer.Deserialize<Feed>(json, JsonOptions);
            if (feed is not { FormatVersion: 1 })
                return [];
            return [.. (feed.Entries ?? []).OfType<NewsEntry>()
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Id) && !string.IsNullOrWhiteSpace(entry.Title) && entry.Summary is not null)
                .OrderByDescending(entry => entry.Published)];
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("The news cannot be read: " + e.Message, e);
        }
    }

    private void Keep(string name, byte[] content)
    {
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            var path = Path.Combine(cacheDirectory, name);
            File.WriteAllBytes(path + ".tmp", content);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the copy they are only read again next time.
        }
    }

    private static bool IsUnreadable(Exception e, CancellationToken ct) =>
        e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or UriFormatException
        || (e is OperationCanceledException && !ct.IsCancellationRequested);
}
