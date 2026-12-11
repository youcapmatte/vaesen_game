using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>
/// What the launcher left on a machine while it was Vaesen's own (the "Vaesen Launcher", up to 0.2.x), and how the
/// Norse Games launcher takes over from it.
///
/// An installed Vaesen Launcher updates itself to the Norse Games launcher like to any other version: it downloads
/// the new file into its own place, <c>%LOCALAPPDATA%\Vaesen\Launcher\VaesenLauncher.exe</c>, and starts it. From
/// there <see cref="LauncherInstaller"/> installs it under its new name, settings are carried over the first time
/// they are read (<see cref="ImportSettings"/>), and the installed launcher removes the old one
/// (<see cref="RemoveLauncher"/>). The game stays where it was installed.
/// </summary>
public static class LegacyVaesenLauncher
{
    /// <summary>What the launcher's file name started with: VaesenLauncher.exe, VaesenLauncher-0.2.2-win-x64.exe.</summary>
    public const string ExecutablePrefix = "VaesenLauncher";
    public const string ShortcutName = "Vaesen Launcher";

    /// <summary>
    /// The one game the launcher had before its games came from a catalog. Its builds are at the root of the update
    /// host, where launchers up to 0.2.x look for them. The catalog lists it the same way; this copy is what the
    /// launcher shows while it has never read a catalog, and whose settings <see cref="ImportSettings"/> fills in.
    /// </summary>
    public static GameDefinition Game { get; } = new()
    {
        Id = "vaesen",
        Name = "Vaesen",
        Tagline = "Mysteries of the mythic North",
        HostPath = "",
        SavedAs = "VaesenGame",
        SortOrder = 1,
    };

    /// <summary>What the launcher lists until it has read a catalog from the update host.</summary>
    public static GameCatalog Catalog { get; } = new() { Games = [Game] };

    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vaesen", "Launcher", "settings.json");

    /// <summary>Where the game was installed unless the player chose another folder.</summary>
    public static string GameDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vaesen", "Game");

    public static string InstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vaesen", "Launcher");

    /// <summary>
    /// Settings that carry over what the Vaesen Launcher had: the update server, and for Vaesen the install folder
    /// and launch options. Null when the Vaesen Launcher left nothing on this machine.
    /// </summary>
    public static LauncherSettings? ImportSettings(string? settingsPath = null, string? gameDirectory = null)
    {
        settingsPath ??= SettingsPath;
        gameDirectory ??= GameDirectory;

        var settings = new LauncherSettings();
        var vaesen = settings.For(Game);
        var installDirectory = gameDirectory;
        var found = false;
        try
        {
            if (File.Exists(settingsPath))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(settingsPath));
                string Text(string name) =>
                    json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                        ? value.GetString()!.Trim()
                        : "";
                settings.UpdateUrl = Text("updateUrl");
                if (Text("channel") is { Length: > 0 } channel)
                    settings.Channel = channel;
                vaesen.LaunchArguments = Text("launchArguments");
                if (Text("installDirectory") is { Length: > 0 } chosen)
                    installDirectory = chosen;
                found = true;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        // The old default folder is only kept when the game is in it: a new install goes to the new default.
        try
        {
            var isOldDefault = string.Equals(Path.GetFullPath(installDirectory), Path.GetFullPath(gameDirectory), StringComparison.OrdinalIgnoreCase);
            if (!isOldDefault || new GameInstallation(installDirectory).LoadManifest() is not null)
            {
                vaesen.InstallDirectory = installDirectory;
                found = true;
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            // A folder name the system cannot read: the game installs to the new default.
        }
        return found ? settings : null;
    }

    /// <summary>
    /// Removes the Vaesen Launcher's program file and Start menu entry. Its settings and the game are left alone.
    /// The old launcher may still be closing: what cannot be deleted now goes the next time.
    /// </summary>
    public static void RemoveLauncher(string? installDirectory = null, string? shortcutPath = null)
    {
        installDirectory ??= InstallDirectory;
        shortcutPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName + ".lnk");
        try
        {
            if (File.Exists(shortcutPath))
                File.Delete(shortcutPath);
            if (!Directory.Exists(installDirectory))
                return;
            foreach (var file in Directory.EnumerateFiles(installDirectory, ExecutablePrefix + "*"))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
            // Only the launcher's own folder, and only once nothing is left in it.
            if (!Directory.EnumerateFileSystemEntries(installDirectory).Any())
                Directory.Delete(installDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
