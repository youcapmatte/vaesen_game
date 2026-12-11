using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The friends panel: who is online, requests to answer, and the conversation that is open. While the player is signed
/// in it asks the API every few seconds, which is also what shows the player as online to their friends.
/// </summary>
/// <param name="idle">How long the computer has been untouched; null when this computer cannot tell.</param>
/// <param name="playing">The id of the game that is running, or null.</param>
/// <param name="gameName">A game's name by its id, or null when the launcher does not know it.</param>
/// <param name="play">Plays a sound, if the player wants them.</param>
/// <param name="join">Starts a game at a friend's side: the friend's account, the game's id. Gives why not, or null.</param>
public partial class FriendsViewModel : ObservableObject
{
    private readonly IFriendsClient client;
    private readonly Func<TimeSpan?> idle;
    private readonly Func<string?> playing;
    private readonly Func<string, string?> gameName;
    private readonly Action<LauncherSound> play;
    private readonly Func<string, string, Task<string?>> join;

    public FriendsViewModel(IFriendsClient client, Func<TimeSpan?> idle, Func<string?> playing, Func<string, string?> gameName, Action<LauncherSound> play,
        Func<string, string, Task<string?>>? join = null)
    {
        this.join = join ?? ((_, _) => Task.FromResult<string?>(null));
        this.client = client;
        this.idle = idle;
        this.playing = playing;
        this.gameName = gameName;
        this.play = play;
        Notifications = new NotificationsViewModel(
            () => ChangeAsync(ct => client.ReadNotificationsAsync(ct), quiet: true),
            () => ChangeAsync(ct => client.ClearNotificationsAsync(ct)));
        // One panel at a time: they share the right side of the window.
        Notifications.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NotificationsViewModel.IsOpen) && Notifications.IsOpen)
                IsOpen = false;
        };
    }

    /// <summary>The bell, its list, and what is told about new things.</summary>
    public NotificationsViewModel Notifications { get; }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
            Notifications.IsOpen = false;
    }

    /// <summary>A friend has bought the player something.</summary>
    public event Action? GiftArrived;

    private readonly SemaphoreSlim _syncing = new(1, 1);
    private CancellationTokenSource? _running;
    private FriendsList? _list;
    private long _lastInput = Stopwatch.GetTimestamp();
    /// <summary>Counts what the player has changed, so that an answer from before a change does not undo it on screen.</summary>
    private int _changes;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan ChatPollInterval { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>How often the launcher looks whether the player is back or has started a game; nothing is sent for that.</summary>
    public TimeSpan WatchInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The API makes someone away after ten minutes.</summary>
    private static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(10);

    /// <summary>The window is the one being used: what is shown in it is being read.</summary>
    public bool IsWindowActive { get; set; } = true;

    /// <summary>Signed in: there are friends to show.</summary>
    [ObservableProperty] private bool _isAvailable;

    [ObservableProperty] private bool _isOpen;

    /// <summary>The list has been read at least once.</summary>
    [ObservableProperty] private bool _isLoaded;

    [ObservableProperty] private string _norseId = "";

    /// <summary>Others may ask the player to be friends: what the API says. Chosen in the launcher's settings.</summary>
    [ObservableProperty] private bool _usersCanAdd = true;

    /// <summary>Saves who may ask the player to be friends. False when it was not saved; <see cref="Message"/> then says why.</summary>
    public Task<bool> SaveUsersCanAddAsync(bool value) => ChangeAsync(ct => client.SetUsersCanAddAsync(value, ct));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnline), nameof(IsAway), nameof(IsBusy))]
    private FriendStatus _status;

    /// <summary>What the player has chosen to look like.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnline), nameof(IsBusy))]
    private StatusChoice _choice;

    /// <summary>What friends read under the player's name: the launcher writes it ("Hanging around", "Playing Vaesen").</summary>
    [ObservableProperty] private string _statusText = Texts.T("Offline");

    public bool IsOnline => Status == FriendStatus.Online && !IsBusy;
    public bool IsAway => Status == FriendStatus.Away;
    /// <summary>Not to be disturbed: nothing pops up and nothing makes a sound.</summary>
    public bool IsBusy => Status != FriendStatus.Offline && Choice == StatusChoice.Busy;

    [RelayCommand]
    private Task ChooseStatusAsync(StatusChoice choice) => ChangeAsync(ct => client.SetStatusAsync(choice, ct));

    public ObservableCollection<FriendViewModel> Friends { get; } = [];
    public ObservableCollection<FriendPersonViewModel> Incoming { get; } = [];
    public ObservableCollection<FriendPersonViewModel> Outgoing { get; } = [];
    public ObservableCollection<FriendPersonViewModel> Blocked { get; } = [];

    [ObservableProperty] private bool _hasIncoming;
    [ObservableProperty] private bool _hasOutgoing;
    [ObservableProperty] private bool _hasBlocked;
    [ObservableProperty] private bool _hasFriends;
    /// <summary>Read, and nobody is in it.</summary>
    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty] private string _friendsTitle = Texts.Capitals(Texts.T("Friends"));
    /// <summary>Under the Friends button: "2 online".</summary>
    [ObservableProperty] private string _onlineText = "";

    /// <summary>Unread messages and requests to answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeText))]
    private int _badge;

    public bool HasBadge => Badge > 0;
    public string BadgeText => Badge > 99 ? "99+" : Badge.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _addName = "";

    /// <summary>What came of the last thing the player did: an error, or that a request is on its way.</summary>
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isMessageBad;

    /// <summary>Why the list may be out of date, or empty.</summary>
    [ObservableProperty] private string _connectionText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChatOpen), nameof(IsListOpen))]
    private ChatViewModel? _chat;

    public bool IsChatOpen => Chat is not null;
    public bool IsListOpen => Chat is null;

    /// <summary>The player did something in the launcher's own window: what is gone by when the computer cannot tell.</summary>
    public void Touched() => _lastInput = Stopwatch.GetTimestamp();

    /// <summary>A computer that cannot tell: the launcher's own window is what there is to go by, and a running game counts as being there.</summary>
    private async Task<TimeSpan> IdleAsync() =>
        // Off the window's thread: on some Linux desktops the answer comes from another program.
        await Task.Run(idle) ?? (playing() is not null ? TimeSpan.Zero : Stopwatch.GetElapsedTime(_lastInput));

    /// <summary>Starts asking for the list. Does nothing when it is already doing so.</summary>
    public void Start()
    {
        if (_running is not null)
            return;
        IsAvailable = true;
        _running = new CancellationTokenSource();
        _ = RunAsync(_running.Token);
    }

    /// <summary>Forgets everything that was shown. <see cref="LeaveAsync"/> tells the friends.</summary>
    public void Stop()
    {
        _running?.Cancel();
        _running = null;
        _list = null;
        _changes++;
        Chat = null;
        Notifications.Forget();
        IsOpen = IsAvailable = IsLoaded = false;
        AddName = Message = ConnectionText = OnlineText = NorseId = "";
        FriendsTitle = Texts.Capitals(Texts.T("Friends"));
        Status = FriendStatus.Offline;
        Choice = StatusChoice.Online;
        StatusText = Texts.T("Offline");
        UsersCanAdd = true;
        Badge = 0;
        Friends.Clear();
        Incoming.Clear();
        Outgoing.Clear();
        Blocked.Clear();
        HasFriends = HasIncoming = HasOutgoing = HasBlocked = IsEmpty = false;
    }

    /// <summary>Tells the friends that the player has gone. Never in the way for long: without it they see the same in under a minute.</summary>
    public async Task LeaveAsync()
    {
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var token = work.Token;
            await Task.Run(() => client.LeaveAsync(token), token);
        }
        catch (Exception e) when (e is FriendsException or OperationCanceledException)
        {
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await SyncAsync(ct);
                var wasAway = await IdleAsync() >= AwayAfter;
                var game = playing();
                var since = Stopwatch.GetTimestamp();
                // Back at the computer, or a game started or closed: friends see that now, not at the next turn.
                do
                    await Task.Delay(WatchInterval, ct);
                while (Stopwatch.GetElapsedTime(since) < (IsOpen && IsChatOpen ? ChatPollInterval : PollInterval)
                       && !(wasAway && await IdleAsync() < AwayAfter) && playing() == game);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Asks once. What was shown stays when the API cannot be reached.</summary>
    public async Task SyncAsync(CancellationToken ct = default)
    {
        await _syncing.WaitAsync(ct);
        try
        {
            var changes = _changes;
            var game = playing();
            var away = await IdleAsync();
            var list = await Task.Run(() => client.SyncAsync(game, away, ct), ct);
            ct.ThrowIfCancellationRequested();
            ConnectionText = "";
            if (changes == _changes)
                Show(list);
            if (Chat is { } chat && IsOpen)
                await chat.RefreshAsync(UnreadFrom(chat.AccountId) > 0, ct);
        }
        catch (FriendsException e)
        {
            if (!ct.IsCancellationRequested)
                ConnectionText = e.Message;
        }
        finally
        {
            _syncing.Release();
        }
    }

    private int UnreadFrom(string accountId) => _list?.Friends.FirstOrDefault(friend => friend.AccountId == accountId)?.Unread ?? 0;

    private void Show(FriendsList list)
    {
        var before = _list;
        _list = list;
        NorseId = list.NorseId;
        UsersCanAdd = list.UsersCanAdd;
        Status = list.Status;
        Choice = list.Choice;
        StatusText = Choice == StatusChoice.Invisible ? Texts.T("Appearing offline") : FriendViewModel.Describe(Status, IsBusy, playing(), null, gameName);

        // Rows are only made anew when they say something else, so a menu that is open on one stays open.
        Update(Friends, list.Friends.Select(friend => new FriendViewModel(friend, gameName, OpenChatAsync, RemoveAsync, BlockAsync,
            playing() is not null, InviteAsync, JoinAsync, DeclineInviteAsync)).ToList());
        Update(Incoming, list.Incoming.Select(person => new FriendPersonViewModel(person, AcceptAsync, RemoveAsync, BlockAsync)).ToList());
        Update(Outgoing, list.Outgoing.Select(person => new FriendPersonViewModel(person, AcceptAsync, RemoveAsync, BlockAsync)).ToList());
        Update(Blocked, list.Blocked.Select(person => new FriendPersonViewModel(person, UnblockAsync, RemoveAsync, BlockAsync)).ToList());

        HasFriends = Friends.Count > 0;
        HasIncoming = Incoming.Count > 0;
        HasOutgoing = Outgoing.Count > 0;
        HasBlocked = Blocked.Count > 0;
        IsEmpty = !HasFriends && !HasIncoming && !HasOutgoing;
        IsLoaded = true;
        var here = list.Friends.Count(friend => friend.Status != FriendStatus.Offline);
        FriendsTitle = Texts.Capitals(Texts.T("Friends")) + (HasFriends ? $"  {here}/{list.Friends.Count}" : "");
        OnlineText = here > 0 ? Texts.T("{0} online", here) : "";
        Badge = list.Incoming.Count + list.Friends.Sum(friend => friend.Unread);

        if (Chat is { } chat)
        {
            // Not friends any more: there is nobody to talk to.
            if (Friends.FirstOrDefault(friend => friend.AccountId == chat.AccountId) is { } friend)
                chat.Friend = friend;
            else
                Chat = null;
        }
        if (before is not null)
            TellOfMessages(before, list);
        TellOfNotifications(Notifications.Show(list.Notifications ?? [], NotificationRow));
        if (IsWindowActive)
            _ = Notifications.LookedAsync();
    }

    internal static void Update<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted) where T : notnull
    {
        if (shown.SequenceEqual(wanted))
            return;
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i >= shown.Count)
                shown.Add(wanted[i]);
            else if (!shown[i].Equals(wanted[i]))
                shown[i] = wanted[i];
        }
        while (shown.Count > wanted.Count)
            shown.RemoveAt(shown.Count - 1);
    }

    private NotificationViewModel? NotificationRow(FriendNotification notification, bool isNew)
    {
        if (NotificationViewModel.Describe(notification) is not { } text)
            return null;
        var id = notification.AccountId;
        return notification.Kind switch
        {
            FriendNotification.GameInvite => new NotificationViewModel(notification, text, isNew, InviteFrom(id) is not null, OpenListAsync, JoinAsync, DeclineInviteAsync),
            FriendNotification.Gift => new NotificationViewModel(notification, text, isNew, false, () => OpenPanelChatAsync(id), AcceptAsync, RemoveAsync),
            FriendNotification.FriendRequest => new NotificationViewModel(notification, text, isNew, _list!.Incoming.Any(person => person.AccountId == id),
                OpenListAsync, AcceptAsync, RemoveAsync),
            _ => new NotificationViewModel(notification, text, isNew, false, () => OpenPanelChatAsync(id), AcceptAsync, RemoveAsync),
        };
    }

    /// <summary>Those that came while the launcher was closed are told when it opens.</summary>
    private void TellOfNotifications(IReadOnlyList<NotificationViewModel> news)
    {
        if (news.Count == 0)
            return;
        if (news.Any(row => row.Kind == FriendNotification.Gift))
            GiftArrived?.Invoke();
        // The bell still counts them.
        if (IsBusy)
            return;
        play(LauncherSound.Notification);
        if (Notifications.IsOpen && IsWindowActive)
            return;
        if (news.Count == 1)
            Notifications.Tell(news[0].Text, async () =>
            {
                await ChangeAsync(ct => client.ReadNotificationsAsync(ct), quiet: true);
                await news[0].OpenAsync();
            });
        else
            Notifications.Tell(Texts.T("You have {0} new notifications", news.Count), Notifications.OpenAsync);
    }

    private void TellOfMessages(FriendsList before, FriendsList now)
    {
        if (IsBusy || now.Friends.FirstOrDefault(friend => friend.Unread > (before.Friends.FirstOrDefault(b => b.AccountId == friend.AccountId)?.Unread ?? 0)) is not { } writer)
            return;
        // Also in the conversation the player has open: they may be looking elsewhere.
        play(LauncherSound.Message);
        if (!IsReading(writer.AccountId))
            Notifications.Tell(Texts.T("New message from {0}", writer.NorseId), () => OpenPanelChatAsync(writer.AccountId));
    }

    private bool IsReading(string accountId) => IsWindowActive && IsOpen && Chat?.AccountId == accountId;

    private Task OpenListAsync()
    {
        IsOpen = true;
        Chat = null;
        return Task.CompletedTask;
    }

    private Task OpenPanelChatAsync(string accountId)
    {
        IsOpen = true;
        return OpenChatAsync(accountId);
    }

    [RelayCommand]
    private void Toggle()
    {
        IsOpen = !IsOpen;
        Message = "";
        if (IsOpen && Chat is not null)
            _ = SeenAsync();
    }

    /// <summary>The player looks at the window again, so also at the conversation that is open in it.</summary>
    public async Task SeenAsync()
    {
        try
        {
            await Notifications.LookedAsync();
            if (IsOpen && Chat is { } chat)
                await chat.RefreshAsync(UnreadFrom(chat.AccountId) > 0, _running?.Token ?? default);
        }
        catch (Exception e) when (e is FriendsException or OperationCanceledException)
        {
        }
    }

    private bool CanAdd() => !string.IsNullOrWhiteSpace(AddName);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddAsync()
    {
        var name = AddName.Trim();
        if (!await ChangeAsync(ct => client.RequestAsync(name, ct)))
            return;
        AddName = "";
        Message = _list?.Friends.FirstOrDefault(friend => string.Equals(friend.NorseId, name, StringComparison.OrdinalIgnoreCase)) is { } friend
            ? Texts.T("You and {0} are now friends.", friend.NorseId)
            : Texts.T("Friend request sent.");
    }

    private Task AcceptAsync(string accountId) => ChangeAsync(ct => client.AcceptAsync(accountId, ct));
    private Task RemoveAsync(string accountId) => ChangeAsync(ct => client.RemoveAsync(accountId, ct));
    private Task BlockAsync(string accountId) => ChangeAsync(ct => client.BlockAsync(accountId, ct));
    private Task UnblockAsync(string accountId) => ChangeAsync(ct => client.UnblockAsync(accountId, ct));

    private FriendInvite? InviteFrom(string accountId) => _list?.Friends.FirstOrDefault(friend => friend.AccountId == accountId)?.InvitedYou;

    /// <summary>Asks a friend to come to the game the player is in.</summary>
    private async Task InviteAsync(string accountId)
    {
        if (playing() is not { } game || !await ChangeAsync(ct => client.InviteAsync(accountId, game, ct)))
            return;
        if (_list?.Friends.FirstOrDefault(friend => friend.AccountId == accountId) is { } friend)
            Message = Texts.T("{0} has been asked to come. The invitation lasts an hour.", friend.NorseId);
    }

    /// <summary>Goes to where a friend is: because they asked, or because they are in their game's world.</summary>
    private async Task JoinAsync(string accountId)
    {
        Message = "";
        IsMessageBad = false;
        if (_list?.Friends.FirstOrDefault(friend => friend.AccountId == accountId) is not { } friend || (friend.InvitedYou?.GameId ?? friend.Playing) is not { } game)
            return;
        if (await join(accountId, game) is { } problem)
        {
            IsOpen = true;
            IsMessageBad = true;
            Message = problem;
            return;
        }
        // The invitation has done its work.
        if (friend.InvitedYou is not null)
            await ChangeAsync(ct => client.DeclineInviteAsync(accountId, ct), quiet: true);
    }

    private Task DeclineInviteAsync(string accountId) => ChangeAsync(ct => client.DeclineInviteAsync(accountId, ct));

    /// <param name="quiet">Not something the player did: what the panel says about that stays.</param>
    private async Task<bool> ChangeAsync(Func<CancellationToken, Task<FriendsList>> change, bool quiet = false)
    {
        if (_running is not { } running)
            return false;
        if (!quiet)
        {
            Message = "";
            IsMessageBad = false;
        }
        _changes++;
        try
        {
            var list = await Task.Run(() => change(running.Token), running.Token);
            if (running.IsCancellationRequested)
                return false;
            _changes++;
            Show(list);
            return true;
        }
        catch (FriendsException e)
        {
            if (!quiet && !running.IsCancellationRequested)
            {
                IsMessageBad = true;
                Message = e.Message;
            }
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task OpenChatAsync(string accountId)
    {
        if (_running is not { } running || Friends.FirstOrDefault(friend => friend.AccountId == accountId) is not { } friend)
            return;
        Message = "";
        if (Chat?.AccountId != accountId)
            Chat = new ChatViewModel(client, friend, () => Chat = null, () => IsReading(accountId), ReadAsync);
        try
        {
            await Chat.RefreshAsync(true, running.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task ReadAsync(string accountId) =>
        UnreadFrom(accountId) == 0 ? Task.CompletedTask : ChangeAsync(ct => client.MarkReadAsync(accountId, ct), quiet: true);
}

/// <summary>A row in the friends list. Equal to another that shows the same.</summary>
public sealed partial class FriendViewModel(
    Friend friend, Func<string, string?> gameName, Func<string, Task> openChat, Func<string, Task> remove, Func<string, Task> block,
    bool isPlaying, Func<string, Task> invite, Func<string, Task> join, Func<string, Task> declineInvite)
    : IEquatable<FriendViewModel>
{
    /// <summary>The player is in a game and the friend is at their computer, not in the same one's reach already.</summary>
    public bool CanInvite => isPlaying && IsHere;
    public bool HasInvited => friend.InvitedYou is not null;
    /// <summary>The friend is in a world the player can go to. An invitation has its own buttons.</summary>
    public bool CanJoin => friend.CanJoin && !HasInvited;
    public string InviteText { get; } = friend.InvitedYou is { } asked ? Texts.T("Come to {0} with me!", gameName(asked.GameId) ?? Texts.T("the game")) : "";

    [RelayCommand]
    private Task InviteAsync() => invite(AccountId);

    [RelayCommand]
    private Task JoinAsync() => join(AccountId);

    [RelayCommand]
    private Task DeclineInviteAsync() => declineInvite(AccountId);

    public string AccountId => friend.AccountId;
    public string NorseId => friend.NorseId;
    public string Initial => friend.NorseId.Length > 0 ? friend.NorseId[..1].ToUpperInvariant() : "?";
    public FriendStatus Status => friend.Status;
    public bool IsOnline => Status == FriendStatus.Online && !IsBusy;
    public bool IsAway => Status == FriendStatus.Away;
    public bool IsBusy => friend.Busy && Status != FriendStatus.Offline;
    public bool IsHere => Status != FriendStatus.Offline;
    public int Unread => friend.Unread;
    public bool HasUnread => Unread > 0;
    public string UnreadText => Unread > 99 ? "99+" : Unread.ToString(CultureInfo.InvariantCulture);

    /// <summary>"Hanging around", "Playing Vaesen", "Away", "Away, in Vaesen", "Do not disturb", "Last online 2 hours ago".</summary>
    public string StatusText { get; } = Describe(friend.Status, friend.Busy, friend.Playing, friend.SeenAt, gameName);

    internal static string Describe(FriendStatus status, bool busy, string? playing, DateTimeOffset? seenAt, Func<string, string?> gameName)
    {
        var game = playing is { } id ? gameName(id) ?? Texts.T("a game") : null;
        return status switch
        {
            not FriendStatus.Offline when busy => game is null ? Texts.T("Do not disturb") : Texts.T("Do not disturb, in {0}", game),
            FriendStatus.Online => game is null ? Texts.T("Hanging around") : Texts.T("Playing {0}", game),
            FriendStatus.Away => game is null ? Texts.T("Away") : Texts.T("Away, in {0}", game),
            _ => seenAt is { } seen ? Texts.T("Last online {0}", Ago(DateTimeOffset.UtcNow - seen)) : Texts.T("Offline"),
        };
    }

    internal static string Ago(TimeSpan time) =>
        time < TimeSpan.FromMinutes(2) ? Texts.T("a moment ago")
        : time < TimeSpan.FromHours(1) ? Texts.T("{0} minutes ago", (int)time.TotalMinutes)
        : time < TimeSpan.FromHours(2) ? Texts.T("an hour ago")
        : time < TimeSpan.FromDays(1) ? Texts.T("{0} hours ago", (int)time.TotalHours)
        : time < TimeSpan.FromDays(2) ? Texts.T("yesterday")
        : Texts.T("{0} days ago", (int)time.TotalDays);

    [RelayCommand]
    private Task OpenChatAsync() => openChat(AccountId);

    [RelayCommand]
    private Task RemoveAsync() => remove(AccountId);

    [RelayCommand]
    private Task BlockAsync() => block(AccountId);

    private (string, string, FriendStatus, bool, string, int, bool, bool, string) Shown => (AccountId, NorseId, Status, IsBusy, StatusText, Unread, CanInvite, CanJoin, InviteText);

    public bool Equals(FriendViewModel? other) => other is not null && Shown == other.Shown;
    public override bool Equals(object? obj) => Equals(obj as FriendViewModel);
    public override int GetHashCode() => Shown.GetHashCode();
}

/// <summary>A row for someone who has asked, been asked or been blocked.</summary>
/// <param name="accept">What the row's first button does: accept, or unblock.</param>
public sealed partial class FriendPersonViewModel(FriendPerson person, Func<string, Task> accept, Func<string, Task> remove, Func<string, Task> block)
    : IEquatable<FriendPersonViewModel>
{
    public string AccountId => person.AccountId;
    public string NorseId => person.NorseId;

    [RelayCommand]
    private Task AcceptAsync() => accept(AccountId);

    [RelayCommand]
    private Task RemoveAsync() => remove(AccountId);

    [RelayCommand]
    private Task BlockAsync() => block(AccountId);

    public bool Equals(FriendPersonViewModel? other) => other is not null && AccountId == other.AccountId && NorseId == other.NorseId;
    public override bool Equals(object? obj) => Equals(obj as FriendPersonViewModel);
    public override int GetHashCode() => AccountId.GetHashCode(StringComparison.Ordinal);
}

/// <summary>The conversation with one friend.</summary>
/// <param name="isReading">The player has it in front of them.</param>
/// <param name="read">Tells the API that the messages have been read.</param>
public partial class ChatViewModel(IFriendsClient client, FriendViewModel friend, Action close, Func<bool> isReading, Func<string, Task> read) : ObservableObject
{
    public string AccountId { get; } = friend.AccountId;

    [ObservableProperty] private FriendViewModel _friend = friend;

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    /// <summary>The last message is new: the window scrolls down to it.</summary>
    public event Action? Grew;

    [ObservableProperty] private bool _isLoaded;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _hasEarlier;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _text = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isSending;

    [ObservableProperty] private string _message = "";

    /// <summary>The last try to read the messages failed: there may be new ones whatever the list says.</summary>
    private bool _missed;

    /// <summary>Reads the newest messages when there may be new ones, and says they are read when the player is looking.</summary>
    public async Task RefreshAsync(bool hasNew, CancellationToken ct)
    {
        if (!hasNew && IsLoaded && !_missed)
            return;
        try
        {
            // Said before they are fetched: a message that arrives in between then still counts as unread, and is fetched next time.
            _missed = true;
            if (isReading())
                await read(AccountId);
            var messages = await Task.Run(() => client.GetMessagesAsync(AccountId, null, ct), ct);
            ct.ThrowIfCancellationRequested();
            _missed = false;
            // So many are new that some lie between these and the ones shown: begin again from these.
            if (messages.Count >= IFriendsClient.MessagesPerPage && messages.All(message => Messages.All(shown => shown.Id != message.Id)))
                Messages.Clear();
            if (Messages.Count == 0)
                HasEarlier = messages.Count >= IFriendsClient.MessagesPerPage;
            Message = "";
            Add(messages);
            IsLoaded = true;
            IsEmpty = Messages.Count == 0;
        }
        catch (FriendsException e)
        {
            Message = e.Message;
        }
    }

    /// <summary>Puts messages where they belong in time; those already shown stay.</summary>
    private void Add(IReadOnlyList<FriendMessage> messages)
    {
        var last = Messages.LastOrDefault()?.Id;
        foreach (var message in messages)
        {
            if (Messages.Any(shown => shown.Id == message.Id))
                continue;
            var at = Messages.Count;
            while (at > 0 && Messages[at - 1].SentAt > message.SentAt)
                at--;
            Messages.Insert(at, new ChatMessageViewModel(message));
        }
        IsEmpty = IsLoaded && Messages.Count == 0;
        if (Messages.LastOrDefault()?.Id != last)
            Grew?.Invoke();
    }

    private bool CanSend() => !IsSending && !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = Text.Trim();
        Message = "";
        IsSending = true;
        try
        {
            var sent = await Task.Run(() => client.SendAsync(AccountId, text));
            // What was typed while it was on its way stays.
            if (Text.Trim() == text)
                Text = "";
            Add([sent]);
        }
        catch (FriendsException e)
        {
            Message = e.Message;
        }
        finally
        {
            IsSending = false;
        }
    }

    [RelayCommand]
    private async Task LoadEarlierAsync()
    {
        if (Messages.Count == 0)
            return;
        try
        {
            var before = Messages[0].SentAt;
            var messages = await Task.Run(() => client.GetMessagesAsync(AccountId, before));
            HasEarlier = messages.Count >= IFriendsClient.MessagesPerPage;
            Add(messages);
        }
        catch (FriendsException e)
        {
            Message = e.Message;
        }
    }

    [RelayCommand]
    private void Close() => close();
}

public sealed class ChatMessageViewModel(FriendMessage message)
{
    public string Id => message.Id;
    public bool IsMine => message.Mine;
    public string Text => message.Text;
    public DateTimeOffset SentAt => message.SentAt;

    /// <summary>"21:04" today, else with the day: "9 Dec 21:04".</summary>
    public string TimeText
    {
        get
        {
            var at = message.SentAt.ToLocalTime();
            return at.ToString(at.Date == DateTimeOffset.Now.Date ? "HH:mm" : "d MMM HH:mm", Texts.Culture);
        }
    }
}
