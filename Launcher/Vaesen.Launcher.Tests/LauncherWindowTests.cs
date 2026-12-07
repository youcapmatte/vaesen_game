using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Vaesen.Launcher.Core;
using Vaesen.Launcher.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace Vaesen.Launcher.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Drives the real window without a screen. Screenshots land next to the test binaries, in Screenshots/.</summary>
public class LauncherWindowTests
{
    private static (MainWindow Window, MainViewModel ViewModel) Open(TestGame game)
    {
        var settings = new LauncherSettings
        {
            InstallDirectory = game.InstallDirectory,
            UpdateUrl = game.PublishDirectory,
        };
        var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => { });
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        return (window, viewModel);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "the launcher did not reach the expected state in time");
    }

    private static void Screenshot(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    [AvaloniaFact]
    public async Task Offers_install_then_play_and_shows_the_subscription_as_active()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.WriteBytes("Content/game.pak", 2_000_000, seed: 3);
        await game.PublishAsync("0.4.0", GamePlatform.Current);
        var (window, viewModel) = Open(game);

        await viewModel.RefreshAsync();
        Assert.Equal(LauncherState.NotInstalled, viewModel.State);
        Assert.Equal("Install", window.FindControl<Button>("PrimaryButton")!.Content);
        var subscription = window.FindControl<TextBlock>("SubscriptionStatus")!;
        Assert.Equal("Active", subscription.Text);
        Assert.Equal(Color.Parse("#4ADE80"), ((ISolidColorBrush)subscription.Foreground!).Color);
        Screenshot(window, "1-install");

        viewModel.PrimaryCommand.Execute(null);
        await WaitForAsync(() => viewModel.State == LauncherState.Ready);

        Assert.Equal("Play", window.FindControl<Button>("PrimaryButton")!.Content);
        Assert.True(viewModel.PrimaryCommand.CanExecute(null));
        Assert.Equal("Version 0.4.0", viewModel.InstalledVersionText);
        Screenshot(window, "2-play");

        // A new build is published while the launcher is open.
        game.Write("Game.exe", "exe 2");
        await game.PublishAsync("0.5.0", GamePlatform.Current);
        await viewModel.RefreshAsync();
        Assert.Equal(LauncherState.UpdateAvailable, viewModel.State);
        Assert.Equal("Update", viewModel.PrimaryText);
        Screenshot(window, "3-update");

        viewModel.ToggleSettingsCommand.Execute(null);
        Screenshot(window, "4-settings");
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_unreachable_server_still_lets_you_play_what_is_installed()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        var manifest = await game.PublishAsync("0.4.0", GamePlatform.Current);
        await game.Updater().UpdateAsync(manifest);
        Directory.Delete(game.PublishDirectory, recursive: true);
        var (window, viewModel) = Open(game);

        await viewModel.RefreshAsync();

        Assert.Equal(LauncherState.Ready, viewModel.State);
        Assert.True(viewModel.PrimaryCommand.CanExecute(null));
        window.Close();
    }
}
