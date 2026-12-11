using CommunityToolkit.Mvvm.ComponentModel;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The line over every page when the servers are not well: what the update host says about them, or that they do not
/// answer. Nothing when the player is the one without a connection.
/// </summary>
/// <param name="status">What the update host says; null when it cannot be reached either.</param>
/// <param name="isThere">Whether the servers answer.</param>
public sealed partial class ServerStatusViewModel(Func<CancellationToken, Task<ServerStatus?>> status, Func<CancellationToken, Task<bool>> isThere) : ObservableObject
{
    private int _silences;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    private string _text = "";

    /// <summary>Not planned: shown in red.</summary>
    [ObservableProperty] private bool _isDown;

    public bool IsShown => Text.Length > 0;

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var told = await Task.Run(() => status(ct), ct);
        if (told is null)
            return;
        if (told.State != ServerState.Ok)
        {
            _silences = 0;
            IsDown = told.State == ServerState.Down;
            var message = told.In(Texts.Current.Code);
            if (message.Length == 0)
                message = IsDown ? Texts.T("The servers are not working right now. We are on it.") : Texts.T("The servers are down for maintenance.");
            Text = told.Until is { } until && until > DateTimeOffset.UtcNow
                ? message + " " + Texts.T("Expected back {0}.", until.ToLocalTime().ToString(until.ToLocalTime().Date == DateTime.Today ? "HH:mm" : "d MMMM HH:mm", Texts.Culture))
                : message;
            return;
        }
        // Once can be a hiccup; twice in a row, with the update host answering, is the servers.
        _silences = await Task.Run(() => isThere(ct), ct) ? 0 : _silences + 1;
        IsDown = _silences > 1;
        Text = IsDown ? Texts.T("The servers do not answer right now. You can play again when they are back.") : "";
    }
}
