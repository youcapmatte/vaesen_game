using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class GameUpdaterTests
{
    [Fact]
    public async Task Installs_a_build_into_an_empty_folder()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe v1");
        game.Write("Content/Paks/game.pak", "pak v1");
        game.Write("Game.pdb", "symbols");
        await game.PublishAsync("1.0.0");

        var updater = game.Updater();
        var check = await updater.CheckAsync();
        Assert.Equal(InstallState.NotInstalled, check.State);

        await updater.UpdateAsync(check.Remote);

        Assert.Equal("exe v1", game.Installed("Game.exe"));
        Assert.Equal("pak v1", game.Installed("Content/Paks/game.pak"));
        Assert.False(File.Exists(Path.Combine(game.InstallDirectory, "Game.pdb")), "debug symbols are not shipped");
        Assert.Equal(InstallState.UpToDate, (await updater.CheckAsync()).State);
        Assert.False(Directory.Exists(game.Installation.DownloadsDirectory));
    }

    [Fact]
    public async Task Update_downloads_only_what_changed_and_removes_what_is_gone()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe v1");
        game.Write("Content/big.pak", "unchanged");
        game.Write("Content/old.pak", "going away");
        await game.PublishAsync("1.0.0");
        var updater = game.Updater();
        await updater.UpdateAsync((await updater.CheckAsync()).Remote);

        game.Write("Game.exe", "exe v2!");
        game.Remove("Content/old.pak");
        game.Write("Content/new.pak", "new");
        await game.PublishAsync("1.1.0");

        var check = await updater.CheckAsync();
        Assert.Equal(InstallState.UpdateAvailable, check.State);
        Assert.Equal("exe v2!".Length + "new".Length, check.DownloadSize);

        var source = new CountingSource(new FolderUpdateSource(game.PublishDirectory));
        await game.Updater(source).UpdateAsync(check.Remote);

        Assert.Equal(2, source.ObjectsOpened);
        Assert.Equal("exe v2!", game.Installed("Game.exe"));
        Assert.Equal("new", game.Installed("Content/new.pak"));
        Assert.False(File.Exists(Path.Combine(game.InstallDirectory, "Content", "old.pak")));
        Assert.Equal("1.1.0", game.Installation.LoadManifest()!.Version);
    }

    [Fact]
    public async Task Verify_repairs_a_damaged_file()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe v1");
        game.Write("Content/game.pak", "pak v1");
        var manifest = await game.PublishAsync("1.0.0");
        var updater = game.Updater();
        await updater.UpdateAsync(manifest);

        // Same length, different content: only hashing finds it.
        File.WriteAllText(Path.Combine(game.InstallDirectory, "Content", "game.pak"), "pak XX");

        await updater.UpdateAsync(manifest, verifyAll: false);
        Assert.Equal("pak XX", game.Installed("Content/game.pak"));

        await updater.UpdateAsync(manifest, verifyAll: true);
        Assert.Equal("pak v1", game.Installed("Content/game.pak"));
    }

    [Fact]
    public async Task An_interrupted_download_is_resumed_not_restarted()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.WriteBytes("Content/game.pak", 1_000_000, seed: 1);
        var manifest = await game.PublishAsync("1.0.0");
        var pak = manifest.Files.Single(f => f.Path == "Content/game.pak");

        // The connection drops after 100 000 bytes, every time: four attempts get 400 000 bytes, then the updater gives up.
        var broken = new CountingSource(new FolderUpdateSource(game.PublishDirectory)) { FailAfterBytes = 100_000 };
        await Assert.ThrowsAsync<IOException>(() => game.Updater(broken).UpdateAsync(manifest));
        var part = Path.Combine(game.Installation.DownloadsDirectory, pak.Sha256 + ".part");
        Assert.Equal(400_000, new FileInfo(part).Length);

        // The next run carries on from the .part file.
        var healthy = new CountingSource(new FolderUpdateSource(game.PublishDirectory));
        await game.Updater(healthy).UpdateAsync(manifest);

        Assert.Equal(400_000, healthy.Offsets[pak.Sha256]);
        Assert.Equal(pak.Sha256, await GameUpdater.HashFileAsync(Path.Combine(game.InstallDirectory, "Content", "game.pak")));
    }

    [Fact]
    public async Task A_damaged_download_is_fetched_again()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe v1");
        var manifest = await game.PublishAsync("1.0.0");

        var source = new CountingSource(new FolderUpdateSource(game.PublishDirectory)) { CorruptFirstObject = true };
        await game.Updater(source).UpdateAsync(manifest);

        Assert.Equal(2, source.ObjectsOpened);
        Assert.Equal("exe v1", game.Installed("Game.exe"));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("Content/../../outside.txt")]
    [InlineData(".launcher/installed.json")]
    public async Task A_manifest_cannot_write_outside_the_install_folder(string path)
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        var manifest = await game.PublishAsync("1.0.0");
        var hostile = manifest with { Files = [.. manifest.Files, manifest.Files[0] with { Path = path }] };

        await Assert.ThrowsAsync<InvalidDataException>(() => game.Updater().UpdateAsync(hostile));
        Assert.False(File.Exists(Path.Combine(game.Root, "outside.txt")));
    }

    [Fact]
    public async Task Reports_when_no_build_is_published_for_the_platform()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        await game.PublishAsync("1.0.0", GamePlatform.Win64);

        var linux = new GameUpdater(new FolderUpdateSource(game.PublishDirectory), game.Game, game.Installation, "live", GamePlatform.Linux);
        await Assert.ThrowsAsync<BuildNotPublishedException>(() => linux.CheckAsync());
    }

    [Fact]
    public async Task Marks_executables_for_mac_and_linux_only()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.Write("Vaesen.sh", "#!/bin/sh");
        game.Write("VaesenGame/Binaries/Linux/VaesenGame", "elf");
        game.Write("VaesenGame/Content/game.pak", "pak");

        var windows = await game.PublishAsync("1.0.0", GamePlatform.Win64);
        Assert.DoesNotContain(windows.Files, f => f.Executable);

        var linux = await game.PublishAsync("1.0.0", GamePlatform.Linux);
        Assert.Equal(["Game.exe", "Vaesen.sh", "VaesenGame/Binaries/Linux/VaesenGame"],
            linux.Files.Where(f => f.Executable).Select(f => f.Path).Order());
    }

    [Fact]
    public async Task Publishing_keeps_a_manifest_per_version()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe v1");
        await game.PublishAsync("1.0.0");
        game.Write("Game.exe", "exe v2");
        await game.PublishAsync("1.1.0");

        string Read(string path) => File.ReadAllText(Path.Combine(game.PublishDirectory, path));
        Assert.Equal("1.1.0", GameManifest.FromJson(Read("live/Win64/manifest.json")).Version);
        Assert.Equal("1.0.0", GameManifest.FromJson(Read("live/Win64/versions/1.0.0/manifest.json")).Version);
        Assert.Equal(Read("live/Win64/manifest.json"), Read("live/Win64/versions/1.1.0/manifest.json"));
    }

    [Fact]
    public async Task Starts_the_installed_executable()
    {
        using var game = new TestGame();
        // A real program from the operating system stands in for the game.
        var program = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "whoami.exe")
            : "/bin/sh";
        File.Copy(program, Path.Combine(game.BuildDirectory, "Game.exe"));
        var manifest = await game.PublishAsync("1.0.0", GamePlatform.Current);
        await game.Updater().UpdateAsync(manifest);

        using var process = GameProcess.Start(game.Installation, manifest with { Arguments = OperatingSystem.IsWindows() ? "" : "-c true" });
        await process.WaitForExitAsync();

        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>Wraps a source to count requests and to break them on demand.</summary>
    private sealed class CountingSource(IUpdateSource inner) : IUpdateSource
    {
        public int ObjectsOpened { get; private set; }
        public Dictionary<string, long> Offsets { get; } = [];
        public long? FailAfterBytes { get; init; }
        public bool CorruptFirstObject { get; init; }

        public Task<GameManifest> GetManifestAsync(GameDefinition game, string channel, string platform, CancellationToken ct) =>
            inner.GetManifestAsync(game, channel, platform, ct);

        public Task<Stream?> OpenFileAsync(string path, CancellationToken ct) => inner.OpenFileAsync(path, ct);

        public async Task<ObjectStream> OpenObjectAsync(string sha256, long offset, CancellationToken ct)
        {
            ObjectsOpened++;
            Offsets[sha256] = offset;
            var real = await inner.OpenObjectAsync(sha256, offset, ct);
            if (CorruptFirstObject && ObjectsOpened == 1)
                return real with { Stream = new FaultyStream(real.Stream, null, corrupt: true) };
            if (FailAfterBytes is { } limit && real.Stream.Length - offset > limit)
                return real with { Stream = new FaultyStream(real.Stream, limit, corrupt: false) };
            return real;
        }
    }

    private sealed class FaultyStream(Stream inner, long? failAfter, bool corrupt) : Stream
    {
        private long _read;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (failAfter is { } limit)
            {
                if (_read >= limit)
                    throw new IOException("connection lost");
                buffer = buffer[..(int)Math.Min(buffer.Length, limit - _read)];
            }
            var read = await inner.ReadAsync(buffer, ct);
            if (corrupt && read > 0)
                buffer.Span[0] ^= 0xFF;
            _read += read;
            return read;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
