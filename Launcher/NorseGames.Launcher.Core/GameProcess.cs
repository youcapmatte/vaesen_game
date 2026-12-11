using System.Diagnostics;

namespace NorseGames.Launcher.Core;

public static class GameProcess
{
    /// <summary>Starts the installed game. Arguments from the manifest come first, then the player's own.</summary>
    public static Process Start(GameInstallation install, GameManifest manifest, string extraArguments = "")
    {
        var executable = install.Resolve(manifest.Executable);
        if (!File.Exists(executable))
            throw new FileNotFoundException(Texts.T("The game executable is missing. Use Verify files to repair the installation."), executable);

        var start = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            Arguments = $"{manifest.Arguments} {extraArguments}".Trim(),
            UseShellExecute = false,
        };
        return Process.Start(start) ?? throw new InvalidOperationException(Texts.T("The game did not start."));
    }
}
