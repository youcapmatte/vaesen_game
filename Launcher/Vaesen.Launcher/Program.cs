using Avalonia;
using Vaesen.Launcher.Core;

namespace Vaesen.Launcher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // A launcher about to be replaced runs the new file like this first, to see that it starts.
        if (args.Contains(LauncherUpdater.SelfTestArgument))
            return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
