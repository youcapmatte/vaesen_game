using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public enum GameState
{
    Checking,
    /// <summary>No update host is set and nothing is installed.</summary>
    NotConfigured,
    NotInstalled,
    UpdateAvailable,
    Ready,
    /// <summary>Installing, updating or verifying.</summary>
    Working,
    /// <summary>The game is running.</summary>
    Running,
    Failed,
    /// <summary>The game is announced but not out: there is nothing to install.</summary>
    ComingSoon,
}

/// <summary>One game in the launcher: its page, and its entry in the list of games.</summary>
public partial class GameViewModel(
    GameDefinition game,
    LauncherSettings settings,
    ISubscriptionService subscriptions,
    Action saveSettings) : ObservableObject
{
    private UpdateCheck? _check;
    private GameManifest? _installed;
    private CancellationTokenSource? _work;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(IsWorking), nameof(ListStatusText))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand), nameof(VerifyCommand), nameof(CheckCommand), nameof(SaveSettingsCommand), nameof(AskUninstallCommand),
        nameof(UninstallCommand), nameof(CreateShortcutCommand))]
    private GameState _state = GameState.Checking;

    [ObservableProperty] private string _statusText = Texts.T("Checking for updates…");
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isProgressVisible;
    [ObservableProperty] private bool _isProgressIndeterminate;

    /// <summary>Whether the account may play this game (<see cref="ISubscriptionService"/>).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    private bool _mayPlay;

    /// <summary>The player's yearly subscription, at the top of the page: Texts.T("Active") or Texts.T("Payment needed"). Empty without one.</summary>
    [ObservableProperty] private string _subscriptionText = "";
    [ObservableProperty] private bool _isSubscriptionActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListStatusText))]
    private string _installedVersionText = "";
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private string _installDirectory = settings.InstallDirectoryFor(game);
    [ObservableProperty] private string _launchArguments = settings.For(game).LaunchArguments;
    [ObservableProperty] private bool _testVersion = settings.For(game).TestVersion;
    [ObservableProperty] private bool _downloadAhead = settings.For(game).DownloadAhead;
    /// <summary>There is a test version to choose.</summary>
    [ObservableProperty] private bool _hasTestVersion = settings.For(game).TestVersion;

    /// <summary>"Played for 12 hours, last yesterday", or empty.</summary>
    [ObservableProperty] private string _playedText = DescribePlayed(settings.For(game));
    /// <summary>About the version that is coming, or empty.</summary>
    [ObservableProperty] private string _aheadText = "";
    /// <summary>What came of something in the options.</summary>
    [ObservableProperty] private string _optionsMessage = "";
    /// <summary>The player is asked whether they mean it.</summary>
    [ObservableProperty] private bool _isUninstallAsked;

    /// <summary>How often the time played is kept while the game runs, for a launcher that does not live to see it end.</summary>
    public TimeSpan PlayedSaveInterval { get; init; } = TimeSpan.FromMinutes(5);

    public GameDefinition Game => game;

    /// <summary>What is new in the game. Set by the launcher.</summary>
    public NewsViewModel? News { get; init; }

    /// <summary>Where shortcuts go. Set by the launcher.</summary>
    public IDesktop Desktop { get; init; } = new NoDesktop();

    /// <summary>What the store sells for this game, as it stands for the signed-in player. Empty when nobody is signed in.</summary>
    public System.Collections.ObjectModel.ObservableCollection<StoreItemViewModel> StoreItems { get; } = [];

    /// <summary>The shop's shelves: the game itself, the yearly subscription to it, and what is added to it (mysteries).</summary>
    public System.Collections.ObjectModel.ObservableCollection<StoreItemViewModel> ShopGames { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<StoreItemViewModel> ShopSubscriptions { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<StoreItemViewModel> ShopAddOns { get; } = [];

    [ObservableProperty] private bool _hasStoreItems;
    [ObservableProperty] private bool _hasShopAddOns;

    /// <summary>Over the add-ons: what this game calls them ("MYSTERIES", "ADVENTURES").</summary>
    [ObservableProperty] private string _shopAddOnsTitle = "";

    /// <summary>The shop has something that can be bought, so it says how paying works.</summary>
    [ObservableProperty] private bool _hasStoreItemsForSale;

    public bool IsOut => !game.ComingSoon;

    /// <summary>On the game's page, what the shop has for this player ("Vaesen is not in your library yet."), or empty.</summary>
    [ObservableProperty] private string _shopPrompt = "";

    /// <summary>Opens the launcher's shop at this game's products. Set by the launcher.</summary>
    public Action<string?>? OpenShop { get; init; }

    [RelayCommand]
    private void ShowShop() => OpenShop?.Invoke(game.Id);

    /// <summary>Puts these products on the game's shelves in the shop (<see cref="ShopViewModel"/>).</summary>
    public void ShowStore(IEnumerable<StoreItemViewModel> items)
    {
        StoreItems.Clear();
        foreach (var item in items)
            StoreItems.Add(item);
        ArrangeShelves(_ => true);
        var subscription = ShopSubscriptions.FirstOrDefault();
        IsSubscriptionActive = subscription is { IsSubscriptionActive: true };
        SubscriptionText = IsSubscriptionActive ? Texts.T("Active") : subscription is { IsPaymentNeeded: true } ? Texts.T("Payment needed") : "";
        HasStoreItems = StoreItems.Count > 0;
        ShopAddOnsTitle = ShopAddOns.FirstOrDefault()?.Product.Kind is not { Length: > 0 } kind ? ""
            : Texts.Capitals(Texts.T(Plural(kind)));
        HasStoreItemsForSale = StoreItems.Any(item => !item.IsComingSoon);

        var toAdd = ShopAddOns.Count(item => !item.IsOwned);
        ShopPrompt = HasStoreItems && !HasStoreItemsForSale ? Texts.T("See what is coming to {0}.", game.Name)
            : ShopGames.FirstOrDefault(item => !item.IsOwned) is { } unowned ? Texts.T("{0} is not in your library yet.", unowned.Name)
            : toAdd == 1 ? Texts.T("1 more mystery to play.")
            : toAdd > 1 ? Texts.T("{0} more mysteries to play.", toAdd)
            : "";
    }

    /// <summary>Leaves only some products on the shelves: what the player searches the shop for.</summary>
    internal void ArrangeShelves(Func<StoreItemViewModel, bool> shown)
    {
        var items = StoreItems.Where(shown).ToList();
        FriendsViewModel.Update(ShopGames, items.Where(item => item.IsGame).ToList());
        FriendsViewModel.Update(ShopSubscriptions, items.Where(item => item.IsSubscription).ToList());
        FriendsViewModel.Update(ShopAddOns, items.Where(item => item is { IsGame: false, IsSubscription: false }).ToList());
        HasShopAddOns = ShopAddOns.Count > 0;
    }

    public string Name => game.Name;
    /// <summary>The name as the page's headline sets it.</summary>
    public string Title { get; } = game.Name.ToUpperInvariant();
    public string Tagline => Texts.T(game.Tagline);
    public string SettingsTitle { get; } = Texts.T("{0} options", game.Name);

    /// <summary>"0.9.0", or empty when the game is not installed.</summary>
    public string InstalledVersion => _installed?.Version ?? "";

    /// <summary>The first letter of the name, for a game without a picture.</summary>
    public string Monogram { get; } = game.Name.Length == 0 ? "" : game.Name[..1].ToUpperInvariant();

    /// <summary>The game's picture in the list: Assets/Games/{id}.png, or none.</summary>
    public Bitmap? Icon { get; } = LoadIcon(game, ".png");

    /// <summary>The game's logo on its page, in place of the name: Assets/Games/{id}-logo.png, or none.</summary>
    public Bitmap? Logo { get; } = LoadIcon(game, "-logo.png");

    public bool HasLogo => Logo is not null;

    /// <summary>The picture behind the game's page: Assets/Games/{id}-background.jpg, or none.</summary>
    public Bitmap? Background { get; } = LoadIcon(game, "-background.jpg");

    public bool IsWorking => State == GameState.Working;

    public string PrimaryText => State switch
    {
        GameState.NotInstalled => Texts.T("Install"),
        GameState.UpdateAvailable => Texts.T("Update"),
        GameState.Running => Texts.T("Playing"),
        GameState.Failed => Texts.T("Retry"),
        GameState.ComingSoon => Texts.T("Coming soon"),
        _ => Texts.T("Play"),
    };

    /// <summary>The line under the game's name in the list of games.</summary>
    public string ListStatusText => State switch
    {
        GameState.Checking => Texts.T("Checking…"),
        GameState.NotInstalled or GameState.NotConfigured => Texts.T("Not installed"),
        GameState.UpdateAvailable => Texts.T("Update available"),
        GameState.Working => Texts.T("Updating…"),
        GameState.Running => Texts.T("Playing"),
        GameState.ComingSoon => Texts.T("Coming soon"),
        _ => _installed is null ? Texts.T("Not installed") : InstalledVersionText,
    };

    public bool IsIdle => State is not (GameState.Checking or GameState.Working or GameState.Running);

    private GameInstallation Installation => new(settings.InstallDirectoryFor(game));

    private GameUpdater CreateUpdater() =>
        new(UpdateSource.Create(settings.EffectiveUpdateUrl), game, Installation, settings.ChannelFor(game), GamePlatform.Current);

    private static Bitmap? LoadIcon(GameDefinition game, string suffix)
    {
        try
        {
            var uri = new Uri($"avares://{typeof(GameViewModel).Assembly.GetName().Name}/Assets/Games/{game.Id}{suffix}");
            return AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Refreshes unless the game is being installed, updated or played.</summary>
    public Task RefreshIfIdleAsync() => IsIdle ? RefreshAsync() : Task.CompletedTask;

    /// <summary>Asks whether the account may play and compares what is installed with what is published.</summary>
    public async Task RefreshAsync()
    {
        if (game.ComingSoon)
        {
            Show(GameState.ComingSoon, Texts.T("Coming soon"), Texts.T("{0} is not out yet. You will be able to install it here.", game.Name));
            return;
        }

        State = GameState.Checking;
        StatusText = Texts.T("Checking for updates…");
        DetailText = "";
        IsProgressVisible = false;
        RefreshPlayed();

        await RefreshMayPlayAsync();

        _check = null;
        _installed = Installation.LoadManifest();
        InstalledVersionText = _installed is null ? Texts.T("Not installed") : Texts.T("Version {0}", _installed.Version);

        var url = settings.EffectiveUpdateUrl;
        if (url.Length == 0)
        {
            if (_installed is null)
                Show(GameState.NotConfigured, Texts.T("No update server is set"), Texts.T("Enter the update address under Settings."));
            else
                Show(GameState.Ready, Texts.T("Ready to play"), Texts.T("No update server is set, so updates are not checked."));
            return;
        }

        try
        {
            var updater = CreateUpdater();
            _check = await Task.Run(() => updater.CheckAsync());
            switch (_check.State)
            {
                case InstallState.NotInstalled:
                    Show(GameState.NotInstalled, Texts.T("Version {0} is ready to install", _check.Remote.Version),
                        Texts.T("{0} download", ByteSize.Format(_check.DownloadSize)));
                    break;
                case InstallState.UpdateAvailable:
                    Show(GameState.UpdateAvailable, Texts.T("Update to version {0} available", _check.Remote.Version),
                        Texts.T("{0} download", ByteSize.Format(_check.DownloadSize)));
                    break;
                default:
                    Show(GameState.Ready, Texts.T("Ready to play"), Texts.T("The game is up to date."));
                    _ = FetchAheadAsync();
                    break;
            }
        }
        catch (BuildNotPublishedException) when (settings.For(game).TestVersion)
        {
            // There is no test version any more: back to what everyone plays.
            settings.For(game).TestVersion = TestVersion = HasTestVersion = false;
            TrySaveSettings();
            await RefreshAsync();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
                                      or BuildNotPublishedException or UriFormatException or System.Text.Json.JsonException)
        {
            var reason = e is BuildNotPublishedException or InvalidDataException
                ? e.Message
                : Texts.T("The update server could not be reached.");
            if (_installed is null)
                Show(GameState.Failed, Texts.T("Could not check for updates"), reason);
            else
                Show(GameState.Ready, Texts.T("Ready to play"), Texts.T("{0} You can play the installed version.", reason));
        }
    }

    private async Task RefreshMayPlayAsync()
    {
        SubscriptionStatus status;
        try
        {
            status = await subscriptions.GetStatusAsync(game);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            status = new SubscriptionStatus(SubscriptionState.Unknown);
        }
        MayPlay = status.CanPlay;
    }

    private void Show(GameState state, string status, string detail)
    {
        State = state;
        StatusText = status;
        DetailText = detail;
    }

    private bool CanRunPrimary() => State switch
    {
        GameState.NotInstalled or GameState.UpdateAvailable or GameState.Failed => true,
        GameState.Ready => MayPlay,
        _ => false,
    };

    /// <summary>The big button: Install, Update, Play or Retry, depending on the state.</summary>
    [RelayCommand(CanExecute = nameof(CanRunPrimary))]
    private Task PrimaryAsync() => State switch
    {
        GameState.NotInstalled or GameState.UpdateAvailable => UpdateAsync(verifyAll: false),
        GameState.Ready => PlayAsync(),
        _ => RefreshAsync(),
    };

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task CheckAsync() => RefreshAsync();

    /// <summary>Re-hashes every installed file and downloads the ones that are damaged or missing.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task VerifyAsync()
    {
        IsSettingsOpen = false;
        if (_check is null)
            await RefreshAsync();
        if (_check is not null)
            await UpdateAsync(verifyAll: true);
    }

    [RelayCommand]
    private void Cancel() => _work?.Cancel();

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        IsUninstallAsked = false;
        OptionsMessage = "";
        if (!IsSettingsOpen)
            return;
        InstallDirectory = settings.InstallDirectoryFor(game);
        LaunchArguments = settings.For(game).LaunchArguments;
        TestVersion = settings.For(game).TestVersion;
        DownloadAhead = settings.For(game).DownloadAhead;
        _ = LookForTestVersionAsync();
    }

    /// <summary>The choice of a test version is only there while there is one.</summary>
    private async Task LookForTestVersionAsync()
    {
        if (settings.For(game).TestVersion || game.ComingSoon)
            return;
        try
        {
            var source = UpdateSource.Create(settings.EffectiveUpdateUrl);
            await Task.Run(() => source.GetManifestAsync(game, LauncherSettings.TestChannel, GamePlatform.Current, CancellationToken.None));
            HasTestVersion = true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or BuildNotPublishedException
                                      or UriFormatException or System.Text.Json.JsonException)
        {
            HasTestVersion = false;
        }
    }

    private bool CanUninstall() => IsIdle && _installed is not null;

    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private void AskUninstall() => IsUninstallAsked = true;

    [RelayCommand]
    private void KeepInstalled() => IsUninstallAsked = false;

    /// <summary>Takes the game off this computer. The account, its characters and what is bought are not touched by that.</summary>
    [RelayCommand(CanExecute = nameof(CanUninstall))]
    private async Task UninstallAsync()
    {
        IsUninstallAsked = false;
        await StopFetchingAheadAsync();
        State = GameState.Working;
        StatusText = Texts.T("Uninstalling…");
        DetailText = "";
        IsSettingsOpen = false;
        IsProgressIndeterminate = IsProgressVisible = true;
        string? problem = null;
        try
        {
            var installation = Installation;
            await Task.Run(installation.Uninstall);
            Desktop.RemoveShortcut(game);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
                                      or System.Runtime.InteropServices.COMException)
        {
            LauncherLog.Write($"Uninstalling {game.Id} failed", e);
            problem = e.Message;
        }
        await RefreshAsync();
        if (problem is not null)
            DetailText = Texts.T("Not everything could be removed: {0}", problem);
    }

    private bool CanCreateShortcut() => Desktop.CanMakeShortcuts && _installed is not null;

    [RelayCommand(CanExecute = nameof(CanCreateShortcut))]
    private void CreateShortcut()
    {
        if (_installed is null)
            return;
        try
        {
            Desktop.CreateShortcut(game, Installation.Resolve(_installed.Executable));
            OptionsMessage = Texts.T("{0} is on your desktop now.", game.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Runtime.InteropServices.COMException)
        {
            LauncherLog.Write("A shortcut could not be made", e);
            OptionsMessage = Texts.T("The shortcut could not be made.");
        }
    }

    private CancellationTokenSource? _ahead;
    private Task _fetchingAhead = Task.CompletedTask;

    /// <summary>Downloads a version that comes out later, while the game can still be played as it is.</summary>
    private Task FetchAheadAsync()
    {
        if (!_fetchingAhead.IsCompleted)
            return _fetchingAhead;
        return _fetchingAhead = FetchAsync();

        async Task FetchAsync()
        {
            AheadText = "";
            using var work = _ahead = new CancellationTokenSource();
            var token = work.Token;
            try
            {
                var updater = CreateUpdater();
                if (await Task.Run(() => updater.FindUpcomingAsync(token), token) is not { } upcoming)
                    return;
                var comesOut = upcoming.ReleaseAt.ToLocalTime().ToString("d MMMM HH:mm", Texts.Culture);
                if (!settings.For(game).DownloadAhead)
                {
                    AheadText = Texts.T("Version {0} comes out {1}.", upcoming.Version, comesOut);
                    return;
                }
                var progress = new Progress<UpdateProgress>(p =>
                {
                    if (!token.IsCancellationRequested && p.BytesTotal > 0 && p.BytesDone < p.BytesTotal)
                        AheadText = Texts.T("Version {0} comes out {1}. Downloading it already: {2} of {3}", upcoming.Version, comesOut,
                            ByteSize.Format(p.BytesDone), ByteSize.Format(p.BytesTotal));
                });
                await Task.Run(() => updater.FetchAheadAsync(upcoming, progress, token), token);
                // After the last report of the progress.
                await Task.Delay(50, token);
                AheadText = Texts.T("Version {0} comes out {1} and is downloaded already.", upcoming.Version, comesOut);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                          or System.Text.Json.JsonException or UriFormatException)
            {
                // It comes with the update instead, or at the next look.
                LauncherLog.Write($"Downloading the next {game.Id} ahead stopped", e);
                AheadText = "";
            }
            finally
            {
                _ahead = null;
            }
        }
    }

    private async Task StopFetchingAheadAsync()
    {
        _ahead?.Cancel();
        await _fetchingAhead;
        AheadText = "";
    }

    private void TrySaveSettings()
    {
        try
        {
            saveSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LauncherLog.Write("The settings could not be saved", e);
        }
    }

    private static string DescribePlayed(GameSettings own)
    {
        if (own.LastPlayed is not { } last)
            return "";
        var time = TimeSpan.FromSeconds(own.PlayedSeconds);
        var played = time < TimeSpan.FromMinutes(1) ? Texts.T("less than a minute")
            : time < TimeSpan.FromHours(1) ? (time.Minutes == 1 ? Texts.T("1 minute") : Texts.T("{0} minutes", time.Minutes))
            : time < TimeSpan.FromHours(2) ? Texts.T("1 hour")
            : Texts.T("{0} hours", (int)time.TotalHours);
        return Texts.T("Played for {0}, last {1}", played, FriendViewModel.Ago(DateTimeOffset.UtcNow - last));
    }

    private static string Plural(string kind) => kind.EndsWith('y') ? kind[..^1] + "ies" : kind + "s";

    /// <summary>The words about when it was last played are about now.</summary>
    internal void RefreshPlayed() => PlayedText = DescribePlayed(settings.For(game));

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveSettingsAsync()
    {
        var own = settings.For(game);
        // The default folder is not written down: it stays the default if that ever changes.
        var chosen = InstallDirectory.Trim();
        own.InstallDirectory = chosen.Length == 0 || PathsEqual(chosen, LauncherSettings.DefaultInstallDirectory(game)) ? "" : chosen;
        own.LaunchArguments = LaunchArguments.Trim();
        own.TestVersion = TestVersion;
        own.DownloadAhead = DownloadAhead;
        InstallDirectory = settings.InstallDirectoryFor(game);
        saveSettings();
        IsSettingsOpen = false;
        await StopFetchingAheadAsync();
        await RefreshAsync();
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    private async Task UpdateAsync(bool verifyAll)
    {
        if (_check is null)
            return;
        var remote = _check.Remote;
        await StopFetchingAheadAsync();
        var updater = CreateUpdater();

        _work = new CancellationTokenSource();
        var token = _work.Token;
        var speed = new SpeedMeter();
        var progress = new Progress<UpdateProgress>(p => ShowProgress(p, speed));

        State = GameState.Working;
        StatusText = verifyAll ? Texts.T("Verifying files…") : Texts.T("Preparing…");
        DetailText = "";
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        IsProgressVisible = true;
        try
        {
            await Task.Run(() => updater.UpdateAsync(remote, verifyAll, progress, token), token);
            await RefreshAsync();
        }
        catch (OperationCanceledException)
        {
            await RefreshAsync();
            DetailText = Texts.T("Paused. What was downloaded is kept.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            IsProgressVisible = false;
            Show(GameState.Failed, verifyAll ? Texts.T("Verifying failed") : Texts.T("The update failed"),
                e is HttpRequestException ? Texts.T("The update server could not be reached. What was downloaded is kept.") : e.Message);
        }
        finally
        {
            _work.Dispose();
            _work = null;
        }
    }

    private void ShowProgress(UpdateProgress p, SpeedMeter speed)
    {
        if (State != GameState.Working)
            return; // a late report after the work ended
        IsProgressIndeterminate = p.Phase == UpdatePhase.Finishing || p.BytesTotal == 0;
        ProgressPercent = p.BytesTotal == 0 ? 0 : 100.0 * p.BytesDone / p.BytesTotal;
        switch (p.Phase)
        {
            case UpdatePhase.Checking:
                StatusText = Texts.T("Checking files…");
                DetailText = p.BytesTotal == 0 ? "" : Texts.T("{0} of {1}", ByteSize.Format(p.BytesDone), ByteSize.Format(p.BytesTotal));
                break;
            case UpdatePhase.Downloading:
                StatusText = Texts.T("Downloading…");
                var rate = speed.Sample(p.BytesDone);
                DetailText = p.BytesTotal == 0
                    ? ""
                    : Texts.T("{0} of {1}", ByteSize.Format(p.BytesDone), ByteSize.Format(p.BytesTotal)) + (rate > 0 ? $"  ·  {ByteSize.Format(rate)}/s" : "");
                break;
            default:
                StatusText = Texts.T("Finishing…");
                DetailText = "";
                break;
        }
    }

    /// <summary>Starts the game at a friend's side. Gives why that cannot be done, or null.</summary>
    public async Task<string?> JoinAsync(string friendAccountId)
    {
        // It becomes part of a command line.
        if (friendAccountId.Length is 0 or > 100 || friendAccountId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            return Texts.T("That could not be done right now.");
        if (State == GameState.Checking)
            await RefreshAsync();
        switch (State)
        {
            case GameState.Ready when MayPlay:
                _ = PlayAsync(friendAccountId);
                return State == GameState.Failed ? DetailText : null;
            case GameState.Running:
                return Texts.T("Close {0} first. It then starts where your friend is.", game.Name);
            case GameState.Working or GameState.UpdateAvailable:
                return Texts.T("Update {0} first, then join your friend.", game.Name);
            default:
                return Texts.T("Install {0} first, then join your friend.", game.Name);
        }
    }

    private async Task PlayAsync(string? joinFriend = null)
    {
        if (_installed is null)
            return;
        // The game gets the whole line to itself.
        await StopFetchingAheadAsync();
        Process process;
        try
        {
            process = GameProcess.Start(Installation, _installed, (settings.For(game).LaunchArguments + (joinFriend is null ? "" : " -JoinFriend=" + joinFriend)).Trim());
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or InvalidDataException)
        {
            LauncherLog.Write($"{game.Id} {_installed.Version} could not be started", e);
            Show(GameState.Failed, Texts.T("The game could not be started"), e.Message);
            return;
        }

        Show(GameState.Running, Texts.T("The game is running"), "");
        LauncherLog.Write($"{game.Id} {_installed.Version} started");
        using (process)
        {
            var ended = process.WaitForExitAsync();
            var clock = Stopwatch.StartNew();
            while (!ended.IsCompleted)
            {
                await Task.WhenAny(ended, Task.Delay(PlayedSaveInterval));
                var own = settings.For(game);
                // A computer that slept through it did not play: no more than the interval and a bit is counted at once.
                own.PlayedSeconds += (long)Math.Round(Math.Min(clock.Elapsed.TotalSeconds, PlayedSaveInterval.TotalSeconds * 1.2));
                own.LastPlayed = DateTimeOffset.UtcNow;
                clock.Restart();
                TrySaveSettings();
            }
            LauncherLog.Write($"{game.Id} ended with code {ExitCode(process)}");
        }
        RefreshPlayed();
        await RefreshAsync();
    }

    private static string ExitCode(Process process)
    {
        try
        {
            return process.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException)
        {
            return "unknown";
        }
    }

    /// <summary>Download speed, smoothed over the last few seconds.</summary>
    private sealed class SpeedMeter
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastBytes = -1;
        private double _lastSeconds;
        private double _rate;

        public long Sample(long bytes)
        {
            var now = _clock.Elapsed.TotalSeconds;
            if (_lastBytes < 0)
            {
                _lastBytes = bytes;
                _lastSeconds = now;
                return 0;
            }
            var elapsed = now - _lastSeconds;
            if (elapsed >= 0.5)
            {
                var current = Math.Max(0, bytes - _lastBytes) / elapsed;
                _rate = _rate == 0 ? current : _rate * 0.7 + current * 0.3;
                _lastBytes = bytes;
                _lastSeconds = now;
            }
            return (long)_rate;
        }
    }
}
