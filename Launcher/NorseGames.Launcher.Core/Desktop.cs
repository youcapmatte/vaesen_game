using System.Runtime.Versioning;
using Microsoft.Win32;

namespace NorseGames.Launcher.Core;

/// <summary>What the launcher is started with.</summary>
public static class LauncherArguments
{
    /// <summary>Opens by the clock, without its window: how Windows starts it.</summary>
    public const string Quiet = "--quiet";
    /// <summary>Followed by a game's id: opens on that game and starts it, as a shortcut on the desktop does.</summary>
    public const string Play = "--play";

    /// <summary>The id after <see cref="Play"/>, or null.</summary>
    public static string? GameToPlay(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i + 1 < arguments.Count; i++)
        {
            if (arguments[i] == Play)
                return arguments[i + 1];
        }
        return null;
    }
}

/// <summary>The computer's desktop: starting with it, and shortcuts on it.</summary>
public interface IDesktop
{
    /// <summary>The launcher can be started when the player signs in to the computer.</summary>
    bool CanStartWithComputer { get; }
    bool StartsWithComputer { get; set; }

    bool CanMakeShortcuts { get; }
    /// <summary>Puts a shortcut on the desktop that starts the game through the launcher.</summary>
    /// <param name="icon">The file whose icon it has.</param>
    void CreateShortcut(GameDefinition game, string icon);
    /// <summary>Removes the shortcut, when it is there and is the launcher's.</summary>
    void RemoveShortcut(GameDefinition game);
}

/// <summary>A computer the launcher does nothing of this on: a Mac, Linux, or a launcher that is not installed.</summary>
public sealed class NoDesktop : IDesktop
{
    public bool CanStartWithComputer => false;
    public bool StartsWithComputer { get => false; set { } }
    public bool CanMakeShortcuts => false;
    public void CreateShortcut(GameDefinition game, string icon) { }
    public void RemoveShortcut(GameDefinition game) { }
}

/// <param name="launcher">The installed launcher's file.</param>
[SupportedOSPlatform("windows")]
public sealed class WindowsDesktop(string launcher, string runKey = WindowsDesktop.RunKey, string? desktopFolder = null) : IDesktop
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Norse Launcher";

    private string Folder => desktopFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public bool CanStartWithComputer => true;

    public bool StartsWithComputer
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKey);
            return key?.GetValue(RunName) is string command && command.Contains(launcher, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(runKey);
            if (value)
                key.SetValue(RunName, $"\"{launcher}\" {LauncherArguments.Quiet}");
            else
                key.DeleteValue(RunName, throwOnMissingValue: false);
        }
    }

    public bool CanMakeShortcuts => true;

    private string ShortcutPath(GameDefinition game) =>
        Path.Combine(Folder, string.Concat(game.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))) + ".lnk");

    public void CreateShortcut(GameDefinition game, string icon) =>
        LauncherInstaller.CreateShortcut(ShortcutPath(game), launcher, $"{LauncherArguments.Play} {game.Id}", icon, game.Name);

    public void RemoveShortcut(GameDefinition game)
    {
        var path = ShortcutPath(game);
        // A shortcut of the same name may be the player's own.
        if (File.Exists(path) && LauncherInstaller.ShortcutTarget(path) is { } target && string.Equals(target, launcher, StringComparison.OrdinalIgnoreCase))
            File.Delete(path);
    }
}

public static class DesktopOfThisComputer
{
    /// <summary>For the launcher that is running: nothing for one that is not installed, whose file may be gone tomorrow.</summary>
    public static IDesktop ForRunningLauncher() =>
        OperatingSystem.IsWindows() && Environment.ProcessPath is { } path
        && string.Equals(Path.GetFullPath(path), Path.Combine(LauncherInstaller.DefaultInstallDirectory, LauncherInstaller.ExecutableName), StringComparison.OrdinalIgnoreCase)
            ? new WindowsDesktop(path)
            : new NoDesktop();
}
