using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vaesen.Launcher.Core;

namespace Vaesen.Launcher;

public enum LauncherState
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
}

public partial class MainViewModel(LauncherSettings settings, ISubscriptionService subscriptions, Action saveSettings) : ObservableObject
{
    private UpdateCheck? _check;
    private GameManifest? _installed;
    private CancellationTokenSource? _work;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryText), nameof(IsWorking))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand), nameof(VerifyCommand), nameof(CheckCommand), nameof(SaveSettingsCommand))]
    private LauncherState _state = LauncherState.Checking;

    [ObservableProperty] private string _statusText = "Checking for updates…";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isProgressVisible;
    [ObservableProperty] private bool _isProgressIndeterminate;

    [ObservableProperty] private string _subscriptionText = "Checking…";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    private bool _isSubscriptionActive;

    [ObservableProperty] private string _installedVersionText = "";
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private string _installDirectory = settings.InstallDirectory;
    [ObservableProperty] private string _updateUrl = settings.UpdateUrl;
    [ObservableProperty] private string _launchArguments = settings.LaunchArguments;

    public string LauncherVersionText { get; } =
        "Launcher " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "");

    public bool IsWorking => State == LauncherState.Working;

    public string PrimaryText => State switch
    {
        LauncherState.NotInstalled => "Install",
        LauncherState.UpdateAvailable => "Update",
        LauncherState.Running => "Playing",
        LauncherState.Failed => "Retry",
        _ => "Play",
    };

    private bool IsIdle => State is not (LauncherState.Checking or LauncherState.Working or LauncherState.Running);

    private GameInstallation Installation => new(settings.InstallDirectory);

    /// <summary>Asks for the subscription and compares what is installed with what is published.</summary>
    public async Task RefreshAsync()
    {
        State = LauncherState.Checking;
        StatusText = "Checking for updates…";
        DetailText = "";
        IsProgressVisible = false;

        await RefreshSubscriptionAsync();

        _check = null;
        _installed = Installation.LoadManifest();
        InstalledVersionText = _installed is null ? "Not installed" : "Version " + _installed.Version;

        var url = settings.EffectiveUpdateUrl;
        if (url.Length == 0)
        {
            if (_installed is null)
                Show(LauncherState.NotConfigured, "No update server is set", "Enter the update address under Settings.");
            else
                Show(LauncherState.Ready, "Ready to play", "No update server is set, so updates are not checked.");
            return;
        }

        try
        {
            var updater = new GameUpdater(UpdateSource.Create(url), Installation, settings.Channel, GamePlatform.Current);
            _check = await Task.Run(() => updater.CheckAsync());
            switch (_check.State)
            {
                case InstallState.NotInstalled:
                    Show(LauncherState.NotInstalled, $"Version {_check.Remote.Version} is ready to install",
                        $"{ByteSize.Format(_check.DownloadSize)} download");
                    break;
                case InstallState.UpdateAvailable:
                    Show(LauncherState.UpdateAvailable, $"Update to version {_check.Remote.Version} available",
                        $"{ByteSize.Format(_check.DownloadSize)} download");
                    break;
                default:
                    Show(LauncherState.Ready, "Ready to play", "The game is up to date.");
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
                Show(LauncherState.Failed, "Could not check for updates", reason);
            else
                Show(LauncherState.Ready, "Ready to play", reason + " You can play the installed version.");
        }
    }

    private async Task RefreshSubscriptionAsync()
    {
        SubscriptionStatus status;
        try
        {
            status = await subscriptions.GetStatusAsync();
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            status = new SubscriptionStatus(SubscriptionState.Unknown);
        }
        IsSubscriptionActive = status.CanPlay;
        SubscriptionText = status.State switch
        {
            SubscriptionState.Active => "Active",
            SubscriptionState.Inactive => "Inactive",
            _ => "Unknown",
        };
    }

    private void Show(LauncherState state, string status, string detail)
    {
        State = state;
        StatusText = status;
        DetailText = detail;
    }

    private bool CanRunPrimary() => State switch
    {
        LauncherState.NotInstalled or LauncherState.UpdateAvailable or LauncherState.Failed => true,
        LauncherState.Ready => IsSubscriptionActive,
        _ => false,
    };

    /// <summary>The big button: Install, Update, Play or Retry, depending on the state.</summary>
    [RelayCommand(CanExecute = nameof(CanRunPrimary))]
    private Task PrimaryAsync() => State switch
    {
        LauncherState.NotInstalled or LauncherState.UpdateAvailable => UpdateAsync(verifyAll: false),
        LauncherState.Ready => PlayAsync(),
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
        settings.InstallDirectory = string.IsNullOrWhiteSpace(InstallDirectory)
            ? LauncherSettings.DefaultInstallDirectory
            : InstallDirectory.Trim();
        settings.UpdateUrl = UpdateUrl.Trim();
        settings.LaunchArguments = LaunchArguments.Trim();
        InstallDirectory = settings.InstallDirectory;
        saveSettings();
        IsSettingsOpen = false;
        await RefreshAsync();
    }

    private async Task UpdateAsync(bool verifyAll)
    {
        if (_check is null)
            return;
        var remote = _check.Remote;
        var updater = new GameUpdater(UpdateSource.Create(settings.EffectiveUpdateUrl), Installation, settings.Channel, GamePlatform.Current);

        _work = new CancellationTokenSource();
        var token = _work.Token;
        var speed = new SpeedMeter();
        var progress = new Progress<UpdateProgress>(p => ShowProgress(p, speed));

        State = LauncherState.Working;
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
            Show(LauncherState.Failed, verifyAll ? "Verifying failed" : "The update failed",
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
        if (State != LauncherState.Working)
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
            process = GameProcess.Start(Installation, _installed, settings.LaunchArguments);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or InvalidDataException)
        {
            Show(LauncherState.Failed, "The game could not be started", e.Message);
            return;
        }

        Show(LauncherState.Running, "The game is running", "");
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
