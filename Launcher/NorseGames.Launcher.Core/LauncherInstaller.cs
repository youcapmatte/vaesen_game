using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace NorseGames.Launcher.Core;

/// <summary>
/// Gives the launcher a fixed home on Windows. The download is one file with a long name
/// (NorseLauncher-0.7.3-win-x64.exe) that sits wherever the browser put it; Windows search and the Start menu
/// only know a program by a shortcut. So the first time it runs, the launcher copies itself to
/// <c>%LOCALAPPDATA%\Norse Games\Launcher\NorseGamesLauncher.exe</c>, adds "Norse Launcher" to the Start menu and
/// carries on from there. The download can be deleted afterwards. The same happens to a Vaesen Launcher that has
/// just updated itself to this one (<see cref="LegacyVaesenLauncher"/>).
/// </summary>
public sealed class LauncherInstaller(
    string runningPath,
    Version runningVersion,
    string installDirectory,
    string shortcutPath,
    Func<string, Version?> readVersion,
    Action<string, string> createShortcut)
{
    public const string ShortcutName = "Norse Launcher";
    /// <summary>The Start menu entry up to 0.7.2, when the launcher was called Norse Games like the company.</summary>
    public const string PreviousShortcutName = "Norse Games";
    /// <summary>Not the launcher's name: installed launchers replace this file when they update, and pinned icons point to it.</summary>
    public const string ExecutableName = "NorseGamesLauncher.exe";

    public string InstalledPath => Path.Combine(installDirectory, ExecutableName);
    public string ShortcutPath => shortcutPath;

    public static string DefaultInstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LauncherSettings.CompanyFolder, "Launcher");

    /// <summary>
    /// An installer for the launcher that is running, or null where there is nothing to install: not Windows, or
    /// not a published launcher (run from the build output or by <c>dotnet</c>).
    /// </summary>
    public static LauncherInstaller? ForRunningLauncher(Version? current)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        var path = Environment.ProcessPath;
        if (current is null || path is null || !LauncherUpdater.IsPublishedLauncher(path))
            return null;
        var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName + ".lnk");
        return new LauncherInstaller(path, current, DefaultInstallDirectory, shortcut, FileVersion, CreateShortcut);
    }

    /// <summary>
    /// Makes sure the launcher is in its folder with a Start menu shortcut. Returns the installed launcher to start
    /// in this one's place, or null when this one is the installed launcher.
    /// </summary>
    public string? Install()
    {
        var installed = InstalledPath;
        var isInstalled = string.Equals(Path.GetFullPath(runningPath), Path.GetFullPath(installed), StringComparison.OrdinalIgnoreCase);
        var copied = false;
        if (!isInstalled)
        {
            // An installed launcher that is as new as this file stays: it may have updated itself since the download.
            var existing = File.Exists(installed) ? readVersion(installed) : null;
            if (existing is null || existing < runningVersion)
            {
                Directory.CreateDirectory(installDirectory);
                MoveAside(installed);
                File.Copy(runningPath, installed);
                copied = true;
            }
        }
        // Also for an installed launcher: the shortcut may have been deleted. And written again whenever the launcher
        // file is newer than it (a new install, or the launcher updated itself): the Start menu keeps the icon it
        // read when it first saw a shortcut, and only reads it again when the shortcut changes.
        if (copied || !File.Exists(shortcutPath) || File.GetLastWriteTimeUtc(shortcutPath) < File.GetLastWriteTimeUtc(installed))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
            createShortcut(shortcutPath, installed);
        }
        RemovePreviousShortcut();
        return isInstalled ? null : installed;
    }

    private void RemovePreviousShortcut()
    {
        try
        {
            File.Delete(Path.Combine(Path.GetDirectoryName(shortcutPath)!, PreviousShortcutName + ".lnk"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Two entries for one launcher until the next time it opens.
        }
    }

    /// <summary>A launcher that is running cannot be overwritten, but it can be renamed; the .old file goes the next time a launcher opens.</summary>
    private static void MoveAside(string path)
    {
        if (!File.Exists(path))
            return;
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Move(path, path + ".old", overwrite: true);
        }
    }

    private static Version? FileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.FileVersion is null ? null : new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes a .lnk file. Its name is what the Start menu and Windows search show; the icon is the target's.</summary>
    [SupportedOSPlatform("windows")]
    public static void CreateShortcut(string shortcutPath, string targetPath) =>
        CreateShortcut(shortcutPath, targetPath, "", targetPath, "Install, update and play the games of Norse Games");

    /// <param name="arguments">What the target is started with.</param>
    /// <param name="iconPath">The file whose icon it has.</param>
    [SupportedOSPlatform("windows")]
    public static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string iconPath, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(Path.GetDirectoryName(targetPath)!);
            link.SetDescription(description);
            if (arguments.Length > 0)
                link.SetArguments(arguments);
            link.SetIconLocation(iconPath, 0);
            ((IPersistFile)link).Save(shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
        // Windows remembers icons by file name: without this, an icon pinned to the taskbar keeps the previous version's.
        SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>The program a shortcut starts, or null when it cannot be read.</summary>
    [SupportedOSPlatform("windows")]
    public static string? ShortcutTarget(string shortcutPath)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(shortcutPath, 0);
            var path = new System.Text.StringBuilder(1024);
            link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
            return path.Length > 0 ? path.ToString() : null;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    private const int AssociationsChanged = 0x08000000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, IntPtr item1, IntPtr item2);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // Every method up to the last one used has to be declared, in the order of the COM interface.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription(IntPtr name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr directory, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments(IntPtr arguments, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCommand);
        void SetShowCmd(int showCommand);
        void GetIconLocation(IntPtr iconPath, int max, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
