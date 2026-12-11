namespace NorseGames.Launcher.Core;

/// <summary>
/// What the launcher did, kept next to its settings for a problem report. Short: no tokens, no names, no addresses.
/// Safe from any thread, and never in the way: a log that cannot be written is not written.
/// </summary>
public static class LauncherLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Lock Gate = new();

    /// <summary>The folder of the log, or null until <see cref="Open"/>: tests and tools write none.</summary>
    public static string? Folder { get; private set; }

    public static void Open(string folder) => Folder = folder;

    public const string FileName = "launcher.log";
    public const string PreviousFileName = "launcher-previous.log";

    public static void Write(string line)
    {
        if (Folder is not { } folder)
            return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, FileName);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, Path.Combine(folder, PreviousFileName), overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z  {line.ReplaceLineEndings(" | ")}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Write(string what, Exception e) => Write($"{what}: {e.GetType().Name}: {e.Message}");
}
