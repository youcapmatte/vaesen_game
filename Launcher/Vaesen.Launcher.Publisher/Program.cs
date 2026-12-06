using Vaesen.Launcher.Core;

// Prepares a packaged game build for the update host.
// Example:
//   dotnet run --project Vaesen.Launcher.Publisher -- --build ..\Builds\Client\Win64\Shipping --version 0.4.0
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
if (build is null || output is null || version is null || executable is null)
{
    Console.Error.WriteLine("""
        Usage: --build <packaged game folder> --out <publish folder> --version <x.y.z> --executable <relative path>
               [--platform Win64|Mac|Linux] [--channel live] [--args "<game command line>"]
        """);
    return 2;
}

try
{
    var manifest = await BuildPublisher.PublishAsync(new PublishOptions
    {
        BuildDirectory = build,
        OutputDirectory = output,
        Version = version,
        Executable = executable,
        Platform = Option("platform") ?? GamePlatform.Win64,
        Channel = Option("channel") ?? "live",
        Arguments = Option("args") ?? "",
    }, Console.WriteLine);
    Console.WriteLine($"Published {manifest.Platform} {manifest.Version}.");
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("ERROR: " + e.Message);
    return 1;
}
