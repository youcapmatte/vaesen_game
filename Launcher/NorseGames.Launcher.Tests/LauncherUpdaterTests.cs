using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class LauncherUpdaterTests
{
    private const string Runtime = "win-x64";

    /// <summary>A temp folder with an "installed" launcher and an update host next to it.</summary>
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "norse-games-launcher-tests", Guid.NewGuid().ToString("N"));
        public string HostDirectory => Path.Combine(Root, "host");
        public string ExecutablePath => Path.Combine(Root, "app", "NorseGamesLauncher.exe");

        public Fixture()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ExecutablePath)!);
            File.WriteAllText(ExecutablePath, "launcher 0.1.0");
        }

        /// <summary>Puts a launcher build on the host the way Publish.ps1 -Upload does.</summary>
        public void Offer(string version, string content, string runtime = Runtime, string? sha256 = null)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            var key = $"{LauncherUpdater.Prefix}/{version}/{runtime}/NorseGamesLauncher.exe";
            var path = Path.Combine(HostDirectory, key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            var release = new
            {
                version,
                published = "2026-12-06T12:00:00Z",
                files = new[] { new { runtime, key, size = bytes.Length, sha256 = sha256 ?? Convert.ToHexStringLower(SHA256.HashData(bytes)) } },
            };
            File.WriteAllText(Path.Combine(HostDirectory, LauncherUpdater.LatestPath), JsonSerializer.Serialize(release));
        }

        public LauncherUpdater Updater(string current = "0.1.0") =>
            new(new FolderUpdateSource(HostDirectory), Version.Parse(current), Runtime, ExecutablePath);

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Downloads_a_newer_launcher_and_puts_it_in_place_of_the_running_one()
    {
        using var fixture = new Fixture();
        fixture.Offer("0.2.0", "launcher 0.2.0");
        var updater = fixture.Updater();

        var update = await updater.CheckAsync();
        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);

        await updater.DownloadAsync(update);
        updater.Apply();

        Assert.Equal("launcher 0.2.0", File.ReadAllText(fixture.ExecutablePath));
        Assert.Equal("launcher 0.1.0", File.ReadAllText(fixture.ExecutablePath + ".old"));
        Assert.False(File.Exists(fixture.ExecutablePath + ".new"));

        // The new launcher tidies up when it starts.
        updater.CleanUp();
        Assert.False(File.Exists(fixture.ExecutablePath + ".old"));
    }

    [Theory]
    [InlineData("0.1.0")] // the same version
    [InlineData("0.0.9")] // an older one: going back is done from the download site, not by the launcher
    public async Task Offers_nothing_when_the_host_has_no_newer_version(string offered)
    {
        using var fixture = new Fixture();
        fixture.Offer(offered, "launcher");

        Assert.Null(await fixture.Updater().CheckAsync());
    }

    [Fact]
    public async Task Offers_nothing_when_the_host_has_no_launcher_or_none_for_this_runtime()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.HostDirectory);
        Assert.Null(await fixture.Updater().CheckAsync());

        fixture.Offer("0.2.0", "launcher 0.2.0", runtime: "linux-x64");
        Assert.Null(await fixture.Updater().CheckAsync());
    }

    [Theory]
    [InlineData("NorseLauncher-0.7.3-win-x64.exe", true)]
    [InlineData("NorseLauncher-0.7.3-osx-arm64", true)]
    [InlineData("NorseGamesLauncher.exe", true)]
    [InlineData("NorseGamesLauncher-0.3.0-win-x64.exe", true)]
    [InlineData("NorseGamesLauncher-0.3.0-linux-x64", true)]
    // A Vaesen Launcher that updated itself to this one keeps its file name until it has installed itself anew.
    [InlineData("VaesenLauncher.exe", true)]
    [InlineData("VaesenLauncher-0.2.2-win-x64.exe", true)]
    [InlineData("dotnet.exe", false)]
    public void Knows_a_published_launcher_by_its_file_name(string fileName, bool published)
    {
        using var fixture = new Fixture();
        Assert.Equal(published, LauncherUpdater.IsPublishedLauncher(Path.Combine(fixture.Root, fileName)));
    }

    [Fact]
    public void A_launcher_with_its_assembly_beside_it_is_a_development_build()
    {
        using var fixture = new Fixture();
        File.WriteAllText(Path.ChangeExtension(fixture.ExecutablePath, ".dll"), "assembly");

        Assert.False(LauncherUpdater.IsPublishedLauncher(fixture.ExecutablePath));
    }

    [Fact]
    public async Task A_damaged_download_is_thrown_away_and_the_launcher_left_alone()
    {
        using var fixture = new Fixture();
        fixture.Offer("0.2.0", "launcher 0.2.0", sha256: new string('0', 64));
        var updater = fixture.Updater();
        var update = await updater.CheckAsync();

        await Assert.ThrowsAsync<InvalidDataException>(() => updater.DownloadAsync(update!));

        Assert.False(File.Exists(fixture.ExecutablePath + ".new"));
        Assert.Equal("launcher 0.1.0", File.ReadAllText(fixture.ExecutablePath));
        Assert.Throws<InvalidOperationException>(updater.Apply);
    }

    [Fact]
    public async Task Refuses_a_release_that_names_a_file_outside_the_launcher_folder()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(Path.Combine(fixture.HostDirectory, LauncherUpdater.Prefix));
        File.WriteAllText(Path.Combine(fixture.HostDirectory, LauncherUpdater.LatestPath), JsonSerializer.Serialize(new
        {
            version = "0.2.0",
            files = new[] { new { runtime = Runtime, key = "live/Win64/manifest.json", size = 1, sha256 = "" } },
        }));

        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Updater().CheckAsync());
    }

    [AvaloniaFact]
    public async Task The_window_updates_the_launcher_and_restarts_before_it_looks_at_the_game()
    {
        using var fixture = new Fixture();
        using var game = new TestGame();
        fixture.Offer("0.2.0", "launcher 0.2.0");
        LauncherUpdater? restarted = null;
        var viewModel = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            () => fixture.Updater(), updater => { updater.Apply(); restarted = updater; });

        await viewModel.StartAsync();

        Assert.Equal(fixture.ExecutablePath, restarted?.ExecutablePath);
        Assert.Equal("launcher 0.2.0", File.ReadAllText(fixture.ExecutablePath));
        Assert.True(viewModel.IsUpdatingLauncher);
        Assert.Equal("Restarting the launcher…", viewModel.LauncherStatusText);
        Assert.Equal(GameState.Checking, viewModel.SelectedGame.State);
    }

    [AvaloniaFact]
    public async Task The_window_carries_on_with_the_game_when_the_launcher_is_current_or_its_update_fails()
    {
        using var fixture = new Fixture();
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        await game.PublishAsync("0.4.0", GamePlatform.Current);
        fixture.Offer("0.2.0", "launcher 0.2.0", sha256: new string('0', 64));
        var restarted = false;
        var viewModel = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            () => fixture.Updater(), _ => restarted = true);

        await viewModel.StartAsync();

        Assert.False(restarted);
        Assert.False(viewModel.IsUpdatingLauncher);
        Assert.Equal(GameState.NotInstalled, viewModel.SelectedGame.State);
        Assert.Equal("launcher 0.1.0", File.ReadAllText(fixture.ExecutablePath));
    }
}
