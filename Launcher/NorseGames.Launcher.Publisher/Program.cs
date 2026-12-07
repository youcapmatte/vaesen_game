using NorseGames.Launcher.Core;

// Prepares a packaged game build for the update host.
// Example:
//   dotnet run --project NorseGames.Launcher.Publisher -- --catalog Catalog\\live.json --game vaesen --build ..\Builds\Client\Win64\Shipping --version 0.4.0
//       --platform Win64 --executable VaesenGameClient.exe --out ..\Builds\Publish

string? Option(string name)
{
    var index = Array.IndexOf(args, "--" + name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

var build = Option("build");
var output = Option("out");
var version = Option("version");
var executable = Option("executable");
var catalogPath = Option("catalog");
var gameId = Option("game");
if (build is null || output is null || version is null || executable is null || catalogPath is null || gameId is null)
{
    Console.Error.WriteLine("""
        Usage: --catalog <catalog file, e.g. Launcher\Catalog\live.json> --game <id in the catalog>
               --build <packaged game folder> --out <publish folder> --version <x.y.z> --executable <relative path>
               [--platform Win64|Mac|Linux] [--channel live] [--args "<game command line>"]
        """);
    return 2;
}

var channel = Option("channel") ?? "live";
GameCatalog catalog;
try
{
    catalog = GameCatalog.FromJson(File.ReadAllText(catalogPath));
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
{
    Console.Error.WriteLine($"ERROR: {catalogPath}: {e.Message}");
    return 2;
}
var game = catalog.Find(gameId);
if (game is null)
{
    Console.Error.WriteLine($"ERROR: there is no game '{gameId}' in {catalogPath}. It has: {string.Join(", ", catalog.Games.Select(g => g.Id))}.");
    return 2;
}
if (catalog.Channel != channel)
{
    Console.Error.WriteLine($"ERROR: {catalogPath} is the catalog of the '{catalog.Channel}' channel, not of '{channel}'.");
    return 2;
}

try
{
    var manifest = await BuildPublisher.PublishAsync(new PublishOptions
    {
        Game = game,
        BuildDirectory = build,
        OutputDirectory = output,
        Version = version,
        Executable = executable,
        Platform = Option("platform") ?? GamePlatform.Win64,
        Channel = channel,
        Arguments = Option("args") ?? "",
    }, Console.WriteLine);
    // The catalog the build was published against goes next to it, for the upload that follows.
    var catalogOut = Path.Combine(output, GameCatalog.PathFor(channel));
    Directory.CreateDirectory(Path.GetDirectoryName(catalogOut)!);
    File.WriteAllText(catalogOut, catalog.ToJson());
    Console.WriteLine($"Published {game.Name} {manifest.Platform} {manifest.Version}.");
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("ERROR: " + e.Message);
    return 1;
}
