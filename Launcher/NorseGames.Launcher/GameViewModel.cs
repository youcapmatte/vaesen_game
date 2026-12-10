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
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand), nameof(VerifyCommand), nameof(CheckCommand), nameof(SaveSettingsCommand))]
    private GameState _state = GameState.Checking;

    [ObservableProperty] private string _statusText = "Checking for updates…";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isProgressVisible;
    [ObservableProperty] private bool _isProgressIndeterminate;

    /// <summary>Whether the account may play this game (<see cref="ISubscriptionService"/>).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    private bool _mayPlay;

    /// <summary>The player's yearly subscription, at the top of the page: "Active" or "Payment needed". Empty without one.</summary>
    [ObservableProperty] private string _subscriptionText = "";
    [ObservableProperty] private bool _isSubscriptionActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListStatusText))]
    private string _installedVersionText = "";
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private string _installDirectory = settings.InstallDirectoryFor(game);
    [ObservableProperty] private string _launchArguments = settings.For(game).LaunchArguments;

    public GameDefinition Game => game;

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

    /// <summary>The page shows the game's shop instead of the game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGamePageOpen))]
    private bool _isShopOpen;

    public bool IsGamePageOpen => !IsShopOpen;

    /// <summary>On the game's page, what the shop has for this player ("Vaesen is not in your library yet."), or empty.</summary>
    [ObservableProperty] private string _shopPrompt = "";

    /// <summary>The page has a Shop side: there is something to show, or a reason why there is not.</summary>
    [ObservableProperty] private bool _isShopAvailable;

    /// <summary>Why the shop is empty ("The shop cannot be reached right now."), or empty.</summary>
    [ObservableProperty] private string _shopNotice = "";

    /// <summary>Reads the store again. Set by the launcher, which knows who is signed in.</summary>
    public Func<Task>? ReloadShop { get; set; }

    [RelayCommand]
    private void ShowShop()
    {
        IsShopOpen = IsShopAvailable;
    }

    /// <summary>The shop shows its products but is not selling right now.</summary>
    [ObservableProperty] private bool _isShopClosed;

    [RelayCommand]
    private Task RetryShopAsync() => ReloadShop?.Invoke() ?? Task.CompletedTask;

    /// <summary>The store could not be read: what was shown stays, and a shop with nothing in it says why.</summary>
    public void ShowShopUnavailable(string notice)
    {
        if (HasStoreItems)
            return;
        ShopNotice = notice;
        IsShopAvailable = true;
        ShopPrompt = "";
    }

    [RelayCommand]
    private void ShowGame() => IsShopOpen = false;

    /// <summary>Shows these products in the game's shop.</summary>
    public void ShowStore(IEnumerable<StoreItemViewModel> items, bool closed = false)
    {
        IsShopClosed = closed;
        StoreItems.Clear();
        ShopGames.Clear();
        ShopSubscriptions.Clear();
        ShopAddOns.Clear();
        foreach (var item in items)
        {
            StoreItems.Add(item);
            (item.IsGame ? ShopGames : item.IsSubscription ? ShopSubscriptions : ShopAddOns).Add(item);
        }
        var subscription = ShopSubscriptions.FirstOrDefault();
        IsSubscriptionActive = subscription is { IsSubscriptionActive: true };
        SubscriptionText = IsSubscriptionActive ? "Active" : subscription is { IsPaymentNeeded: true } ? "Payment needed" : "";
        HasStoreItems = StoreItems.Count > 0;
        HasShopAddOns = ShopAddOns.Count > 0;
        ShopAddOnsTitle = ShopAddOns.FirstOrDefault()?.Product.Kind is not { Length: > 0 } kind ? ""
            : (kind.EndsWith('y') ? kind[..^1] + "ies" : kind + "s").ToUpperInvariant();
        HasStoreItemsForSale = StoreItems.Any(item => !item.IsComingSoon);
        ShopNotice = "";
        IsShopAvailable = HasStoreItems;
        if (!HasStoreItems)
            IsShopOpen = false;

        var toAdd = ShopAddOns.Count(item => !item.IsOwned);
        ShopPrompt = HasStoreItems && !HasStoreItemsForSale ? "See what is coming to " + game.Name + "."
            : ShopGames.FirstOrDefault(item => !item.IsOwned) is { } unowned ? unowned.Name + " is not in your library yet."
            : toAdd == 1 ? "1 more mystery to play."
            : toAdd > 1 ? toAdd + " more mysteries to play."
            : "";
    }
    public string Name => game.Name;
    /// <summary>The name as the page's headline sets it.</summary>
    public string Title { get; } = game.Name.ToUpperInvariant();
    public string Tagline => game.Tagline;
    public string SettingsTitle { get; } = game.Name + " options";

    /// <summary>The first letter of the name, for a game without a picture.</summary>
    public string Monogram { get; } = game.Name.Length == 0 ? "" : game.Name[..1].ToUpperInvariant();

    /// <summary>The game's picture in the list: Assets/Games/{id}.png, or none.</summary>
    public Bitmap? Icon { get; } = LoadIcon(game);

    public bool IsWorking => State == GameState.Working;

    public string PrimaryText => State switch
    {
        GameState.NotInstalled => "Install",
        GameState.UpdateAvailable => "Update",
        GameState.Running => "Playing",
        GameState.Failed => "Retry",
        GameState.ComingSoon => "Coming soon",
        _ => "Play",
    };

    /// <summary>The line under the game's name in the list of games.</summary>
    public string ListStatusText => State switch
    {
        GameState.Checking => "Checking…",
        GameState.NotInstalled or GameState.NotConfigured => "Not installed",
        GameState.UpdateAvailable => "Update available",
        GameState.Working => "Updating…",
        GameState.Running => "Playing",
        GameState.ComingSoon => "Coming soon",
        _ => _installed is null ? "Not installed" : InstalledVersionText,
    };

    public bool IsIdle => State is not (GameState.Checking or GameState.Working or GameState.Running);

    private GameInstallation Installation => new(settings.InstallDirectoryFor(game));

    private GameUpdater CreateUpdater() =>
        new(UpdateSource.Create(settings.EffectiveUpdateUrl), game, Installation, settings.Channel, GamePlatform.Current);

    private static Bitmap? LoadIcon(GameDefinition game)
    {
        try
        {
            var uri = new Uri($"avares://{typeof(GameViewModel).Assembly.GetName().Name}/Assets/Games/{game.Id}.png");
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
            Show(GameState.ComingSoon, "Coming soon", $"{game.Name} is not out yet. You will be able to install it here.");
            return;
        }

        State = GameState.Checking;
        StatusText = "Checking for updates…";
        DetailText = "";
        IsProgressVisible = false;

        await RefreshMayPlayAsync();

        _check = null;
        _installed = Installation.LoadManifest();
        InstalledVersionText = _installed is null ? "Not installed" : "Version " + _installed.Version;

        var url = settings.EffectiveUpdateUrl;
        if (url.Length == 0)
        {
            if (_installed is null)
                Show(GameState.NotConfigured, "No update server is set", "Enter the update address under Settings.");
            else
                Show(GameState.Ready, "Ready to play", "No update server is set, so updates are not checked.");
            return;
        }

        try
        {
            var updater = CreateUpdater();
            _check = await Task.Run(() => updater.CheckAsync());
            switch (_check.State)
            {
                case InstallState.NotInstalled:
                    Show(GameState.NotInstalled, $"Version {_check.Remote.Version} is ready to install",
                        $"{ByteSize.Format(_check.DownloadSize)} download");
                    break;
                case InstallState.UpdateAvailable:
                    Show(GameState.UpdateAvailable, $"Update to version {_check.Remote.Version} available",
                        $"{ByteSize.Format(_check.DownloadSize)} download");
                    break;
                default:
                    Show(GameState.Ready, "Ready to play", "The game is up to date.");
                    break;
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException
                                      or BuildNotPublishedException or UriFormatException or System.Text.Json.JsonException)
        {
            var reason = e is BuildNotPublishedException or InvalidDataException
                ? e.Message
                : "The update server could not be reached.";
            if (_installed is null)
                Show(GameState.Failed, "Could not check for updates", reason);
            else
                Show(GameState.Ready, "Ready to play", reason + " You can play the installed version.");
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
    private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SaveSettingsAsync()
    {
        var own = settings.For(game);
        // The default folder is not written down: it stays the default if that ever changes.
        var chosen = InstallDirectory.Trim();
        own.InstallDirectory = chosen.Length == 0 || PathsEqual(chosen, LauncherSettings.DefaultInstallDirectory(game)) ? "" : chosen;
        own.LaunchArguments = LaunchArguments.Trim();
        InstallDirectory = settings.InstallDirectoryFor(game);
        saveSettings();
        IsSettingsOpen = false;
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
        var updater = CreateUpdater();

        _work = new CancellationTokenSource();
        var token = _work.Token;
        var speed = new SpeedMeter();
        var progress = new Progress<UpdateProgress>(p => ShowProgress(p, speed));

        State = GameState.Working;
        StatusText = verifyAll ? "Verifying files…" : "Preparing…";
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
            DetailText = "Paused. What was downloaded is kept.";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            IsProgressVisible = false;
            Show(GameState.Failed, verifyAll ? "Verifying failed" : "The update failed",
                e is HttpRequestException ? "The update server could not be reached. What was downloaded is kept." : e.Message);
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
                StatusText = "Checking files…";
                DetailText = p.BytesTotal == 0 ? "" : $"{ByteSize.Format(p.BytesDone)} of {ByteSize.Format(p.BytesTotal)}";
                break;
            case UpdatePhase.Downloading:
                StatusText = "Downloading…";
                var rate = speed.Sample(p.BytesDone);
                DetailText = p.BytesTotal == 0
                    ? ""
                    : $"{ByteSize.Format(p.BytesDone)} of {ByteSize.Format(p.BytesTotal)}" + (rate > 0 ? $"  ·  {ByteSize.Format(rate)}/s" : "");
                break;
            default:
                StatusText = "Finishing…";
                DetailText = "";
                break;
        }
    }

    private async Task PlayAsync()
    {
        if (_installed is null)
            return;
        Process process;
        try
        {
            process = GameProcess.Start(Installation, _installed, settings.For(game).LaunchArguments);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or InvalidDataException)
        {
            Show(GameState.Failed, "The game could not be started", e.Message);
            return;
        }

        Show(GameState.Running, "The game is running", "");
        using (process)
            await process.WaitForExitAsync();
        await RefreshAsync();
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
