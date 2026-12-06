using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Vaesen.Launcher.Core;

namespace Vaesen.Launcher;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = LauncherSettings.Load();
            var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => settings.Save(),
                () => settings.EffectiveUpdateUrl.Length == 0
                    ? null
                    : LauncherUpdater.ForRunningLauncher(UpdateSource.Create(settings.EffectiveUpdateUrl), MainViewModel.LauncherVersion),
                updater => updater.InstallAndRestart());
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            _ = viewModel.StartAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
