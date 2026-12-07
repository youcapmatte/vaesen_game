using System.Text.Json;

namespace Vaesen.Launcher.Core;

/// <summary>What the player can change, kept in the user's application-data folder.</summary>
public sealed class LauncherSettings
{
    /// <summary>
    /// The update host every launcher uses unless overridden: the CloudFront distribution (E2FWC5BFOBCWP4) in front
    /// of the vaesen-game-builds S3 bucket.
    /// </summary>
    public const string DefaultUpdateUrl = "https://d1hhrw115qinj1.cloudfront.net";

    public const string UpdateUrlVariable = "VAESEN_UPDATE_URL";

    /// <summary>An http(s) address or a local folder. Empty means <see cref="DefaultUpdateUrl"/>.</summary>
    public string UpdateUrl { get; set; } = "";
    public string Channel { get; set; } = "live";
    public string InstallDirectory { get; set; } = DefaultInstallDirectory;
    /// <summary>Extra command line for the game.</summary>
    public string LaunchArguments { get; set; } = "";

    public static string DefaultInstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vaesen", "Game");

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Vaesen", "Launcher", "settings.json");

    /// <summary>The update location in force: the environment variable, then the setting, then the built-in default.</summary>
    public string EffectiveUpdateUrl
    {
        get
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(UpdateUrlVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment))
                return fromEnvironment.Trim();
            return string.IsNullOrWhiteSpace(UpdateUrl) ? DefaultUpdateUrl : UpdateUrl.Trim();
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static LauncherSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), JsonOptions) ?? new();
                if (string.IsNullOrWhiteSpace(settings.InstallDirectory))
                    settings.InstallDirectory = DefaultInstallDirectory;
                if (string.IsNullOrWhiteSpace(settings.Channel))
                    settings.Channel = "live";
                return settings;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new LauncherSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }
}
