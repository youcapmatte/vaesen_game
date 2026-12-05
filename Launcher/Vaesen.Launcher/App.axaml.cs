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
            var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => settings.Save());
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            _ = viewModel.RefreshAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
