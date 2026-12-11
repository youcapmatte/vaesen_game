using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>Taking over from the Vaesen Launcher (up to 0.2.x) on a machine that has it.</summary>
public class LegacyVaesenLauncherTests
{
    /// <summary>A temp folder laid out like the Vaesen Launcher left a user's folders.</summary>
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "norse-games-launcher-tests", Guid.NewGuid().ToString("N"));
        public string OldSettings => Path.Combine(Root, "Roaming", "Vaesen", "Launcher", "settings.json");
        public string OldGame => Path.Combine(Root, "Local", "Vaesen", "Game");
        public string OldLauncherDirectory => Path.Combine(Root, "Local", "Vaesen", "Launcher");
        public string OldLauncher => Path.Combine(OldLauncherDirectory, "VaesenLauncher.exe");
        public string OldShortcut => Path.Combine(Root, "Start Menu", "Vaesen Launcher.lnk");
        public string NewDirectory => Path.Combine(Root, "Local", "Norse Games", "Launcher");
        public string NewShortcut => Path.Combine(Root, "Start Menu", "Norse Launcher.lnk");

        public void WriteOldSettings(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OldSettings)!);
            File.WriteAllText(OldSettings, json);
        }

        public void InstallOldGame(string? directory = null) =>
            new GameInstallation(directory ?? OldGame).SaveManifest(new GameManifest { Version = "0.1.0", Executable = "Game.exe" });

        public LauncherSettings? Import() => LegacyVaesenLauncher.ImportSettings(OldSettings, OldGame);

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_machine_without_the_vaesen_launcher_has_nothing_to_carry_over()
    {
        using var fixture = new Fixture();

        Assert.Null(fixture.Import());
    }

    [Fact]
    public void A_game_in_the_old_default_folder_stays_there_even_if_settings_were_never_saved()
    {
        using var fixture = new Fixture();
        fixture.InstallOldGame();

        var settings = fixture.Import();

        Assert.NotNull(settings);
        Assert.Equal(fixture.OldGame, settings.InstallDirectoryFor(LegacyVaesenLauncher.Game));
        Assert.Equal("0.1.0", new GameInstallation(settings.InstallDirectoryFor(LegacyVaesenLauncher.Game)).LoadManifest()!.Version);
    }

    [Fact]
    public void Carries_over_the_update_server_the_chosen_folder_and_the_launch_options()
    {
        using var fixture = new Fixture();
        var chosen = Path.Combine(fixture.Root, "Games", "Vaesen");
        fixture.WriteOldSettings($$"""
            { "updateUrl": "D:\\Builds\\Publish", "channel": "beta", "installDirectory": {{System.Text.Json.JsonSerializer.Serialize(chosen)}}, "launchArguments": "-windowed" }
            """);

        var settings = fixture.Import();

        Assert.NotNull(settings);
        Assert.Equal(@"D:\Builds\Publish", settings.UpdateUrl);
        Assert.Equal("beta", settings.Channel);
        Assert.Equal(chosen, settings.For(LegacyVaesenLauncher.Game).InstallDirectory);
        Assert.Equal("-windowed", settings.For(LegacyVaesenLauncher.Game).LaunchArguments);
    }

    [Fact]
    public void Without_a_game_in_the_old_default_folder_a_new_install_goes_to_the_new_default()
    {
        using var fixture = new Fixture();
        fixture.WriteOldSettings($$"""
            { "updateUrl": "", "channel": "live", "installDirectory": {{System.Text.Json.JsonSerializer.Serialize(fixture.OldGame)}}, "launchArguments": "" }
            """);

        var settings = fixture.Import();

        Assert.NotNull(settings);
        Assert.Equal("", settings.For(LegacyVaesenLauncher.Game).InstallDirectory);
        Assert.Equal(LauncherSettings.DefaultInstallDirectory(LegacyVaesenLauncher.Game), settings.InstallDirectoryFor(LegacyVaesenLauncher.Game));
    }

    [Fact]
    public void Settings_that_cannot_be_read_do_not_stop_the_launcher()
    {
        using var fixture = new Fixture();
        fixture.WriteOldSettings("not json");
        fixture.InstallOldGame();

        Assert.Equal(fixture.OldGame, fixture.Import()!.InstallDirectoryFor(LegacyVaesenLauncher.Game));
    }

    [Fact]
    public void Settings_keep_each_game_apart_when_saved_and_read_back()
    {
        using var fixture = new Fixture();
        var path = Path.Combine(fixture.Root, "settings.json");
        var settings = new LauncherSettings { UpdateUrl = "https://example.test", SelectedGame = "ragnarok" };
        settings.For(LegacyVaesenLauncher.Game).LaunchArguments = "-windowed";
        settings.For(TestGame.Other).InstallDirectory = @"D:\Games\Ragnarok";
        settings.Save(path);

        var read = LauncherSettings.Load(path);

        Assert.Equal("https://example.test", read.UpdateUrl);
        Assert.Equal("ragnarok", read.SelectedGame);
        Assert.Equal("-windowed", read.For(LegacyVaesenLauncher.Game).LaunchArguments);
        Assert.Equal(LauncherSettings.DefaultInstallDirectory(LegacyVaesenLauncher.Game), read.InstallDirectoryFor(LegacyVaesenLauncher.Game));
        Assert.Equal(@"D:\Games\Ragnarok", read.InstallDirectoryFor(TestGame.Other));
    }

    [Fact]
    public void A_vaesen_launcher_that_updated_itself_moves_to_its_new_home_and_the_old_one_is_removed()
    {
        using var fixture = new Fixture();
        // What a 0.2.x launcher leaves after updating itself: the Norse Games launcher under the old name, plus
        // the file it replaced, the old Start menu entry, and the game next door.
        Directory.CreateDirectory(fixture.OldLauncherDirectory);
        File.WriteAllText(fixture.OldLauncher, "launcher 0.3.0");
        File.WriteAllText(fixture.OldLauncher + ".old", "launcher 0.2.2");
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.OldShortcut)!);
        File.WriteAllText(fixture.OldShortcut, fixture.OldLauncher);
        fixture.InstallOldGame();
        Assert.True(LauncherUpdater.IsPublishedLauncher(fixture.OldLauncher));

        LauncherInstaller Installer(string runningPath) =>
            new(runningPath, new Version(0, 3, 0), fixture.NewDirectory, fixture.NewShortcut,
                path => Version.Parse(File.ReadAllText(path).Split(' ')[1]),
                (shortcut, target) => File.WriteAllText(shortcut, target));

        // The old file installs itself under the new name and hands over...
        var installed = Installer(fixture.OldLauncher).Install();
        Assert.Equal(Path.Combine(fixture.NewDirectory, "NorseGamesLauncher.exe"), installed);
        Assert.Equal("launcher 0.3.0", File.ReadAllText(installed!));
        Assert.Equal(installed, File.ReadAllText(fixture.NewShortcut));

        // ... and the installed launcher, which has nothing left to install, clears the old one away.
        Assert.Null(Installer(installed!).Install());
        LegacyVaesenLauncher.RemoveLauncher(fixture.OldLauncherDirectory, fixture.OldShortcut);

        Assert.False(Directory.Exists(fixture.OldLauncherDirectory));
        Assert.False(File.Exists(fixture.OldShortcut));
        Assert.True(File.Exists(fixture.NewShortcut));
        Assert.NotNull(new GameInstallation(fixture.OldGame).LoadManifest());
    }

    [Fact]
    public void An_old_launcher_that_is_still_closing_is_removed_the_next_time()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.OldLauncherDirectory);
        File.WriteAllText(fixture.OldLauncher, "launcher 0.3.0");
        // Held the way Windows holds a running program.
        using (new FileStream(fixture.OldLauncher, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            LegacyVaesenLauncher.RemoveLauncher(fixture.OldLauncherDirectory, fixture.OldShortcut);
            if (OperatingSystem.IsWindows())
                Assert.True(File.Exists(fixture.OldLauncher));
        }

        LegacyVaesenLauncher.RemoveLauncher(fixture.OldLauncherDirectory, fixture.OldShortcut);

        Assert.False(Directory.Exists(fixture.OldLauncherDirectory));
    }
}
