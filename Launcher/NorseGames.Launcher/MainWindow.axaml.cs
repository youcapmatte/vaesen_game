using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel launcher)
            {
                launcher.PropertyChanged += OnLauncherChanged;
                launcher.IsOutOfSight = () => !IsVisible;
                launcher.CloseAnswered += Close;
                launcher.Shop.Turned += () => ShopScroll.ScrollToHome();
                if (launcher.Friends is { } friends)
                {
                    friends.PropertyChanged += OnFriendsChanged;
                    friends.Notifications.Noticed += OnNoticed;
                    friends.Notifications.PropertyChanged += (_, e) =>
                    {
                        if (e.PropertyName == nameof(NotificationsViewModel.Notice) && friends.Notifications.Notice.Length == 0)
                            ClosePopup();
                    };
                }
            }
        };
        // Back from the browser, perhaps from a page where the subscription was changed.
        Activated += async (_, _) =>
        {
            if (DataContext is not MainViewModel launcher)
                return;
            if (launcher.Friends is { } friends)
            {
                friends.IsWindowActive = true;
                ClosePopup();
                await friends.SeenAsync();
            }
            await launcher.ReturnedAsync();
        };
        Deactivated += (_, _) =>
        {
            if (DataContext is MainViewModel { Friends: { } friends })
                friends.IsWindowActive = false;
        };
        AddHandler(PointerMovedEvent, (_, _) => OnTouched(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => OnTouched(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnTouched()
    {
        if (DataContext is MainViewModel { Friends: { } friends })
            friends.Touched();
    }

    private bool _saidGoodbye;
    private bool _isQuitting;

    /// <summary>The window went away while the launcher stays by the clock.</summary>
    public event Action? WentAway;

    /// <summary>Closes the launcher altogether, also when its window would only go away.</summary>
    public void Quit()
    {
        _isQuitting = true;
        Close();
    }

    /// <summary>In front of everything, wherever it was.</summary>
    public void ShowAgain()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>True when the window stays: gone from sight, or with a question to answer first.</summary>
    private bool StaysOpen(WindowCloseReason reason)
    {
        if (_isQuitting || _saidGoodbye || reason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown || DataContext is not MainViewModel launcher)
            return false;
        if (launcher.StaysByTheClock)
        {
            if (launcher.Friends is { } friends)
                friends.IsWindowActive = false;
            Hide();
            WentAway?.Invoke();
            return true;
        }
        return launcher.AskBeforeClosing();
    }

    /// <summary>The window is gone at once; the launcher itself only when it has told the player's friends, which takes a moment.</summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && StaysOpen(e.CloseReason))
        {
            e.Cancel = true;
            return;
        }
        if (e.Cancel || _saidGoodbye || e.CloseReason == WindowCloseReason.OSShutdown || DataContext is not MainViewModel { Friends.IsAvailable: true } launcher)
            return;
        e.Cancel = true;
        _saidGoodbye = true;
        ClosePopup();
        Hide();
        await launcher.CloseAsync();
        Close();
    }

    private ChatViewModel? _chat;

    /// <summary>A conversation that opens shows its last message, and is ready to type in.</summary>
    private void OnFriendsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(FriendsViewModel.Chat) or nameof(FriendsViewModel.IsOpen)) || sender is not FriendsViewModel friends)
            return;
        if (_chat is not null)
            _chat.Grew -= ScrollChat;
        _chat = friends.Chat;
        if (_chat is null || !friends.IsOpen)
            return;
        _chat.Grew += ScrollChat;
        ScrollChat();
        Dispatcher.UIThread.Post(() => ChatBox.Focus());
    }

    /// <summary>When the new message has its place in the window.</summary>
    private void ScrollChat() => Dispatcher.UIThread.Post(() => ChatScroll.ScrollToEnd(), DispatcherPriority.Background);

    private async void OnCopyNorseIdClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { Friends: { } friends } || Clipboard is null)
            return;
        await Clipboard.SetTextAsync(friends.NorseId);
        friends.IsMessageBad = false;
        friends.Message = Texts.T("Copied. Give it to a friend so they can add you.");
    }

    /// <summary>A game in the list leads to its page, also the one that is selected already while the shop is open.</summary>
    private void OnGameTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainViewModel launcher && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
            launcher.ShowGameCommand.Execute(null);
    }

    /// <summary>Something was chosen in the account's menu: it closes, once the choice has been carried out.</summary>
    private void OnAccountMenuClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => AccountButton.Flyout?.Hide());

    /// <summary>A status was chosen: the menu closes, once the choice has been carried out.</summary>
    private void OnStatusMenuClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => StatusButton.Flyout?.Hide());

    private NotificationWindow? _popup;

    /// <summary>The small window in the corner of the screen, while there is one.</summary>
    public NotificationWindow? Popup => _popup;

    private void ClosePopup()
    {
        _popup?.Close();
        _popup = null;
    }

    /// <summary>Something new. The line in this window says it; in another window, the corner of the screen does.</summary>
    private void OnNoticed()
    {
        if (DataContext is not MainViewModel { Friends: { IsWindowActive: false } friends } launcher)
            return;
        CallForAttention();
        // One that is up already shows the new line.
        if (!launcher.ShowsOnDesktop || _popup is not null)
            return;
        _popup = new NotificationWindow(() =>
        {
            ShowAgain();
            friends.Notifications.OpenNoticeCommand.Execute(null);
        }) { DataContext = friends.Notifications };
        _popup.Show();
    }

    /// <summary>The launcher's button on the taskbar lights up.</summary>
    private void CallForAttention()
    {
        if (!OperatingSystem.IsWindows() || IsActive || TryGetPlatformHandle() is not { Handle: var handle } || handle == IntPtr.Zero)
            return;
        // The taskbar button, until the window is in front.
        var flash = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = 2 | 12, Count = 3 };
        FlashWindowEx(ref flash);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    /// <summary>A form that opens is ready to type in: the cursor is in its first box that is still empty.</summary>
    private void OnLauncherChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.AccountForm) || sender is not MainViewModel launcher)
            return;
        var box = launcher.AccountForm switch
        {
            AccountFormKind.SignUp => FirstNameBox,
            AccountFormKind.SignIn when launcher.FormEmail.Length > 0 => PasswordBox,
            AccountFormKind.SignIn or AccountFormKind.Reset => EmailBox,
            AccountFormKind.SecondStep or AccountFormKind.ConnectApp => SecondStepBox,
            _ => null,
        };
        if (box is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus());
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedGame: var game })
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Texts.T("Choose where to install {0}", game.Name),
            AllowMultiple = false,
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (path is not null)
            game.InstallDirectory = path;
    }
}
