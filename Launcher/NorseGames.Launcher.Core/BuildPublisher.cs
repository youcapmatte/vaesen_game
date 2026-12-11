namespace NorseGames.Launcher.Core;

public sealed record PublishOptions
{
    /// <summary>The game the build is of: decides where on the update host its manifest goes.</summary>
    public required GameDefinition Game { get; init; }
    /// <summary>The packaged game, e.g. Builds\Client\Win64\Shipping.</summary>
    public required string BuildDirectory { get; init; }
    /// <summary>Folder that mirrors the update host; sync it to the bucket afterwards.</summary>
    public required string OutputDirectory { get; init; }
    public required string Version { get; init; }
    public required string Platform { get; init; }
    /// <summary>File to start, relative to the build folder.</summary>
    public required string Executable { get; init; }
    public string Arguments { get; init; } = "";
    public string Channel { get; init; } = "live";
}

/// <summary>Turns a packaged build into a manifest and content-named objects, in the layout <see cref="IUpdateSource"/> reads.</summary>
public static class BuildPublisher
{
    public static async Task<GameManifest> PublishAsync(PublishOptions options, Action<string>? log = null, CancellationToken ct = default)
    {
        var buildRoot = Path.GetFullPath(options.BuildDirectory);
        if (!Directory.Exists(buildRoot))
            throw new DirectoryNotFoundException($"Build folder not found: {buildRoot}");
        var executable = options.Executable.Replace('\\', '/');

        var files = new List<ManifestFile>();
        long copied = 0;
        foreach (var path in Directory.EnumerateFiles(buildRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(buildRoot, path).Replace('\\', '/');
            if (IsExcluded(relative))
                continue;

            var sha = await GameUpdater.HashFileAsync(path, ct);
            var size = new FileInfo(path).Length;
            files.Add(new ManifestFile
            {
                Path = relative,
                Size = size,
                Sha256 = sha,
                Executable = NeedsExecuteBit(relative, executable, options.Platform),
            });

            var target = Path.Combine(options.OutputDirectory, UpdateSource.ObjectPath(sha));
            if (!await IsIntactAsync(target, size, sha, ct))
            {
                await CopyObjectAsync(path, target, sha, options.OutputDirectory, ct);
                copied += size;
                log?.Invoke($"  new      {relative} ({ByteSize.Format(size)})");
            }
        }

        if (files.All(f => f.Path != executable))
            throw new FileNotFoundException($"The executable '{executable}' is not in the build folder.");

        var manifest = new GameManifest
        {
            Version = options.Version,
            Platform = options.Platform,
            Executable = executable,
            Arguments = options.Arguments,
            Files = files,
        };
        // The manifest players get, and a copy that stays: putting an old copy back as manifest.json is a rollback.
        var manifestPath = Path.Combine(options.OutputDirectory, UpdateSource.ManifestPath(options.Game, options.Channel, options.Platform));
        var versionPath = Path.Combine(options.OutputDirectory, UpdateSource.ManifestPath(options.Game, options.Channel, options.Platform, options.Version));
        foreach (var path in new[] { versionPath, manifestPath })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, manifest.ToJson(), ct);
        }

        log?.Invoke($"{files.Count} files, {ByteSize.Format(manifest.TotalSize)} in the build; {ByteSize.Format(copied)} new to this output folder.");
        log?.Invoke($"Manifest: {manifestPath}");
        return manifest;
    }

    /// <summary>
    /// Compares the contents, not only the size: a copy that was cut off (the PC restarted) can have its full size already.
    /// </summary>
    private static async Task<bool> IsIntactAsync(string file, long size, string sha, CancellationToken ct) =>
        File.Exists(file) && new FileInfo(file).Length == size && await GameUpdater.HashFileAsync(file, ct) == sha;

    /// <summary>
    /// Copies under another name, outside the objects folder that gets uploaded, and gives the object its name only when
    /// its contents are right.
    /// </summary>
    private static async Task CopyObjectAsync(string source, string target, string sha, string outputDirectory, CancellationToken ct)
    {
        var partial = Path.Combine(outputDirectory, "partial", sha);
        Directory.CreateDirectory(Path.GetDirectoryName(partial)!);
        File.Copy(source, partial, overwrite: true);
        if (await GameUpdater.HashFileAsync(partial, ct) != sha)
            throw new IOException($"The copy of {source} differs from the original. Was the build still being written?");

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(partial, target, overwrite: true);
    }

    /// <summary>Debug symbols, Unreal's staging lists and the launcher's own folder never ship.</summary>
    private static bool IsExcluded(string relative)
    {
        var name = Path.GetFileName(relative);
        return name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".debug", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".sym", StringComparison.OrdinalIgnoreCase)
            || (name.StartsWith("Manifest_", StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal))
            || relative.StartsWith(GameInstallation.StateFolderName + "/", StringComparison.Ordinal);
    }

    private static bool NeedsExecuteBit(string relative, string executable, string platform)
    {
        if (platform == GamePlatform.Win64)
            return false;
        return relative == executable
            || relative.EndsWith(".sh", StringComparison.Ordinal)
            || relative.Contains(".app/Contents/MacOS/", StringComparison.Ordinal)
            || (relative.Contains("/Binaries/Linux/", StringComparison.Ordinal) && !Path.HasExtension(relative));
    }
}
