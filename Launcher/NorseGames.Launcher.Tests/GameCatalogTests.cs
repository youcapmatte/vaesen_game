using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class GameCatalogTests
{
    private static GameCatalog Catalog(params GameDefinition[] games) => new() { Games = [.. games] };

    private static MainViewModel Launcher(TestGame host, IReadOnlyList<GameDefinition> known, Func<GameCatalog?> onHost) =>
        new(host.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: known,
            fetchGames: _ => Task.FromResult(onHost()?.GamesFor(GamePlatform.Current)));

    [Fact]
    public void A_game_without_a_host_path_lives_in_its_own_folder_and_survives_json()
    {
        var read = GameCatalog.FromJson("""
            { "games": [
                { "id": "vaesen", "name": "Vaesen", "hostPath": "", "sortOrder": 2 },
                { "id": "test-game", "name": "Test Game", "sortOrder": 1, "platforms": ["Win64", "Linux", "Mac"] },
                { "id": "hidden", "name": "Hidden", "visible": false },
                { "id": "console", "name": "Console", "platforms": ["Switch"] } ] }
            """);
        Assert.Equal("", read.Find("vaesen")!.HostPath);
        Assert.Equal("games/test-game", read.Find("test-game")!.HostPath);
        Assert.Equal(["test-game", "vaesen"], read.GamesFor(GamePlatform.Current).Select(game => game.Id));
        Assert.Equal(read.Games, GameCatalog.FromJson(read.ToJson()).Games);
    }

    [Theory]
    [InlineData("""{ "games": [ { "id": "Bad Id", "name": "x" } ] }""")]
    [InlineData("""{ "games": [ { "id": "a", "name": "x", "hostPath": "../other" } ] }""")]
    [InlineData("""{ "games": [ { "id": "a", "name": "x" }, { "id": "a", "name": "y" } ] }""")]
    [InlineData("""{ "games": [ { "id": "a" } ] }""")]
    [InlineData("""{ "formatVersion": 2, "games": [] }""")]
    [InlineData("not json")]
    public void A_catalog_that_makes_no_sense_is_refused(string json) =>
        Assert.Throws<InvalidDataException>(() => GameCatalog.FromJson(json));

    [Fact]
    public async Task The_catalog_is_read_from_the_host_and_kept_for_when_the_host_is_away()
    {
        using var host = new TestGame();
        var store = new CatalogStore(Path.Combine(host.Root, "cache"));
        var source = new FolderUpdateSource(host.PublishDirectory);
        Assert.Null(store.LoadCached("live"));
        Assert.Null(await store.FetchAsync(source, "live"));

        var path = Path.Combine(host.PublishDirectory, "catalog", "live.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Catalog(LegacyVaesenLauncher.Game, TestGame.Other).ToJson());
        Assert.Equal(["vaesen", "ragnarok"], (await store.FetchAsync(source, "live"))!.Games.Select(game => game.Id));

        File.Delete(path);
        Assert.Equal(["vaesen", "ragnarok"], store.LoadCached("live")!.Games.Select(game => game.Id));
        Assert.Null(store.LoadCached("beta"));
    }

    [Fact]
    public async Task A_game_added_to_the_catalog_appears_without_a_new_launcher_and_can_be_installed()
    {
        using var vaesen = new TestGame();
        using var other = new TestGame(TestGame.Other);
        vaesen.Write("Game.exe", "vaesen");
        await vaesen.PublishAsync("0.4.0", GamePlatform.Current);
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
        var settings = vaesen.Settings();
        settings.For(other.Game).InstallDirectory = other.InstallDirectory;
        var launcher = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => { },
            games: [vaesen.Game],
            fetchGames: _ => Task.FromResult<IReadOnlyList<GameDefinition>?>(Catalog(vaesen.Game, other.Game with { SortOrder = 2 }).GamesFor(GamePlatform.Current)));
        var first = launcher.Games[0];

        await launcher.StartAsync();

        Assert.Equal(["Vaesen", "Ragnarok"], launcher.Games.Select(game => game.Name));
        Assert.Same(first, launcher.Games[0]);
        Assert.Same(first, launcher.SelectedGame);
        Assert.Equal("Version 1.2.0 is ready to install", launcher.Games[1].StatusText);
    }

    [Fact]
    public async Task Games_follow_the_catalog_when_it_changes()
    {
        using var host = new TestGame();
        var renamed = TestGame.Other with { Name = "Ragnarök", SortOrder = 1 };
        GameCatalog? onHost = Catalog(TestGame.Other with { SortOrder = 1 }, LegacyVaesenLauncher.Game with { SortOrder = 2 });
        var launcher = Launcher(host, [LegacyVaesenLauncher.Game, TestGame.Other], () => onHost);
        await launcher.RefreshAsync();
        launcher.SelectedGame = launcher.Games[1];

        // Reordered: the same entries in the new order, the selection stays.
        Assert.Empty(await launcher.UpdateGamesAsync());
        Assert.Equal(["ragnarok", "vaesen"], launcher.Games.Select(game => game.Game.Id));
        Assert.Equal("ragnarok", launcher.SelectedGame.Game.Id);

        // Renamed: shown anew. Removed: gone, and the selection moves to a game that is there.
        onHost = Catalog(renamed);
        await launcher.RefreshAsync();
        var added = await launcher.UpdateGamesAsync();
        Assert.Equal(["Ragnarök"], launcher.Games.Select(game => game.Name));
        Assert.Same(launcher.Games[0], Assert.Single(added));
        Assert.Same(launcher.Games[0], launcher.SelectedGame);

        // No catalog on the host, an empty one, or a host that is away: the list stays.
        onHost = null;
        Assert.Empty(await launcher.UpdateGamesAsync());
        onHost = Catalog();
        Assert.Empty(await launcher.UpdateGamesAsync());
        var offline = new MainViewModel(host.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: [LegacyVaesenLauncher.Game], fetchGames: _ => throw new HttpRequestException("away"));
        Assert.Empty(await offline.UpdateGamesAsync());
        Assert.Equal(["Ragnarök"], launcher.Games.Select(game => game.Name));
        Assert.Equal(["Vaesen"], offline.Games.Select(game => game.Name));
    }

    [Fact]
    public void The_catalog_in_the_repository_lists_the_game_old_launchers_know_where_they_look_for_it()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "Catalog", "live.json")))
            directory = Path.GetDirectoryName(directory) ?? throw new FileNotFoundException("Launcher/Catalog/live.json");
        var catalog = GameCatalog.FromJson(File.ReadAllText(Path.Combine(directory, "Catalog", "live.json")));
        Assert.Equal("live", catalog.Channel);
        Assert.Equal(LegacyVaesenLauncher.Game.HostPath, catalog.Find(LegacyVaesenLauncher.Game.Id)!.HostPath);
        Assert.Equal([("vaesen", false), ("valhalla", true)], catalog.GamesFor(GamePlatform.Current).Select(game => (game.Id, game.ComingSoon)));
    }
}
