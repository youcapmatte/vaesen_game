using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = LauncherSettings.Load();
            var catalogs = new CatalogStore(CatalogStore.DefaultCacheDirectory);
            var known = catalogs.LoadCached(settings.Channel) ?? LegacyVaesenLauncher.Catalog;
            var account = new AccountService(AccountSettings.FromEnvironment(), CredentialStore.ForThisMachine(), AccountHttp, OpenBrowser);
            var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => settings.Save(),
                () => settings.EffectiveUpdateUrl.Length == 0
                    ? null
                    : LauncherUpdater.ForRunningLauncher(UpdateSource.Create(settings.EffectiveUpdateUrl), MainViewModel.LauncherVersion),
                updater => updater.InstallAndRestart(),
                known.GamesFor(GamePlatform.Current),
                async ct => (await catalogs.FetchAsync(UpdateSource.Create(settings.EffectiveUpdateUrl), settings.Channel, ct))
                    ?.GamesFor(GamePlatform.Current),
                account,
                new StoreClient(StoreSettings.FromEnvironment(), AccountHttp, account.GetAccessTokenAsync),
                OpenBrowser,
                new FriendsClient(StoreSettings.FromEnvironment(), AccountHttp, account.GetAccessTokenAsync),
                UserIdle.Get,
                SoundPlayer.Play);
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            _ = viewModel.StartAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static readonly HttpClient AccountHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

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
