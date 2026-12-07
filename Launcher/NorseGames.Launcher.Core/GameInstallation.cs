namespace NorseGames.Launcher.Core;

/// <summary>The folder the game is installed in, and the launcher's own bookkeeping inside it.</summary>
public sealed class GameInstallation(string root)
{
    public const string StateFolderName = ".launcher";

    public string Root { get; } = Path.GetFullPath(root);
    public string StateDirectory => Path.Combine(Root, StateFolderName);
    public string DownloadsDirectory => Path.Combine(StateDirectory, "downloads");
    private string ManifestPath => Path.Combine(StateDirectory, "installed.json");

    /// <summary>The manifest of the build that was last installed completely, or null.</summary>
    public GameManifest? LoadManifest()
    {
        try
        {
            return File.Exists(ManifestPath) ? GameManifest.FromJson(File.ReadAllText(ManifestPath)) : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            return null; // unreadable: treat as not installed, the files on disk are re-checked
        }
    }

    public void SaveManifest(GameManifest manifest)
    {
        Directory.CreateDirectory(StateDirectory);
        var temp = ManifestPath + ".tmp";
        File.WriteAllText(temp, manifest.ToJson());
        File.Move(temp, ManifestPath, overwrite: true);
    }

    /// <summary>Full path of a manifest file. Refuses paths that would land outside the install folder.</summary>
    public string Resolve(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        var inside = full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var firstSegment = relativePath.Replace('\\', '/').TrimStart('/').Split('/')[0];
        if (!inside || Path.IsPathRooted(relativePath) || firstSegment.Equals(StateFolderName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The manifest names a file outside the install folder: '{relativePath}'.");
        return full;
    }
}
