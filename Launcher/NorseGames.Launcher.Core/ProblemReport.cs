using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NorseGames.Launcher.Core;

/// <summary>What the player says about a problem.</summary>
/// <param name="GameId">The game it is about, or "launcher".</param>
public sealed record ProblemReport(string GameId, string GameVersion, string LauncherVersion, string Platform, string Description);

/// <summary>Gathers the launcher's and a game's logs into one zip, without what is nobody's business.</summary>
public static partial class ReportLogs
{
    private const long MaxTotalBytes = 60L * 1024 * 1024;
    private const long MaxFileBytes = 10L * 1024 * 1024;
    /// <summary>What the API takes is 25 MB.</summary>
    private const long MaxZipBytes = 24L * 1024 * 1024;

    /// <summary>Where a game of Unreal keeps its logs and crashes on this machine, by the name it saves under.</summary>
    public static IReadOnlyList<string> FoldersOf(string savedAs)
    {
        if (savedAs.Length == 0)
            return [];
        static string In(Environment.SpecialFolder folder, params string[] rest) => Path.Combine([Environment.GetFolderPath(folder), .. rest]);
        var saved = OperatingSystem.IsWindows() ? In(Environment.SpecialFolder.LocalApplicationData, savedAs, "Saved")
            : OperatingSystem.IsMacOS() ? In(Environment.SpecialFolder.UserProfile, "Library", "Application Support", "Epic", savedAs, "Saved")
            : In(Environment.SpecialFolder.UserProfile, ".config", "Epic", savedAs, "Saved");
        string[] folders = [Path.Combine(saved, "Logs"), Path.Combine(saved, "Crashes")];
        return OperatingSystem.IsMacOS() ? [.. folders, In(Environment.SpecialFolder.UserProfile, "Library", "Logs", savedAs)] : folders;
    }

    /// <summary>The zip, or null when there is nothing to put in it.</summary>
    /// <param name="launcherFolder">Where the launcher's own log is.</param>
    /// <param name="gameFolders">From <see cref="FoldersOf"/>.</param>
    public static byte[]? Collect(string? launcherFolder, IReadOnlyList<string> gameFolders)
    {
        using var bytes = new MemoryStream();
        var count = 0;
        long total = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string name)
            {
                try
                {
                    var size = new FileInfo(path).Length;
                    if (size == 0 || size > MaxFileBytes || total + size > MaxTotalBytes || bytes.Length + size > MaxZipBytes)
                        return;
                    // The game may still be writing it.
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var content = new MemoryStream();
                    file.CopyTo(content);
                    var isText = Path.GetExtension(path).ToLowerInvariant() is ".log" or ".txt" or ".xml" or ".ini" or ".runtime-xml";
                    var data = isText ? Encoding.UTF8.GetBytes(Clean(Encoding.UTF8.GetString(content.ToArray()))) : content.ToArray();
                    using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                    entry.Write(data);
                    total += size;
                    count++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // One file less.
                }
            }

            if (launcherFolder is not null)
            {
                foreach (var name in new[] { LauncherLog.FileName, LauncherLog.PreviousFileName, "install-error.txt" })
                {
                    if (File.Exists(Path.Combine(launcherFolder, name)))
                        Add(Path.Combine(launcherFolder, name), "launcher/" + name);
                }
            }
            foreach (var folder in gameFolders.Where(Directory.Exists))
            {
                var root = Path.GetDirectoryName(folder)!;
                // The newest say most about what just happened. A crash's memory dump holds whatever was in memory, tokens
                // too: it stays here.
                var files = new DirectoryInfo(folder)
                    .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
                    .Where(file => !file.Extension.Equals(".dmp", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(20);
                foreach (var file in files)
                    Add(file.FullName, "game/" + Path.GetRelativePath(root, file.FullName).Replace('\\', '/'));
            }
        }
        return count == 0 || bytes.Length > MaxZipBytes ? null : bytes.ToArray();
    }

    /// <summary>Takes out sign-in tokens, e-mail addresses and the name of the player's account on the computer.</summary>
    public static string Clean(string text)
    {
        text = Token().Replace(text, "[token]");
        text = Secret().Replace(text, "$1[hidden]");
        text = Email().Replace(text, "[e-mail]");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3)
            text = text.Replace(home, "[home]", StringComparison.OrdinalIgnoreCase).Replace(home.Replace('\\', '/'), "[home]", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        return user.Length >= 3 ? Regex.Replace(text, $@"\b{Regex.Escape(user)}\b", "[user]", RegexOptions.IgnoreCase) : text;
    }

    /// <summary>The computer, in one line.</summary>
    public static string Computer =>
        $"{RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount} processors, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 30} GB";

    [GeneratedRegex(@"eyJ[\w-]{8,}\.[\w-]+(\.[\w-]+)*")]
    private static partial Regex Token();

    [GeneratedRegex(@"((?:authorization|bearer|password|secret|access_?token|refresh_?token|api_?key|x-vaesen-key)""?\s*[:= ]\s*""?)(?!bearer\b)[^\s""&,;]{4,}", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+")]
    private static partial Regex Email();
}

public interface IReportClient
{
    /// <summary>Gives the report's number, and whether the logs got through. The report counts also without them.</summary>
    Task<(string Id, bool LogsSent)> SendAsync(ProblemReport report, byte[]? logs, CancellationToken ct = default);
}

/// <summary>Sends a report, and after it the logs to where the API says they go.</summary>
public sealed class ReportClient(ApiClient api, HttpClient http) : IReportClient
{
    private sealed record Created(string Id, string? UploadUrl);

    public async Task<(string Id, bool LogsSent)> SendAsync(ProblemReport report, byte[]? logs, CancellationToken ct = default)
    {
        var created = await api.SendAsync<Created>(HttpMethod.Post, "api/support/reports", new
        {
            report.GameId, report.GameVersion, report.LauncherVersion, report.Platform, report.Description,
            HasLogs = logs is not null,
        }, ct);
        if (logs is null || !Uri.TryCreate(created.UploadUrl, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && !url.IsLoopback))
            return (created.Id, false);
        try
        {
            using var content = new ByteArrayContent(logs);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            using var response = await http.PutAsync(url, content, ct);
            return (created.Id, response.IsSuccessStatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (created.Id, false);
        }
    }
}
