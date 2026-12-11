using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The bell and the list behind it: what happened to the player, kept by the API until they clear it. What is new
/// also shows as a line in the window (<see cref="Notice"/>), and on the desktop when the launcher is not in front.
/// </summary>
/// <param name="read">Tells the API that the player has looked.</param>
/// <param name="clear">Empties the list at the API.</param>
public partial class NotificationsViewModel(Func<Task> read, Func<Task> clear) : ObservableObject
{
    /// <summary>Told in this session, so the same one is not told at every turn.</summary>
    private readonly HashSet<string> _told = [];
    /// <summary>Were new when the list was opened: they stay marked until it closes.</summary>
    private readonly HashSet<string> _marked = [];
    private IReadOnlyList<FriendNotification> _latest = [];
    private Func<FriendNotification, bool, NotificationViewModel?>? _make;
    private Func<Task>? _open;
    private int _notices;

    public TimeSpan NoticeFor { get; set; } = TimeSpan.FromSeconds(7);

    public ObservableCollection<NotificationViewModel> Items { get; } = [];

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private bool _isEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread), nameof(UnreadText))]
    private int _unread;

    public bool HasUnread => Unread > 0;
    public string UnreadText => Unread.ToString(CultureInfo.InvariantCulture);

    /// <summary>A line that shows for a few seconds wherever the player is in the launcher, or empty.</summary>
    [ObservableProperty] private string _notice = "";

    /// <summary>There is a new <see cref="Notice"/>.</summary>
    public event Action? Noticed;

    /// <summary>The list as the API has it now. Gives those that are new to the player.</summary>
    /// <param name="make">Makes the row, or null for a kind this launcher does not know.</param>
    internal IReadOnlyList<NotificationViewModel> Show(IReadOnlyList<FriendNotification> notifications, Func<FriendNotification, bool, NotificationViewModel?> make)
    {
        _latest = notifications;
        _make = make;
        if (IsOpen)
            _marked.UnionWith(notifications.Where(n => !n.Read).Select(n => n.Id));
        ShowRows();
        return Items.Where(row => !row.IsRead && _told.Add(row.Id)).ToList();
    }

    private void ShowRows()
    {
        var rows = _latest.Select(n => _make!(n, !n.Read || _marked.Contains(n.Id))).OfType<NotificationViewModel>().ToList();
        FriendsViewModel.Update(Items, rows);
        IsEmpty = rows.Count == 0;
        Unread = rows.Count(row => !row.IsRead);
    }

    /// <summary>Shows a line for a few seconds. Pressing it does <paramref name="open"/>.</summary>
    internal async void Tell(string text, Func<Task> open)
    {
        var mine = ++_notices;
        _open = open;
        Notice = text;
        Noticed?.Invoke();
        await Task.Delay(NoticeFor);
        if (mine == _notices)
            Notice = "";
    }

    [RelayCommand]
    private async Task OpenNoticeAsync()
    {
        Notice = "";
        if (_open is { } open)
            await open();
    }

    [RelayCommand]
    private void CloseNotice() => Notice = "";

    internal async Task OpenAsync()
    {
        _marked.Clear();
        IsOpen = true;
        await LookedAsync();
    }

    /// <summary>The list is in front of the player: what is in it is not new any more.</summary>
    internal async Task LookedAsync()
    {
        if (!IsOpen || Unread == 0)
            return;
        _marked.UnionWith(Items.Where(item => !item.IsRead).Select(item => item.Id));
        await read();
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value || _make is null)
            return;
        _marked.Clear();
        ShowRows();
    }

    [RelayCommand]
    private Task ToggleAsync()
    {
        if (!IsOpen)
            return OpenAsync();
        IsOpen = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ClearAsync() => clear();

    internal void Forget()
    {
        _make = null;
        _latest = [];
        IsOpen = false;
        _told.Clear();
        _marked.Clear();
        _notices++;
        _open = null;
        Notice = "";
        Items.Clear();
        Unread = 0;
        IsEmpty = true;
    }
}

/// <summary>A row in the list. Equal to another that shows the same.</summary>
/// <param name="isNew">Marked as new, also while the list is open and the API knows that it has been seen.</param>
/// <param name="canAnswer">A friend request or an invitation that waits for an answer.</param>
/// <param name="open">Goes to what it is about.</param>
public sealed partial class NotificationViewModel(
    FriendNotification notification, string text, bool isNew, bool canAnswer, Func<Task> open, Func<string, Task> accept, Func<string, Task> decline)
    : IEquatable<NotificationViewModel>
{
    public string Id => notification.Id;
    public bool IsRead => notification.Read;
    public bool IsNew => isNew;
    public bool CanAnswer => canAnswer;
    public string Initial => notification.NorseId.Length > 0 ? notification.NorseId[..1].ToUpperInvariant() : "?";
    public string Text => text;
    public string Kind => notification.Kind;
    private bool IsInvite => Kind == FriendNotification.GameInvite;
    public string AcceptText => IsInvite ? Texts.T("Join") : Texts.T("Accept");
    public string DeclineText => IsInvite ? Texts.T("No thanks") : Texts.T("Decline");
    public string TimeText { get; } = FriendViewModel.Ago(DateTimeOffset.UtcNow - notification.CreatedAt);

    /// <summary>What the launcher says for a notification, or null for a kind it does not know.</summary>
    internal static string? Describe(FriendNotification notification) => notification.Kind switch
    {
        FriendNotification.FriendRequest => Texts.T("{0} wants to be your friend", notification.NorseId),
        FriendNotification.FriendAccepted => Texts.T("{0} accepted your friend request", notification.NorseId),
        FriendNotification.GameInvite => Texts.T("{0} asks you to join their game", notification.NorseId),
        FriendNotification.Gift => Texts.T("{0} has given you something. It is in your library.", notification.NorseId),
        _ => null,
    };

    [RelayCommand]
    internal Task OpenAsync() => open();

    [RelayCommand]
    private Task AcceptAsync() => accept(notification.AccountId);

    [RelayCommand]
    private Task DeclineAsync() => decline(notification.AccountId);

    private (string, string, string, bool, bool, bool) Shown => (Id, Text, TimeText, IsRead, IsNew, CanAnswer);

    public bool Equals(NotificationViewModel? other) => other is not null && Shown == other.Shown;
    public override bool Equals(object? obj) => Equals(obj as NotificationViewModel);
    public override int GetHashCode() => Shown.GetHashCode();
}
