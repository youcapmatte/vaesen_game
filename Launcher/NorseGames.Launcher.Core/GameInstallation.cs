namespace NorseGames.Launcher.Core;

/// <summary>The folder the game is installed in, and the launcher's own bookkeeping inside it.</summary>
public sealed class GameInstallation(string root)
{
    public const string StateFolderName = ".launcher";

    public string Root { get; } = Path.GetFullPath(root);
    public string StateDirectory => Path.Combine(Root, StateFolderName);
    public string DownloadsDirectory => Path.Combine(StateDirectory, "downloads");
    /// <summary>Files of a version that is not out yet.</summary>
    public string AheadDirectory => Path.Combine(StateDirectory, "ahead");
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

    /// <summary>
    /// Takes the game off the machine: the files of the installed build, the launcher's bookkeeping, and the folders
    /// that are empty after that. Files the launcher did not put there stay, and their folders with them.
    /// </summary>
    public void Uninstall()
    {
        var manifest = LoadManifest() ?? throw new InvalidOperationException("The game is not installed.");
        foreach (var path in manifest.Files.Select(file => Resolve(file.Path)).Where(File.Exists))
            File.Delete(Writable(path));
        // Last: until then a removal that was interrupted can be done again.
        if (Directory.Exists(StateDirectory))
            Directory.Delete(StateDirectory, recursive: true);
        foreach (var folder in manifest.Files.SelectMany(file => Parents(file.Path)).Distinct(StringComparer.Ordinal).OrderByDescending(folder => folder.Length))
            DeleteIfEmpty(Resolve(folder));
        DeleteIfEmpty(Root);
    }

    private static string Writable(string path)
    {
        if (OperatingSystem.IsWindows() && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            File.SetAttributes(path, FileAttributes.Normal);
        return path;
    }

    private static IEnumerable<string> Parents(string relativePath)
    {
        for (var at = relativePath.LastIndexOf('/'); at > 0; at = relativePath.LastIndexOf('/', at - 1))
            yield return relativePath[..at];
    }

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An empty folder someone is looking at: it does no harm.
        }
    }
}
