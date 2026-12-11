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

        Settings = LauncherSettings.Load();
        Texts.Use(Settings.Language);
        var folder = Path.GetDirectoryName(LauncherSettings.DefaultPath)!;
        LauncherLog.Open(Path.Combine(folder, "Logs"));
        if (!TakePlace(folder, args))
            return 0;
        LauncherLog.Write($"Launcher {MainViewModel.LauncherVersion} opened on {ReportLogs.Computer}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                LauncherLog.Write("The launcher stopped: " + error);
        };
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            GiveUpPlace();
        }
    }

    public static LauncherSettings Settings { get; private set; } = new();

    /// <summary>This launcher's place as the only one, or null when it runs without (a development build).</summary>
    public static SingleInstance? Place { get; private set; }

    public static void GiveUpPlace()
    {
        Place?.Dispose();
        Place = null;
    }

    /// <summary>False when a launcher was open already: it has come to the front, and this one is not needed.</summary>
    private static bool TakePlace(string folder, string[] args)
    {
        // A development build may run beside the installed launcher.
        if (Environment.ProcessPath is not { } path || !LauncherUpdater.IsPublishedLauncher(path))
            return true;
        try
        {
            // A launcher for other servers is another launcher.
            Place = SingleInstance.Claim(folder, Settings.EffectiveUpdateUrl + "|" + StoreSettings.FromEnvironment().ApiUrl, args, TimeSpan.FromSeconds(10));
            return Place is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Two launchers are better than none.
            LauncherLog.Write("The launcher could not see whether another is open", e);
            return true;
        }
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
