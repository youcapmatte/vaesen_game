using System.Net;
using System.Net.Http.Headers;

namespace NorseGames.Launcher.Core;

/// <summary>
/// Where builds come from. Layout, the same on S3/CloudFront and in a local folder:
///   {root}/{game}/{channel}/{platform}/manifest.json                        the build players get
///   {root}/{game}/{channel}/{platform}/versions/{version}/manifest.json     every build published, kept for rollback
///   {root}/objects/{first two hex digits}/{sha256}
/// {game} is the game's <see cref="GameDefinition.HostPath"/>: "games/{id}", and nothing at all for Vaesen.
/// Objects are named by their content, so they never change and are shared between versions, platforms and games.
/// </summary>
public interface IUpdateSource
{
    Task<GameManifest> GetManifestAsync(GameDefinition game, string channel, string platform, CancellationToken ct);

    /// <summary>Opens an object for reading from <paramref name="offset"/>. <see cref="ObjectStream.Offset"/> says where it really starts.</summary>
    Task<ObjectStream> OpenObjectAsync(string sha256, long offset, CancellationToken ct);

    /// <summary>Opens any other file by its path under the root, or gives null when it is not there.</summary>
    Task<Stream?> OpenFileAsync(string path, CancellationToken ct);
}

public sealed record ObjectStream(Stream Stream, long Offset) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Stream.DisposeAsync();
}

public static class UpdateSource
{
    public static string ObjectPath(string sha256) => $"objects/{sha256[..2]}/{sha256}";

    /// <summary>The current manifest, or with <paramref name="version"/> the kept copy of that build's.</summary>
    public static string ManifestPath(GameDefinition game, string channel, string platform, string? version = null)
    {
        var folder = game.HostPath.Length == 0 ? "" : game.HostPath + "/";
        return version is null
            ? $"{folder}{channel}/{platform}/manifest.json"
            : $"{folder}{channel}/{platform}/versions/{version}/manifest.json";
    }

    /// <summary>Says which version comes next, while one is uploaded and not out.</summary>
    public static string UpcomingPath(GameDefinition game, string channel, string platform) =>
        $"{(game.HostPath.Length == 0 ? "" : game.HostPath + "/")}{channel}/{platform}/upcoming.json";

    /// <summary>An http(s) URL gives a web source; anything else is read as a folder (also file:// URLs).</summary>
    public static IUpdateSource Create(string location, HttpClient? http = null)
    {
        location = location.Trim();
        if (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            location.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new HttpUpdateSource(new Uri(location.TrimEnd('/') + "/"), http ?? SharedHttp);
        if (location.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            location = new Uri(location).LocalPath;
        return new FolderUpdateSource(location);
    }

    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        })
        {
            // Downloads run for as long as they need; stalls are caught per read in the updater.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NorseGamesLauncher", "1.0"));
        return client;
    }
}

public sealed class HttpUpdateSource(Uri root, HttpClient http) : IUpdateSource
{
    public async Task<GameManifest> GetManifestAsync(GameDefinition game, string channel, string platform, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root, UpdateSource.ManifestPath(game, channel, platform)));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                throw new BuildNotPublishedException(game, channel, platform);
            response.EnsureSuccessStatusCode();
            return GameManifest.FromJson(await response.Content.ReadAsStringAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException(Texts.T("The update server did not answer in time."));
        }
    }

    public async Task<ObjectStream> OpenObjectAsync(string sha256, long offset, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root, UpdateSource.ObjectPath(sha256)));
        if (offset > 0)
            request.Headers.Range = new RangeHeaderValue(offset, null);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        try
        {
            response.EnsureSuccessStatusCode();
            // A server that ignores Range answers 200 with the whole object.
            var startsAt = response.StatusCode == HttpStatusCode.PartialContent ? offset : 0;
            return new ObjectStream(new ResponseStream(response, await response.Content.ReadAsStreamAsync(ct)), startsAt);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task<Stream?> OpenFileAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root, path));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        try
        {
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            {
                response.Dispose();
                return null;
            }
            response.EnsureSuccessStatusCode();
            return new ResponseStream(response, await response.Content.ReadAsStreamAsync(ct));
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Keeps the response alive for as long as its body is being read.</summary>
    private sealed class ResponseStream(HttpResponseMessage response, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

public sealed class FolderUpdateSource(string root) : IUpdateSource
{
    public async Task<GameManifest> GetManifestAsync(GameDefinition game, string channel, string platform, CancellationToken ct)
    {
        var path = Path.Combine(root, UpdateSource.ManifestPath(game, channel, platform));
        if (!File.Exists(path))
            throw new BuildNotPublishedException(game, channel, platform);
        return GameManifest.FromJson(await File.ReadAllTextAsync(path, ct));
    }

    public Task<ObjectStream> OpenObjectAsync(string sha256, long offset, CancellationToken ct)
    {
        var stream = new FileStream(Path.Combine(root, UpdateSource.ObjectPath(sha256)),
            FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        stream.Seek(offset, SeekOrigin.Begin);
        return Task.FromResult(new ObjectStream(stream, offset));
    }

    public Task<Stream?> OpenFileAsync(string path, CancellationToken ct)
    {
        var full = Path.Combine(root, path);
        return Task.FromResult<Stream?>(File.Exists(full)
            ? new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan)
            : null);
    }
}

/// <summary>The update host is reachable but has no build for this channel and platform.</summary>
public sealed class BuildNotPublishedException(GameDefinition game, string channel, string platform)
    : Exception(Texts.T("{0} is not out for this computer yet.", game.Name))
{
    /// <summary>Which build is missing, for the log.</summary>
    public string Build { get; } = $"{game.Id} {channel} {platform}";
}
