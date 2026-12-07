using System.Security.Cryptography;

namespace NorseGames.Launcher.Core;

public enum InstallState { NotInstalled, UpdateAvailable, UpToDate }

/// <param name="DownloadSize">Bytes that differ from what is installed (the whole build when nothing is).</param>
public sealed record UpdateCheck(InstallState State, GameManifest Remote, GameManifest? Installed, long DownloadSize);

public enum UpdatePhase { Checking, Downloading, Finishing }

public readonly record struct UpdateProgress(UpdatePhase Phase, long BytesDone, long BytesTotal, string CurrentFile);

/// <summary>Brings an install folder in line with the build published on an update source.</summary>
public sealed class GameUpdater(IUpdateSource source, GameDefinition game, GameInstallation install, string channel, string platform)
{
    private const int MaxAttempts = 4;

    /// <summary>How long a download may deliver nothing before it is retried.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<UpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        var remote = await source.GetManifestAsync(game, channel, platform, ct);
        var installed = install.LoadManifest();
        if (installed is null)
            return new UpdateCheck(InstallState.NotInstalled, remote, null, remote.TotalSize);

        var have = installed.Files.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);
        var changed = remote.Files.Where(f => !have.TryGetValue(f.Path, out var sha) || sha != f.Sha256).Sum(f => f.Size);
        var same = installed.Version == remote.Version
            && installed.Executable == remote.Executable
            && installed.Arguments == remote.Arguments
            && installed.Files.Count == remote.Files.Count
            && changed == 0
            && remote.Files.All(f => have.ContainsKey(f.Path));
        return new UpdateCheck(same ? InstallState.UpToDate : InstallState.UpdateAvailable, remote, installed, changed);
    }

    /// <summary>
    /// Downloads what is missing or different, removes files the new build no longer has, and records the build as installed.
    /// Safe to interrupt: finished files stay, a half-downloaded file is resumed next time.
    /// </summary>
    /// <param name="verifyAll">Hash every file on disk instead of trusting the record of the last install (repair).</param>
    public async Task UpdateAsync(GameManifest remote, bool verifyAll = false, IProgress<UpdateProgress>? progress = null, CancellationToken ct = default)
    {
        var installed = install.LoadManifest();
        var trusted = verifyAll || installed is null
            ? []
            : installed.Files.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);

        // What is on disk already?
        var pending = new List<ManifestFile>();
        var toHash = new List<ManifestFile>();
        foreach (var file in remote.Files)
        {
            var info = new FileInfo(install.Resolve(file.Path));
            if (!info.Exists || info.Length != file.Size)
                pending.Add(file);
            else if (!trusted.TryGetValue(file.Path, out var sha) || sha != file.Sha256)
                toHash.Add(file);
        }

        var report = new Reporter(progress, UpdatePhase.Checking, toHash.Sum(f => f.Size));
        long checkedBytes = 0;
        foreach (var file in toHash)
        {
            var start = checkedBytes;
            var hash = await HashFileAsync(install.Resolve(file.Path), n => report.Set(start + n, file.Path), ct);
            checkedBytes += file.Size;
            if (hash != file.Sha256)
                pending.Add(file);
        }
        report.Set(checkedBytes, "", force: true);

        // Download.
        var downloadTotal = pending.Sum(f => f.Size);
        if (pending.Count > 0)
        {
            Directory.CreateDirectory(install.DownloadsDirectory);
            EnsureFreeSpace(downloadTotal);
        }
        report = new Reporter(progress, UpdatePhase.Downloading, downloadTotal);
        long downloaded = 0;
        foreach (var file in pending)
        {
            var start = downloaded;
            await DownloadAsync(file, n => report.Set(start + n, file.Path), ct);
            downloaded += file.Size;
        }
        report.Set(downloaded, "", force: true);

        // Clean up and record.
        progress?.Report(new UpdateProgress(UpdatePhase.Finishing, downloadTotal, downloadTotal, ""));
        if (installed is not null)
        {
            var keep = remote.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var old in installed.Files.Where(f => !keep.Contains(f.Path)))
                TryDelete(install.Resolve(old.Path));
        }
        install.SaveManifest(remote);
        if (Directory.Exists(install.DownloadsDirectory))
            try { Directory.Delete(install.DownloadsDirectory, recursive: true); } catch (IOException) { }
    }

    private async Task DownloadAsync(ManifestFile file, Action<long> onBytes, CancellationToken ct)
    {
        var target = install.Resolve(file.Path);
        var part = Path.Combine(install.DownloadsDirectory, file.Sha256 + ".part");

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await FetchAsync(file, part, onBytes, ct);
                var hash = await HashFileAsync(part, _ => { }, ct);
                if (hash != file.Sha256)
                {
                    File.Delete(part);
                    throw new InvalidDataException($"'{file.Path}' arrived damaged.");
                }
                break;
            }
            catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException && attempt < MaxAttempts)
            {
                // The .part file stays (unless it was damaged), so the next attempt carries on where this one stopped.
                await Task.Delay(RetryDelay * attempt, ct);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(part, target, overwrite: true);
        if (file.Executable && !OperatingSystem.IsWindows())
            File.SetUnixFileMode(target,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    private async Task FetchAsync(ManifestFile file, string part, Action<long> onBytes, CancellationToken ct)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > file.Size)
            have = 0;
        onBytes(have);
        if (have == file.Size && have > 0)
            return;

        await using var remote = await source.OpenObjectAsync(file.Sha256, have, ct);
        if (remote.Offset != have)
            have = 0; // the host sent the whole object: start over

        await using var output = new FileStream(part, have == 0 ? FileMode.Create : FileMode.Append,
            FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
        var buffer = new byte[1 << 17];
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                var read = await remote.Stream.ReadAsync(buffer, stall.Token);
                if (read == 0)
                    break;
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                have += read;
                onBytes(have);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"The download of '{file.Path}' stalled.");
        }

        if (have < file.Size)
            throw new IOException($"The download of '{file.Path}' ended early.");
    }

    private void EnsureFreeSpace(long needed)
    {
        long free;
        try
        {
            free = new DriveInfo(Path.GetPathRoot(install.Root)!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return; // cannot tell (network share, odd mount): let the download find out
        }
        if (free < needed)
            throw new InsufficientDiskSpaceException(needed, free);
    }

    private static async Task<string> HashFileAsync(string path, Action<long> onBytes, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            sha.AppendData(buffer, 0, read);
            total += read;
            onBytes(total);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    public static Task<string> HashFileAsync(string path, CancellationToken ct = default) => HashFileAsync(path, _ => { }, ct);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Passes progress on at most ten times a second, so the UI is not flooded.</summary>
    private sealed class Reporter(IProgress<UpdateProgress>? progress, UpdatePhase phase, long total)
    {
        private long _lastTicks;

        public void Set(long done, string file, bool force = false)
        {
            if (progress is null)
                return;
            var now = Environment.TickCount64;
            if (!force && now - _lastTicks < 100)
                return;
            _lastTicks = now;
            progress.Report(new UpdateProgress(phase, Math.Min(done, total), total, file));
        }
    }
}

public sealed class InsufficientDiskSpaceException(long needed, long free)
    : IOException($"Not enough disk space: {ByteSize.Format(needed)} needed, {ByteSize.Format(free)} free.");
