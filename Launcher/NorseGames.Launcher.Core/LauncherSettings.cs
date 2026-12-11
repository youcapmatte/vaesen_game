using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>What the player can change for one game.</summary>
public sealed class GameSettings
{
    /// <summary>Empty means <see cref="LauncherSettings.DefaultInstallDirectory"/>.</summary>
    public string InstallDirectory { get; set; } = "";
    /// <summary>Extra command line for the game.</summary>
    public string LaunchArguments { get; set; } = "";
    /// <summary>How long the player has played, in seconds, counted by the launcher on this computer.</summary>
    public long PlayedSeconds { get; set; }
    /// <summary>When the player last stopped playing.</summary>
    public DateTimeOffset? LastPlayed { get; set; }
    /// <summary>Play the test version where there is one, instead of what everyone has.</summary>
    public bool TestVersion { get; set; }
    /// <summary>Download a coming update before it is out.</summary>
    public bool DownloadAhead { get; set; } = true;
}

/// <summary>What the player can change, kept in the user's application-data folder.</summary>
public sealed class LauncherSettings
{
    /// <summary>
    /// The update host every launcher uses unless overridden: the CloudFront distribution (E2FWC5BFOBCWP4) in front
    /// of the vaesen-game-builds S3 bucket.
    /// </summary>
    public const string DefaultUpdateUrl = "https://d1hhrw115qinj1.cloudfront.net";

    public const string UpdateUrlVariable = "NORSEGAMES_UPDATE_URL";
    /// <summary>What the variable was called while the launcher was Vaesen's own; still read.</summary>
    public const string LegacyUpdateUrlVariable = "VAESEN_UPDATE_URL";

    /// <summary>The folder name under the user's application-data folders.</summary>
    public const string CompanyFolder = "Norse Games";

    /// <summary>An http(s) address or a local folder. Empty means <see cref="DefaultUpdateUrl"/>.</summary>
    public string UpdateUrl { get; set; } = "";
    public string Channel { get; set; } = "live";
    /// <summary>The id of the game the launcher showed last.</summary>
    public string SelectedGame { get; set; } = "";
    /// <summary>Show what is new in the corner of the screen when the launcher is not in front.</summary>
    public bool DesktopNotifications { get; set; } = true;
    /// <summary>A pop for a message and a bell for a notification.</summary>
    public bool Sounds { get; set; } = true;
    /// <summary>A <see cref="Core.Language.Code"/>, or empty for the computer's language.</summary>
    public string Language { get; set; } = "";
    /// <summary>
    /// Closing the window leaves the launcher by the clock, so that messages still arrive. Null until the player has
    /// been asked.
    /// </summary>
    public bool? StayByTheClock { get; set; }
    /// <summary>By <see cref="GameDefinition.Id"/>.</summary>
    public Dictionary<string, GameSettings> Games { get; set; } = [];

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), CompanyFolder, "Launcher", "settings.json");

    public static string DefaultInstallDirectory(GameDefinition game) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), CompanyFolder, "Games", game.Name);

    /// <summary>The game's settings; made the first time they are asked for.</summary>
    public GameSettings For(GameDefinition game)
    {
        if (!Games.TryGetValue(game.Id, out var settings) || settings is null)
            Games[game.Id] = settings = new GameSettings();
        return settings;
    }

    /// <summary>The channel of the test versions, beside the one everyone plays.</summary>
    public const string TestChannel = "test";

    /// <summary>The channel the game's builds come from.</summary>
    public string ChannelFor(GameDefinition game) => For(game).TestVersion ? TestChannel : Channel;

    /// <summary>Where the game is or will be installed.</summary>
    public string InstallDirectoryFor(GameDefinition game)
    {
        var chosen = For(game).InstallDirectory;
        return string.IsNullOrWhiteSpace(chosen) ? DefaultInstallDirectory(game) : chosen.Trim();
    }

    /// <summary>The update location in force: the environment variable, then the setting, then the built-in default.</summary>
    public string EffectiveUpdateUrl
    {
        get
        {
            foreach (var variable in new[] { UpdateUrlVariable, LegacyUpdateUrlVariable })
            {
                var fromEnvironment = Environment.GetEnvironmentVariable(variable);
                if (!string.IsNullOrWhiteSpace(fromEnvironment))
                    return fromEnvironment.Trim();
            }
            return string.IsNullOrWhiteSpace(UpdateUrl) ? DefaultUpdateUrl : UpdateUrl.Trim();
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>
    /// Reads the settings. Without a <paramref name="path"/> it is the player's own file, and when that is not there
    /// yet, what the Vaesen Launcher left on this machine is carried over (<see cref="LegacyVaesenLauncher"/>).
    /// </summary>
    public static LauncherSettings Load(string? path = null)
    {
        var own = path is null;
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path), JsonOptions) ?? new();
                if (string.IsNullOrWhiteSpace(settings.Channel))
                    settings.Channel = "live";
                settings.Games ??= [];
                settings.SelectedGame ??= "";
                return settings;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new LauncherSettings();
        }

        if (own && LegacyVaesenLauncher.ImportSettings() is { } imported)
        {
            try
            {
                // Saved at once, so the old launcher's files are read this one time only.
                imported.Save(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            return imported;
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
