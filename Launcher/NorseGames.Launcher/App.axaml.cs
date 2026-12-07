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
            var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => settings.Save(),
                () => settings.EffectiveUpdateUrl.Length == 0
                    ? null
                    : LauncherUpdater.ForRunningLauncher(UpdateSource.Create(settings.EffectiveUpdateUrl), MainViewModel.LauncherVersion),
                updater => updater.InstallAndRestart(),
                known.GamesFor(GamePlatform.Current),
                async ct => (await catalogs.FetchAsync(UpdateSource.Create(settings.EffectiveUpdateUrl), settings.Channel, ct))
                    ?.GamesFor(GamePlatform.Current));
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            _ = viewModel.StartAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
