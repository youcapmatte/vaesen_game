using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The launcher itself: the list of games, which one is shown, the launcher's own settings and its own updates.
/// What happens to a game is in its <see cref="GameViewModel"/>.
/// </summary>
/// <param name="createLauncherUpdater">Gives the updater for the launcher itself, or null when it cannot update (a development build).</param>
/// <param name="installAndRestart">Puts the downloaded launcher in place, starts it and closes this one.</param>
/// <param name="games">The games to list when the launcher opens: the catalog as it was last read.</param>
/// <param name="fetchGames">Reads the catalog from the update host; null from it means the host has none.</param>
public partial class MainViewModel : ObservableObject
{
    private readonly LauncherSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<LauncherUpdater?>? _createLauncherUpdater;
    private readonly Action<LauncherUpdater>? _installAndRestart;
    private readonly ISubscriptionService _subscriptions;
    private readonly Func<CancellationToken, Task<IReadOnlyList<GameDefinition>?>>? _fetchGames;

    public MainViewModel(
        LauncherSettings settings,
        ISubscriptionService subscriptions,
        Action saveSettings,
        Func<LauncherUpdater?>? createLauncherUpdater = null,
        Action<LauncherUpdater>? installAndRestart = null,
        IReadOnlyList<GameDefinition>? games = null,
        Func<CancellationToken, Task<IReadOnlyList<GameDefinition>?>>? fetchGames = null)
    {
        _subscriptions = subscriptions;
        _fetchGames = fetchGames;
        _settings = settings;
        _saveSettings = saveSettings;
        _createLauncherUpdater = createLauncherUpdater;
        _installAndRestart = installAndRestart;
        _updateUrl = settings.UpdateUrl;

        Games = [.. (games ?? LegacyVaesenLauncher.Catalog.GamesFor(GamePlatform.Current)).Select(game => new GameViewModel(game, settings, subscriptions, saveSettings))];
        if (Games.Count == 0)
            throw new ArgumentException("The launcher needs at least one game.", nameof(games));
        _selectedGame = Games.FirstOrDefault(game => game.Game.Id == settings.SelectedGame) ?? Games[0];
    }

    public ObservableCollection<GameViewModel> Games { get; }

    /// <summary>The game whose page is shown. Never null: the list does not let go of its selection.</summary>
    [ObservableProperty] private GameViewModel _selectedGame;

    /// <summary>The launcher is replacing itself with a newer one; nothing else happens meanwhile.</summary>
    [ObservableProperty] private bool _isUpdatingLauncher;
    [ObservableProperty] private string _launcherStatusText = "";
    [ObservableProperty] private string _launcherDetailText = "";
    [ObservableProperty] private double _launcherProgressPercent;
    [ObservableProperty] private bool _isLauncherProgressIndeterminate;

    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private string _updateUrl;

    /// <summary>The running launcher's version, as major.minor.patch.</summary>
    public static Version LauncherVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    public string LauncherVersionText { get; } = "Launcher " + LauncherVersion;

    partial void OnSelectedGameChanged(GameViewModel? oldValue, GameViewModel newValue)
    {
        // The list clears its selection for a moment when it is rebuilt; the page keeps the game it had.
        if (newValue is null)
        {
            SelectedGame = oldValue ?? Games[0];
            return;
        }
        if (_settings.SelectedGame == newValue.Game.Id)
            return;
        _settings.SelectedGame = newValue.Game.Id;
        try
        {
            _saveSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Which game was open last is not worth an error.
        }
    }

    /// <summary>What the launcher does when it opens: updates itself if a newer launcher is out, then looks at the games.</summary>
    public async Task StartAsync()
    {
        if (await UpdateLauncherAsync())
            return;
        // The games it already knows first: the player sees those at once, and a game is only replaced when idle.
        await RefreshAsync();
        var added = await UpdateGamesAsync();
        await Task.WhenAll(added.Select(game => game.RefreshAsync()));
    }

    /// <summary>
    /// Reads the catalog and makes the list match it: new games come in, games that are gone leave, and a game whose
    /// entry changed is shown anew. A game that is busy (downloading, running) is left as it is until the launcher
    /// opens next. Gives the games that are new in the list. When the catalog cannot be read the list stays.
    /// </summary>
    public async Task<IReadOnlyList<GameViewModel>> UpdateGamesAsync()
    {
        if (_fetchGames is null)
            return [];
        IReadOnlyList<GameDefinition>? wanted;
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            wanted = await Task.Run(() => _fetchGames(token), token);
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or UriFormatException)
        {
            return [];
        }
        // A catalog without games would leave nothing to show: more likely a mistake on the host than the truth.
        if (wanted is null || wanted.Count == 0)
            return [];

        var added = new List<GameViewModel>();
        var selectedId = SelectedGame.Game.Id;
        var result = new List<GameViewModel>();
        foreach (var definition in wanted)
        {
            var existing = Games.FirstOrDefault(game => game.Game.Id == definition.Id);
            // Where a game stands in the list is the list's business: its page stays as it is.
            if (existing is not null && ((existing.Game with { SortOrder = definition.SortOrder }).Equals(definition) || !existing.IsIdle))
            {
                result.Add(existing);
                continue;
            }
            var created = new GameViewModel(definition, _settings, _subscriptions, _saveSettings);
            result.Add(created);
            added.Add(created);
        }
        // Busy games that left the catalog stay until they are done.
        result.AddRange(Games.Where(game => !game.IsIdle && result.All(kept => kept.Game.Id != game.Game.Id)));
        if (result.SequenceEqual(Games))
            return [];

        // The selection moves to the list as it will be before the old entries go.
        foreach (var game in result.Where(game => !Games.Contains(game)))
            Games.Add(game);
        SelectedGame = result.FirstOrDefault(game => game.Game.Id == selectedId) ?? result[0];
        foreach (var game in Games.Where(game => !result.Contains(game)).ToList())
            Games.Remove(game);
        for (var index = 0; index < result.Count; index++)
        {
            var at = Games.IndexOf(result[index]);
            if (at != index)
                Games.Move(at, index);
        }
        return added;
    }

    /// <summary>Looks at every game again.</summary>
    public Task RefreshAsync() => Task.WhenAll(Games.Select(game => game.RefreshAsync()));

    /// <summary>Replaces the launcher with a newer one and restarts it. False when there was nothing to do or it did not work.</summary>
    private async Task<bool> UpdateLauncherAsync()
    {
        if (_createLauncherUpdater is null || _installAndRestart is null)
            return false;
        using var work = new CancellationTokenSource();
        var token = work.Token;
        try
        {
            var updater = _createLauncherUpdater();
            if (updater is null)
                return false;
            updater.CleanUp();
            var update = await Task.Run(() => updater.CheckAsync(token), token);
            if (update is null)
                return false;

            LauncherStatusText = $"Updating the launcher to {update.Version}…";
            LauncherDetailText = "";
            LauncherProgressPercent = 0;
            IsLauncherProgressIndeterminate = false;
            IsUpdatingLauncher = true;
            var progress = new Progress<UpdateProgress>(p =>
            {
                LauncherProgressPercent = p.BytesTotal == 0 ? 0 : 100.0 * p.BytesDone / p.BytesTotal;
                LauncherDetailText = $"{ByteSize.Format(p.BytesDone)} of {ByteSize.Format(p.BytesTotal)}";
            });
            await Task.Run(() => updater.DownloadAsync(update, progress, token), token);

            LauncherStatusText = "Restarting the launcher…";
            LauncherDetailText = "";
            IsLauncherProgressIndeterminate = true;
            _installAndRestart(updater);
            return true;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or UriFormatException or InvalidOperationException
                                      or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            // The launcher that is running still works: carry on with it and try again next time it opens.
            IsUpdatingLauncher = false;
            return false;
        }
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        UpdateUrl = _settings.UpdateUrl;
        IsSettingsOpen = !IsSettingsOpen;
    }

    /// <summary>Saves the launcher's own settings. Games that are busy keep going with the server they started on.</summary>
    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        _settings.UpdateUrl = UpdateUrl.Trim();
        _saveSettings();
        IsSettingsOpen = false;
        await Task.WhenAll(Games.Select(game => game.RefreshIfIdleAsync()));
    }
}
