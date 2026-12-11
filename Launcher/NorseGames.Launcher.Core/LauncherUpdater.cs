using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>One launcher build on the update host: where it is, how big, and its SHA-256.</summary>
public sealed record LauncherFile(string Runtime, string Key, long Size, string Sha256);

/// <summary>
/// What <c>{root}/launcher-updates/latest.json</c> holds (written by Launcher\Publish.ps1 -Upload): the launcher
/// version on offer and one file per runtime (win-x64, linux-x64, osx-arm64, osx-x64).
/// </summary>
public sealed record LauncherRelease(string Version, IReadOnlyList<LauncherFile> Files)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static LauncherRelease FromJson(string json)
    {
        var release = JsonSerializer.Deserialize<LauncherRelease>(json, JsonOptions);
        if (release?.Version is null || release.Files is null)
            throw new InvalidDataException("The launcher release description is incomplete.");
        return release;
    }
}

/// <summary>A launcher newer than the one running, for this machine's runtime.</summary>
public sealed record LauncherUpdate(Version Version, LauncherFile File);

/// <summary>
/// Replaces the running launcher with a newer one from the update host. The launcher is a single file, so an update
/// is: download next to it (<c>.new</c>), check the hash, move the running file aside (<c>.old</c>, which every
/// system allows while it runs), move the new one into place, and start it (<see cref="InstallAndRestart"/>).
/// </summary>
public sealed class LauncherUpdater(IUpdateSource source, Version current, string runtime, string executablePath)
{
    public const string Prefix = "launcher-updates";
    public const string LatestPath = Prefix + "/latest.json";

    /// <summary>What a published launcher's file name starts with.</summary>
    public const string ExecutablePrefix = "NorseGamesLauncher";
    /// <summary>What the download site's file name starts with, since 0.7.3.</summary>
    public const string DownloadPrefix = "NorseLauncher";

    /// <summary>Started with this, a launcher exits at once with code 0: proof that the file runs on this machine.</summary>
    public const string SelfTestArgument = "--self-test";

    private string NewPath => executablePath + ".new";
    private string OldPath => executablePath + ".old";

    /// <summary>The runtime name of this machine, as Publish.ps1 names its builds.</summary>
    public static string CurrentRuntime
    {
        get
        {
            var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
            var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            return $"{os}-{arch}";
        }
    }

    /// <summary>
    /// An updater for the launcher that is running, or null when it is not a published launcher (run from the
    /// build output or by <c>dotnet</c>), which has nothing to replace.
    /// </summary>
    public static LauncherUpdater? ForRunningLauncher(IUpdateSource source, Version? current)
    {
        var path = Environment.ProcessPath;
        if (current is null || path is null)
            return null;
        if (!IsPublishedLauncher(path))
            return null;
        return new LauncherUpdater(source, current, CurrentRuntime, path);
    }

    /// <summary>Whether a process path is a launcher as players get it, not a development run.</summary>
    public static bool IsPublishedLauncher(string path)
    {
        // The download site hands the file out as NorseLauncher-<version>-<runtime>; "dotnet" is a development
        // run. A Vaesen Launcher that updated itself to this one still has its old file name.
        var name = Path.GetFileName(path);
        if (!name.StartsWith(ExecutablePrefix, StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase)
            && !name.StartsWith(LegacyVaesenLauncher.ExecutablePrefix, StringComparison.OrdinalIgnoreCase))
            return false;
        // A published launcher is one file; the build output has its assemblies beside it.
        return !File.Exists(Path.ChangeExtension(path, ".dll"));
    }

    /// <summary>Removes what an earlier update left behind. The old launcher may still be closing: then next time.</summary>
    public void CleanUp()
    {
        foreach (var path in new[] { OldPath, NewPath })
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The newer launcher on offer for this runtime, or null when there is none.</summary>
    public async Task<LauncherUpdate?> CheckAsync(CancellationToken ct = default)
    {
        await using var stream = await source.OpenFileAsync(LatestPath, ct);
        if (stream is null)
            return null;
        using var reader = new StreamReader(stream);
        var release = LauncherRelease.FromJson(await reader.ReadToEndAsync(ct));

        if (!Version.TryParse(release.Version, out var offered) || offered <= current)
            return null;
        var file = release.Files.FirstOrDefault(f => f.Runtime == runtime);
        if (file is null)
            return null;
        // The key comes from the host: it may only name a file under the launcher's own prefix.
        if (!file.Key.StartsWith(Prefix + "/", StringComparison.Ordinal) || file.Key.Contains("..") || file.Key.Contains('\\'))
            throw new InvalidDataException("The launcher release names a file outside its folder.");
        return new LauncherUpdate(offered, file);
    }

    /// <summary>Downloads the update next to the running launcher and checks it against its SHA-256.</summary>
    public async Task DownloadAsync(LauncherUpdate update, IProgress<UpdateProgress>? progress = null, CancellationToken ct = default)
    {
        var file = update.File;
        await using var remote = await source.OpenFileAsync(file.Key, ct)
            ?? throw new InvalidDataException("The new launcher is not on the update server.");
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var local = new FileStream(NewPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                var buffer = new byte[1 << 16];
                int read;
                while ((read = await remote.ReadAsync(buffer, ct)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await local.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    progress?.Report(new UpdateProgress(UpdatePhase.Downloading, done, file.Size, "launcher"));
                }
            }
            var sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (done != file.Size || !sha256.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded launcher is damaged.");
        }
        catch
        {
            try
            {
                File.Delete(NewPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    /// <summary>Puts the downloaded launcher in the running one's place.</summary>
    public void Apply()
    {
        if (!File.Exists(NewPath))
            throw new InvalidOperationException("No launcher update has been downloaded.");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(NewPath, File.GetUnixFileMode(executablePath) | UnixFileMode.UserExecute);

        File.Delete(OldPath);
        File.Move(executablePath, OldPath);
        try
        {
            File.Move(NewPath, executablePath);
        }
        catch
        {
            File.Move(OldPath, executablePath);
            throw;
        }
    }

    /// <summary>
    /// Swaps the downloaded launcher in, starts it and ends this process. Throws, with the running launcher back in
    /// place, when the new one does not start.
    /// </summary>
    /// <param name="beforeStart">Makes room for the new one, right before it starts.</param>
    public void InstallAndRestart(IReadOnlyList<string>? arguments = null, Action? beforeStart = null)
    {
        if (!File.Exists(NewPath))
            throw new InvalidOperationException("No launcher update has been downloaded.");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(NewPath, File.GetUnixFileMode(executablePath) | UnixFileMode.UserExecute);

        // Run the new file once before trusting it with the launcher's place. This also loads everything starting a
        // process needs: once the running file has been moved, a single-file app can no longer load code it has
        // not used yet.
        using (var test = Process.Start(new ProcessStartInfo(NewPath, SelfTestArgument) { UseShellExecute = false })
                          ?? throw new InvalidDataException("The new launcher could not be started."))
        {
            if (!test.WaitForExit(TimeSpan.FromSeconds(30)))
            {
                test.Kill();
                throw new InvalidDataException("The new launcher does not start on this machine.");
            }
            if (test.ExitCode != 0)
                throw new InvalidDataException("The new launcher does not start on this machine.");
        }

        Apply();
        try
        {
            beforeStart?.Invoke();
            using var started = Process.Start(new ProcessStartInfo(executablePath, arguments ?? []) { UseShellExecute = false });
        }
        catch
        {
            File.Move(executablePath, NewPath);
            File.Move(OldPath, executablePath);
            throw;
        }
        Environment.Exit(0);
    }

    public string ExecutablePath => executablePath;
}
