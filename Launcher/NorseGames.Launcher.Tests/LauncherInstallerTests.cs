using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class LauncherInstallerTests
{
    /// <summary>A temp folder with a "downloaded" launcher, an empty install folder and an empty Start menu.</summary>
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "norse-games-launcher-tests", Guid.NewGuid().ToString("N"));
        public string Download => Path.Combine(Root, "Downloads", "NorseGamesLauncher-0.3.0-win-x64.exe");
        public string InstallDirectory => Path.Combine(Root, "Norse Games", "Launcher");
        public string Installed => Path.Combine(InstallDirectory, LauncherInstaller.ExecutableName);
        public string Shortcut => Path.Combine(Root, "Start Menu", "Norse Launcher.lnk");
        /// <summary>The version each file claims: its text is "launcher x.y.z".</summary>
        public List<string> ShortcutTargets { get; } = [];

        public Fixture()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Download)!);
            File.WriteAllText(Download, "launcher 0.3.0");
        }

        public LauncherInstaller Installer(string? runningPath = null, string version = "0.3.0") =>
            new(runningPath ?? Download, Version.Parse(version), InstallDirectory, Shortcut,
                path => Version.Parse(File.ReadAllText(path).Split(' ')[1]),
                (shortcut, target) =>
                {
                    ShortcutTargets.Add(target);
                    File.WriteAllText(shortcut, target);
                    // Stamped after its target, as a shortcut written just now is.
                    File.SetLastWriteTimeUtc(shortcut, File.GetLastWriteTimeUtc(target).AddSeconds(1));
                });

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void A_downloaded_launcher_installs_itself_with_a_start_menu_shortcut()
    {
        using var fixture = new Fixture();

        var start = fixture.Installer().Install();

        Assert.Equal(fixture.Installed, start);
        Assert.Equal("launcher 0.3.0", File.ReadAllText(fixture.Installed));
        Assert.Equal([fixture.Installed], fixture.ShortcutTargets);
        Assert.True(File.Exists(fixture.Download), "the download is left alone");
    }

    [Fact]
    public void The_installed_launcher_carries_on_and_restores_a_missing_shortcut()
    {
        using var fixture = new Fixture();
        fixture.Installer().Install();
        File.Delete(fixture.Shortcut);

        var start = fixture.Installer(runningPath: fixture.Installed).Install();

        Assert.Null(start);
        Assert.True(File.Exists(fixture.Shortcut));
    }

    [Fact]
    public void A_launcher_that_updated_itself_writes_its_shortcut_again()
    {
        using var fixture = new Fixture();
        fixture.Installer().Install();
        // What LauncherUpdater leaves: a newer file in the installed launcher's place.
        File.WriteAllText(fixture.Installed, "launcher 0.3.1");
        File.SetLastWriteTimeUtc(fixture.Installed, DateTime.UtcNow.AddMinutes(1));

        fixture.Installer(runningPath: fixture.Installed, version: "0.3.1").Install();
        fixture.Installer(runningPath: fixture.Installed, version: "0.3.1").Install();

        // Once at the install, once after the update, and not on every start after that.
        Assert.Equal(2, fixture.ShortcutTargets.Count);
    }

    [Fact]
    public void A_launcher_that_updated_itself_takes_its_new_name_in_the_start_menu()
    {
        using var fixture = new Fixture();
        // What 0.7.2 leaves: the launcher in its folder, and the entry it had then.
        Directory.CreateDirectory(fixture.InstallDirectory);
        File.WriteAllText(fixture.Installed, "launcher 0.7.3");
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.Shortcut)!);
        var previous = Path.Combine(Path.GetDirectoryName(fixture.Shortcut)!, "Norse Games.lnk");
        File.WriteAllText(previous, fixture.Installed);

        Assert.Null(fixture.Installer(runningPath: fixture.Installed, version: "0.7.3").Install());

        Assert.Equal(["Norse Launcher.lnk"], Directory.GetFiles(Path.GetDirectoryName(fixture.Shortcut)!).Select(Path.GetFileName));
    }

    [Fact]
    public void An_old_download_starts_the_newer_installed_launcher_without_replacing_it()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.InstallDirectory);
        File.WriteAllText(fixture.Installed, "launcher 0.4.0");

        var start = fixture.Installer().Install();

        Assert.Equal(fixture.Installed, start);
        Assert.Equal("launcher 0.4.0", File.ReadAllText(fixture.Installed));
    }

    [Fact]
    public void A_newer_download_replaces_an_installed_launcher_even_while_it_runs()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(fixture.InstallDirectory);
        File.WriteAllText(fixture.Installed, "launcher 0.2.0");
        // Held open the way Windows holds a running program: it cannot be deleted or written, only renamed.
        using (new FileStream(fixture.Installed, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            var start = fixture.Installer().Install();
            Assert.Equal(fixture.Installed, start);
        }

        Assert.Equal("launcher 0.3.0", File.ReadAllText(fixture.Installed));
    }

    [Fact]
    public void Writes_a_real_windows_shortcut()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var fixture = new Fixture();
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.Shortcut)!);

        LauncherInstaller.CreateShortcut(fixture.Shortcut, fixture.Download);

        // A .lnk file starts with its header size (0x4C) and holds the target path as UTF-16.
        var bytes = File.ReadAllBytes(fixture.Shortcut);
        Assert.Equal(0x4C, bytes[0]);
        Assert.Contains("NorseGamesLauncher-0.3.0-win-x64.exe", System.Text.Encoding.Unicode.GetString(bytes[(bytes.Length % 2)..]) + System.Text.Encoding.Unicode.GetString(bytes[1..^((bytes.Length - 1) % 2)]));
    }
}
