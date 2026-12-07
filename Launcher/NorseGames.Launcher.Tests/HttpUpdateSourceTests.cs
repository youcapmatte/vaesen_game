using System.Net;
using System.Net.Sockets;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class HttpUpdateSourceTests
{
    [Fact]
    public async Task Installs_over_http_and_resumes_with_a_range_request()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.WriteBytes("Content/game.pak", 500_000, seed: 2);
        var manifest = await game.PublishAsync("1.0.0");
        var pak = manifest.Files.Single(f => f.Path == "Content/game.pak");

        using var server = new StaticFileServer(game.PublishDirectory);
        var source = UpdateSource.Create(server.Url);

        // Half the pak is already on disk from an earlier attempt.
        Directory.CreateDirectory(game.Installation.DownloadsDirectory);
        var whole = File.ReadAllBytes(Path.Combine(game.PublishDirectory, UpdateSource.ObjectPath(pak.Sha256)));
        File.WriteAllBytes(Path.Combine(game.Installation.DownloadsDirectory, pak.Sha256 + ".part"), whole[..200_000]);

        var updater = game.Updater(source);
        var check = await updater.CheckAsync();
        Assert.Equal("1.0.0", check.Remote.Version);
        await updater.UpdateAsync(check.Remote);

        Assert.Contains("bytes=200000-", server.RangesSeen);
        Assert.Equal(pak.Sha256, await GameUpdater.HashFileAsync(Path.Combine(game.InstallDirectory, "Content", "game.pak")));
        Assert.Equal(InstallState.UpToDate, (await updater.CheckAsync()).State);
    }

    [Fact]
    public async Task A_missing_manifest_means_not_published()
    {
        using var game = new TestGame();
        Directory.CreateDirectory(game.PublishDirectory);
        using var server = new StaticFileServer(game.PublishDirectory);

        await Assert.ThrowsAsync<BuildNotPublishedException>(() => game.Updater(UpdateSource.Create(server.Url)).CheckAsync());
    }

    /// <summary>Serves a folder on localhost, with Range support, like S3 and CloudFront do.</summary>
    private sealed class StaticFileServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly string _root;
        public string Url { get; }
        public List<string> RangesSeen { get; } = [];

        public StaticFileServer(string root)
        {
            _root = root;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Url = $"http://127.0.0.1:{port}/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = ServeAsync();
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }

                var path = Path.Combine(_root, context.Request.Url!.AbsolutePath.TrimStart('/'));
                if (!File.Exists(path))
                {
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                    continue;
                }
                var bytes = await File.ReadAllBytesAsync(path);
                var from = 0;
                if (context.Request.Headers["Range"] is { } range)
                {
                    lock (RangesSeen) RangesSeen.Add(range);
                    from = int.Parse(range["bytes=".Length..].TrimEnd('-'));
                    context.Response.StatusCode = 206;
                    context.Response.Headers["Content-Range"] = $"bytes {from}-{bytes.Length - 1}/{bytes.Length}";
                }
                context.Response.ContentLength64 = bytes.Length - from;
                await context.Response.OutputStream.WriteAsync(bytes.AsMemory(from));
                context.Response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }
}
