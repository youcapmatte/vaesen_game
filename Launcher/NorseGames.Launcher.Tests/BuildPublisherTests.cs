using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

public class BuildPublisherTests
{
    [Fact]
    public async Task Replaces_an_object_of_the_right_size_with_the_wrong_contents()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "the game");
        game.WriteBytes("Content/Game.ucas", 100_000, seed: 1);
        var manifest = await game.PublishAsync("1.0.0");
        var file = manifest.Files.Single(f => f.Path == "Content/Game.ucas");
        var target = Path.Combine(game.PublishDirectory, UpdateSource.ObjectPath(file.Sha256));
        // What a restart in the middle of a copy leaves: the full size, but not all of the contents.
        File.WriteAllBytes(target, new byte[file.Size]);

        await game.PublishAsync("1.0.0");

        Assert.Equal(file.Sha256, await GameUpdater.HashFileAsync(target, CancellationToken.None));
    }

    [Fact]
    public async Task Publishes_past_a_copy_that_was_cut_off_and_keeps_it_out_of_the_objects()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "the game");
        var sha = await GameUpdater.HashFileAsync(Path.Combine(game.BuildDirectory, "Game.exe"), CancellationToken.None);
        var partial = Path.Combine(game.PublishDirectory, "partial", sha);
        Directory.CreateDirectory(Path.GetDirectoryName(partial)!);
        File.WriteAllText(partial, "the g");

        await game.PublishAsync("1.0.0");

        var objects = Directory.GetFiles(Path.Combine(game.PublishDirectory, "objects"), "*", SearchOption.AllDirectories);
        Assert.Equal(sha, Path.GetFileName(Assert.Single(objects)));
        Assert.Equal(sha, await GameUpdater.HashFileAsync(objects[0], CancellationToken.None));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(partial)!));
    }

    [Fact]
    public async Task Leaves_intact_objects_alone()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "the game");
        var log = new List<string>();
        await game.PublishAsync("1.0.0");

        await BuildPublisher.PublishAsync(new PublishOptions
        {
            Game = game.Game,
            BuildDirectory = game.BuildDirectory,
            OutputDirectory = game.PublishDirectory,
            Version = "1.0.1",
            Platform = GamePlatform.Win64,
            Executable = "Game.exe",
        }, log.Add);

        Assert.DoesNotContain(log, line => line.Contains("  new "));
    }
}
