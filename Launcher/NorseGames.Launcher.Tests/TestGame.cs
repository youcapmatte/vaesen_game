using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>A temp folder with a tiny fake game that can be published in several versions.</summary>
/// <param name="game">Which game it stands in for; Vaesen unless given.</param>
public sealed class TestGame(GameDefinition? game = null) : IDisposable
{
    /// <summary>A second game, published the way every game after Vaesen is: in a folder of its own on the host.</summary>
    public static GameDefinition Other { get; } = new() { Id = "ragnarok", Name = "Ragnarok", Tagline = "A test game", HostPath = "games/ragnarok" };

    public GameDefinition Game { get; } = game ?? LegacyVaesenLauncher.Game;
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "norse-games-launcher-tests", Guid.NewGuid().ToString("N"));
    public string BuildDirectory => Directory.CreateDirectory(Path.Combine(Root, "build")).FullName;
    public string PublishDirectory => Path.Combine(Root, "publish");
    public string InstallDirectory => Path.Combine(Root, "install");
    public GameInstallation Installation => new(InstallDirectory);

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
            Game = Game,
            BuildDirectory = BuildDirectory,
            OutputDirectory = PublishDirectory,
            Version = version,
            Platform = platform,
            Executable = "Game.exe",
        });

    public GameUpdater Updater(IUpdateSource? source = null) =>
        new(source ?? new FolderUpdateSource(PublishDirectory), Game, Installation, "live", GamePlatform.Win64)
        {
            RetryDelay = TimeSpan.FromMilliseconds(10),
        };

    /// <summary>Launcher settings that install this game here and update from its publish folder.</summary>
    public LauncherSettings Settings()
    {
        var settings = new LauncherSettings { UpdateUrl = PublishDirectory };
        settings.For(Game).InstallDirectory = InstallDirectory;
        return settings;
    }

    public string Installed(string relativePath) => File.ReadAllText(Path.Combine(InstallDirectory, relativePath));

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}
