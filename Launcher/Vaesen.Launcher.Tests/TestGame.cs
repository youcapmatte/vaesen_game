using Vaesen.Launcher.Core;

namespace Vaesen.Launcher.Tests;

/// <summary>A temp folder with a tiny fake game that can be published in several versions.</summary>
public sealed class TestGame : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "vaesen-launcher-tests", Guid.NewGuid().ToString("N"));
    public string BuildDirectory => Path.Combine(Root, "build");
    public string PublishDirectory => Path.Combine(Root, "publish");
    public string InstallDirectory => Path.Combine(Root, "install");
    public GameInstallation Installation => new(InstallDirectory);

    public TestGame() => Directory.CreateDirectory(BuildDirectory);

    public void Write(string relativePath, string content)
    {
        var path = Path.Combine(BuildDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void WriteBytes(string relativePath, int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        var path = Path.Combine(BuildDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public void Remove(string relativePath) => File.Delete(Path.Combine(BuildDirectory, relativePath));

    public Task<GameManifest> PublishAsync(string version, string platform = GamePlatform.Win64) =>
        BuildPublisher.PublishAsync(new PublishOptions
        {
            BuildDirectory = BuildDirectory,
            OutputDirectory = PublishDirectory,
            Version = version,
            Platform = platform,
            Executable = "Game.exe",
        });

    public GameUpdater Updater(IUpdateSource? source = null) =>
        new(source ?? new FolderUpdateSource(PublishDirectory), Installation, "live", GamePlatform.Win64)
        {
            RetryDelay = TimeSpan.FromMilliseconds(10),
        };

    public string Installed(string relativePath) => File.ReadAllText(Path.Combine(InstallDirectory, relativePath));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}
