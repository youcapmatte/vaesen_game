using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public class App : Application
{
    private readonly CancellationTokenSource _watching = new();
    private string[] _arguments = [];

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Open(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    private void Open(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _arguments = desktop.Args ?? [];
        var settings = Program.Settings;
        var catalogs = new CatalogStore(CatalogStore.DefaultCacheDirectory);
        var known = catalogs.LoadCached(settings.Channel) ?? LegacyVaesenLauncher.Catalog;
        var account = new AccountService(AccountSettings.FromEnvironment(), CredentialStore.ForThisMachine(), AccountHttp, OpenBrowser);
        var servers = StoreSettings.FromEnvironment();
        var api = new ApiClient(servers, ApiHttp, account.GetAccessTokenAsync);
        var news = new NewsService(() => UpdateSource.Create(settings.EffectiveUpdateUrl), NewsService.DefaultCacheDirectory);
        MainWindow? window = null;
        var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => settings.Save(),
            () => settings.EffectiveUpdateUrl.Length == 0
                ? null
                : LauncherUpdater.ForRunningLauncher(UpdateSource.Create(settings.EffectiveUpdateUrl), MainViewModel.LauncherVersion),
            updater => updater.InstallAndRestart(window is { IsVisible: false } ? [LauncherArguments.Quiet] : _arguments, Program.GiveUpPlace),
            known.GamesFor(GamePlatform.Current),
            async ct => (await catalogs.FetchAsync(UpdateSource.Create(settings.EffectiveUpdateUrl), settings.Channel, ct))
                ?.GamesFor(GamePlatform.Current),
            account,
            new StoreClient(servers, ApiHttp, account.GetAccessTokenAsync),
            OpenBrowser,
            new FriendsClient(servers, ApiHttp, account.GetAccessTokenAsync),
            UserIdle.Get,
            SoundPlayer.Play,
            news,
            new ServerStatusViewModel(news.GetStatusAsync, api.IsThereAsync),
            new AccountClient(api),
            new ReportClient(api, AccountHttp),
            DesktopOfThisComputer.ForRunningLauncher())
        {
            // Only Windows is sure to have somewhere to stay.
            CanStayByTheClock = OperatingSystem.IsWindows(),
        };
        window = new MainWindow { DataContext = viewModel };
        if (Environment.ProcessPath is { } path && LauncherUpdater.IsPublishedLauncher(path))
            viewModel.Restart = () => StartAnew(path, window);

        var clock = viewModel.CanStayByTheClock ? CreateClockIcon(window) : null;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        window.WentAway += () => SetShown(clock, true);
        window.Opened += (_, _) => SetShown(clock, false);
        window.Closed += (_, _) =>
        {
            _watching.Cancel();
            SetShown(clock, false);
            desktop.Shutdown();
        };

        // Windows started it. Without somewhere to stay there has to be a window after all.
        if (_arguments.Contains(LauncherArguments.Quiet) && clock is not null)
            SetShown(clock, true);
        else
            desktop.MainWindow = window;

        if (Program.Place is { } place)
            place.Opened += arguments => Dispatcher.UIThread.Post(() =>
            {
                // Windows starting it beside one that is open already is no reason to show a window.
                if (arguments.Contains(LauncherArguments.Quiet))
                    return;
                SetShown(clock, false);
                window.ShowAgain();
                if (LauncherArguments.GameToPlay(arguments) is { } game)
                    _ = viewModel.PlayAsync(game);
            });
        _ = RunAsync(viewModel);
    }

    private async Task RunAsync(MainViewModel launcher)
    {
        await launcher.StartAsync();
        var game = LauncherArguments.GameToPlay(_arguments);
        _arguments = [];
        if (game is not null)
            await launcher.PlayAsync(game);
        await launcher.WatchAsync(_watching.Token);
    }

    /// <summary>The icon by the clock: a click opens the window, and its menu closes the launcher.</summary>
    private TrayIcon CreateClockIcon(MainWindow window)
    {
        var open = new NativeMenuItem(Texts.T("Open Norse Launcher"));
        open.Click += (_, _) => window.ShowAgain();
        var quit = new NativeMenuItem(Texts.T("Quit"));
        quit.Click += (_, _) => window.Quit();
        using var picture = AssetLoader.Open(new Uri("avares://NorseGamesLauncher/Assets/norse.ico"));
        var icon = new TrayIcon
        {
            Icon = new WindowIcon(picture),
            ToolTipText = "Norse Launcher",
            Menu = new NativeMenu { open, quit },
            IsVisible = false,
        };
        icon.Clicked += (_, _) => window.ShowAgain();
        TrayIcon.SetIcons(this, [icon]);
        return icon;
    }

    private static void SetShown(TrayIcon? icon, bool isShown)
    {
        if (icon is not null)
            icon.IsVisible = isShown;
    }

    /// <summary>Starts the launcher again and closes this one: what a change of language takes.</summary>
    private static void StartAnew(string path, MainWindow window)
    {
        Program.GiveUpPlace();
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            // The player opens it themself then.
            LauncherLog.Write("The launcher could not be started again", e);
        }
        window.Quit();
    }

    private static readonly HttpClient AccountHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>For the launcher's own servers, which are told which launcher is asking.</summary>
    private static readonly HttpClient ApiHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestHeaders = { { "X-Norse-Launcher", MainViewModel.LauncherVersion.ToString() } },
    };

    /// <summary>Opens an address in the player's own browser.</summary>
    private static void OpenBrowser(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp)
            throw new ArgumentException("Not a web address.", nameof(address));
        if (OperatingSystem.IsWindows())
            Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        else
            Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { address.AbsoluteUri }, UseShellExecute = false })?.Dispose();
    }
}
