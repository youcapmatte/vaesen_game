using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A launcher about to be replaced runs the new file like this first, to see that it starts.
        if (args.Contains(LauncherUpdater.SelfTestArgument))
            return 0;
        if (StartInstalledLauncher(args))
            return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// On Windows a downloaded launcher installs itself (LauncherInstaller) and hands over to the installed copy.
    /// False when this process should carry on: it is the installed one, or installing did not work.
    /// </summary>
    private static bool StartInstalledLauncher(string[] args)
    {
        try
        {
            var installer = LauncherInstaller.ForRunningLauncher(MainViewModel.LauncherVersion);
            var installed = installer?.Install();
            if (installed is null)
            {
                // The installed launcher takes the Vaesen Launcher it came from off the machine.
                if (installer is not null)
                    LegacyVaesenLauncher.RemoveLauncher();
                return false;
            }
            using var started = Process.Start(new ProcessStartInfo(installed, args) { UseShellExecute = false });
            return started is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or COMException)
        {
            // A launcher that runs from where it was downloaded is better than none. Why is kept next to the settings.
            try
            {
                var log = Path.Combine(Path.GetDirectoryName(LauncherSettings.DefaultPath)!, "install-error.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                File.WriteAllText(log, $"{DateTime.Now:u} {Environment.ProcessPath}{Environment.NewLine}{e}{Environment.NewLine}");
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
            {
            }
            return false;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
