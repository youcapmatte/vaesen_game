using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using NorseGames.Launcher.Core;
using NorseGames.Launcher.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace NorseGames.Launcher.Tests;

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
    /// <summary>Opens the launcher with the given games, all updating from the first one's publish folder.</summary>
    private static (MainWindow Window, MainViewModel ViewModel) Open(params TestGame[] games)
    {
        var settings = games[0].Settings();
        foreach (var game in games)
            settings.For(game.Game).InstallDirectory = game.InstallDirectory;
        var viewModel = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => { },
            games: [.. games.Select(game => game.Game)]);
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
    public async Task Offers_install_then_play_and_says_nothing_about_a_subscription_it_does_not_know()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.WriteBytes("Content/game.pak", 2_000_000, seed: 3);
        await game.PublishAsync("0.4.0", GamePlatform.Current);
        var (window, launcher) = Open(game);
        var viewModel = launcher.SelectedGame;

        await launcher.RefreshAsync();
        Assert.Equal("Norse Launcher", window.Title);
        Assert.Equal("VAESEN", window.FindControl<TextBlock>("GameTitle")!.Text);
        Assert.Equal(GameState.NotInstalled, viewModel.State);
        Assert.Equal("Not installed", viewModel.ListStatusText);
        Assert.Equal("Install", window.FindControl<Button>("PrimaryButton")!.Content);
        Assert.False(window.FindControl<Border>("SubscriptionPill")!.IsVisible);
        Screenshot(window, "1-install");

        viewModel.PrimaryCommand.Execute(null);
        await WaitForAsync(() => viewModel.State == GameState.Ready);

        Assert.Equal("Play", window.FindControl<Button>("PrimaryButton")!.Content);
        Assert.True(viewModel.PrimaryCommand.CanExecute(null));
        Assert.Equal("Version 0.4.0", viewModel.InstalledVersionText);
        Assert.Equal("Version 0.4.0", viewModel.ListStatusText);
        Screenshot(window, "2-play");

        // A new build is published while the launcher is open.
        game.Write("Game.exe", "exe 2");
        await game.PublishAsync("0.5.0", GamePlatform.Current);
        await viewModel.RefreshAsync();
        Assert.Equal(GameState.UpdateAvailable, viewModel.State);
        Assert.Equal("Update", viewModel.PrimaryText);
        Screenshot(window, "3-update");

        viewModel.ToggleSettingsCommand.Execute(null);
        Screenshot(window, "4-game-options");
        viewModel.ToggleSettingsCommand.Execute(null);
        launcher.ToggleSettingsCommand.Execute(null);
        Screenshot(window, "5-launcher-settings");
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
        var (window, launcher) = Open(game);

        await launcher.RefreshAsync();

        Assert.Equal(GameState.Ready, launcher.SelectedGame.State);
        Assert.True(launcher.SelectedGame.PrimaryCommand.CanExecute(null));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Lists_every_game_and_each_installs_on_its_own()
    {
        using var vaesen = new TestGame();
        using var other = new TestGame(TestGame.Other);
        vaesen.Write("Game.exe", "vaesen");
        await vaesen.PublishAsync("0.4.0", GamePlatform.Current);
        // The second game is published to the same host, in its own folder.
        other.Write("Game.exe", "ragnarok");
        await BuildPublisher.PublishAsync(new PublishOptions
        {
            Game = other.Game,
            BuildDirectory = other.BuildDirectory,
            OutputDirectory = vaesen.PublishDirectory,
            Version = "1.2.0",
            Platform = GamePlatform.Current,
            Executable = "Game.exe",
        });
        Assert.True(File.Exists(Path.Combine(vaesen.PublishDirectory, "games", "ragnarok", "live", GamePlatform.Current, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(vaesen.PublishDirectory, "live", GamePlatform.Current, "manifest.json")));
        var (window, launcher) = Open(vaesen, other);

        await launcher.RefreshAsync();
        var list = window.FindControl<ListBox>("GameList")!;
        Assert.Equal(2, list.ItemCount);
        Assert.Equal(["Vaesen", "Ragnarok"], launcher.Games.Select(game => game.Name));
        Assert.Same(launcher.Games[0], launcher.SelectedGame);
        Assert.Equal("Version 0.4.0 is ready to install", launcher.Games[0].StatusText);
        Assert.Equal("Version 1.2.0 is ready to install", launcher.Games[1].StatusText);

        // Installing one game leaves the other as it was.
        launcher.Games[1].PrimaryCommand.Execute(null);
        await WaitForAsync(() => launcher.Games[1].State == GameState.Ready);
        Assert.Equal("ragnarok", other.Installed("Game.exe"));
        Assert.Equal(GameState.NotInstalled, launcher.Games[0].State);
        Assert.False(Directory.Exists(vaesen.InstallDirectory));

        // Choosing a game in the list shows its page.
        list.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(launcher.Games[1], launcher.SelectedGame);
        Assert.Equal("RAGNAROK", window.FindControl<TextBlock>("GameTitle")!.Text);
        Assert.Equal("Play", window.FindControl<Button>("PrimaryButton")!.Content);
        Screenshot(window, "6-two-games");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_coming_game_shows_its_own_logo_and_icon()
    {
        using var vaesen = new TestGame();
        using var valhalla = new TestGame(new GameDefinition
            { Id = "valhalla", Name = "Valhalla", Tagline = "Earn your place in Odin's hall", HostPath = "games/valhalla", ComingSoon = true });
        var (window, launcher) = Open(vaesen, valhalla);
        await launcher.RefreshAsync();
        var list = window.FindControl<ListBox>("GameList")!;
        list.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(GameState.ComingSoon, launcher.SelectedGame!.State);
        Assert.NotNull(launcher.SelectedGame.Icon);
        Assert.True(window.FindControl<Image>("GameLogo")!.IsVisible);
        Screenshot(window, "7-coming-game");
        window.Close();
    }

    [AvaloniaFact]
    public void Opens_on_the_game_that_was_shown_last_and_remembers_the_next_choice()
    {
        using var vaesen = new TestGame();
        using var other = new TestGame(TestGame.Other);
        var settings = vaesen.Settings();
        settings.SelectedGame = other.Game.Id;
        var saved = 0;
        var launcher = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => saved++,
            games: [vaesen.Game, other.Game]);
        Assert.Same(launcher.Games[1], launcher.SelectedGame);

        launcher.SelectedGame = launcher.Games[0];

        Assert.Equal("vaesen", settings.SelectedGame);
        Assert.Equal(1, saved);
    }

    [AvaloniaFact]
    public async Task A_game_keeps_its_own_install_folder_and_launch_options()
    {
        using var vaesen = new TestGame();
        using var other = new TestGame(TestGame.Other);
        var settings = vaesen.Settings();
        var launcher = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => { },
            games: [vaesen.Game, other.Game]);
        Assert.Equal(LauncherSettings.DefaultInstallDirectory(other.Game), launcher.Games[1].InstallDirectory);

        launcher.Games[1].InstallDirectory = other.InstallDirectory;
        launcher.Games[1].LaunchArguments = "-windowed";
        await launcher.Games[1].SaveSettingsCommand.ExecuteAsync(null);

        Assert.Equal(other.InstallDirectory, settings.InstallDirectoryFor(other.Game));
        Assert.Equal("-windowed", settings.For(other.Game).LaunchArguments);
        Assert.Equal(vaesen.InstallDirectory, settings.InstallDirectoryFor(vaesen.Game));
        Assert.Equal("", settings.For(vaesen.Game).LaunchArguments);
    }
}
