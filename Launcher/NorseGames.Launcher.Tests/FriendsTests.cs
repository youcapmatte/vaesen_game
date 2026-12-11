using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>The API's friends in memory, for as many players as the test needs. Each has their own client.</summary>
public sealed class FakeFriends
{
    private readonly Dictionary<string, Client> _people = [];

    /// <summary>How long the computer must be untouched to be away, as in the API.</summary>
    private static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(10);

    public Client Person(string norseId) => _people[norseId] = new Client(this, norseId);

    public sealed class Client(FakeFriends all, string name) : IFriendsClient
    {
        private readonly HashSet<string> _friends = [], _asked = [], _asking = [], _blocked = [];
        private readonly Dictionary<string, List<FriendMessage>> _messages = [];
        private readonly Dictionary<string, int> _unread = [];
        private FriendStatus _status;
        private string? _playing;
        private DateTimeOffset? _seen;

        private readonly List<FriendNotification> _inbox = [];

        public FriendsException? Failure { get; set; }
        public int UnreadNotifications => _inbox.Count(n => !n.Read);

        private StatusChoice _choice;
        private TimeSpan _idle;

        private void Appear() => _status = _choice switch
        {
            StatusChoice.Invisible => FriendStatus.Offline,
            StatusChoice.Away => FriendStatus.Away,
            StatusChoice.Busy => FriendStatus.Online,
            _ => _idle >= AwayAfter ? FriendStatus.Away : FriendStatus.Online,
        };

        public Task<FriendsList> SetStatusAsync(StatusChoice choice, CancellationToken ct = default) => Do(() =>
        {
            _choice = choice;
            Appear();
        });

        private void Tell(string kind, string about, bool say = true)
        {
            _inbox.RemoveAll(n => n.Kind == kind && n.AccountId == about);
            if (say)
                _inbox.Insert(0, new FriendNotification(Guid.NewGuid().ToString(), kind, about, about, DateTimeOffset.UtcNow, false));
        }

        /// <summary>Something an API newer than the launcher tells of.</summary>
        public void TellUnknown() => Tell("SomethingNew", "someone");

        public Task<FriendsList> ReadNotificationsAsync(CancellationToken ct = default) => Do(() =>
        {
            for (var i = 0; i < _inbox.Count; i++)
                _inbox[i] = _inbox[i] with { Read = true };
        });

        public Task<FriendsList> ClearNotificationsAsync(CancellationToken ct = default) => Do(_inbox.Clear);

        public int Syncs { get; private set; }
        public FriendStatus Status => _status;
        public string? Playing => _playing;
        public int Unread(string from) => _unread.GetValueOrDefault(from);

        public Task<FriendsList> SyncAsync(string? playing, TimeSpan idle, CancellationToken ct = default) => Do(() =>
        {
            Syncs++;
            _playing = playing;
            _seen = DateTimeOffset.UtcNow;
            _idle = idle;
            Appear();
        });

        public Task LeaveAsync(CancellationToken ct = default) => Do(() => _status = FriendStatus.Offline);

        public Task<FriendsList> RequestAsync(string norseId, CancellationToken ct = default) => Do(() =>
        {
            if (!all._people.TryGetValue(norseId.ToLowerInvariant(), out var other))
                throw new FriendsException("There is no player with that NorseID.", "not_found");
            if (_asked.Contains(other.Name))
            {
                Befriend(other);
                return;
            }
            if (!other.UsersCanAdd)
                throw new FriendsException(other.Name + " does not take friend requests.", "cannot_be_added");
            _asking.Add(other.Name);
            other._asked.Add(name);
            other.Tell(FriendNotification.FriendRequest, name);
        });

        /// <summary>Who has asked this player to come, and to which game.</summary>
        private readonly Dictionary<string, FriendInvite> _invited = [];
        /// <summary>In a world a friend can go to.</summary>
        public bool InWorld { get; set; }

        public Task<FriendsList> InviteAsync(string accountId, string gameId, CancellationToken ct = default) => Do(() =>
        {
            all._people[accountId]._invited[name] = new FriendInvite(gameId, DateTimeOffset.UtcNow);
            all._people[accountId].Tell(FriendNotification.GameInvite, name);
        });

        public Task<FriendsList> DeclineInviteAsync(string accountId, CancellationToken ct = default) => Do(() =>
        {
            _invited.Remove(accountId);
            Tell(FriendNotification.GameInvite, accountId, say: false);
        });

        /// <summary>A friend has paid for something for this player.</summary>
        public void Give(string from) => Tell(FriendNotification.Gift, from);

        public bool UsersCanAdd { get; private set; } = true;
        public Task<FriendsList> SetUsersCanAddAsync(bool usersCanAdd, CancellationToken ct = default) => Do(() => UsersCanAdd = usersCanAdd);

        public Task<FriendsList> AcceptAsync(string accountId, CancellationToken ct = default) => Do(() => Befriend(all._people[accountId]));
        public Task<FriendsList> RemoveAsync(string accountId, CancellationToken ct = default) => Do(() => End(all._people[accountId]));

        public Task<FriendsList> BlockAsync(string accountId, CancellationToken ct = default) => Do(() =>
        {
            End(all._people[accountId]);
            _blocked.Add(accountId);
        });

        public Task<FriendsList> UnblockAsync(string accountId, CancellationToken ct = default) => Do(() => _blocked.Remove(accountId));

        public Task<IReadOnlyList<FriendMessage>> GetMessagesAsync(string accountId, DateTimeOffset? before = null, CancellationToken ct = default)
        {
            lock (all)
                return Task.FromResult<IReadOnlyList<FriendMessage>>(
                    With(accountId).Where(m => before is null || m.SentAt < before).TakeLast(IFriendsClient.MessagesPerPage).ToList());
        }

        public Task<FriendMessage> SendAsync(string accountId, string text, CancellationToken ct = default)
        {
            if (Failure is not null)
                throw Failure;
            lock (all)
            {
                var message = new FriendMessage(Guid.NewGuid().ToString(), true, text, DateTimeOffset.UtcNow);
                With(accountId).Add(message);
                var other = all._people[accountId];
                other.With(name).Add(message with { Mine = false });
                other._unread[name] = other.Unread(name) + 1;
                return Task.FromResult(message);
            }
        }

        public Task<FriendsList> MarkReadAsync(string accountId, CancellationToken ct = default) => Do(() => _unread.Remove(accountId));

        public string Name => name;

        private List<FriendMessage> With(string other) => _messages.TryGetValue(other, out var list) ? list : _messages[other] = [];

        private void Befriend(Client other)
        {
            End(other);
            other.Tell(FriendNotification.FriendAccepted, name);
            _friends.Add(other.Name);
            other._friends.Add(name);
        }

        private void End(Client other)
        {
            Tell(FriendNotification.FriendRequest, other.Name, say: false);
            other.Tell(FriendNotification.FriendRequest, name, say: false);
            foreach (var set in new[] { _friends, _asked, _asking })
                set.Remove(other.Name);
            foreach (var set in new[] { other._friends, other._asked, other._asking })
                set.Remove(name);
        }

        private Task<FriendsList> Do(Action change)
        {
            if (Failure is not null)
                throw Failure;
            lock (all)
            {
                change();
                static List<FriendPerson> People(IEnumerable<string> names) => names.Select(n => new FriendPerson(n, n)).ToList();
                return Task.FromResult(new FriendsList(name, _status,
                    _friends.Select(n => all._people[n]).OrderByDescending(p => p._status)
                        .Select(p => new Friend(p.Name, p.Name, p._status, p._status == FriendStatus.Offline ? null : p._playing, p._seen, Unread(p.Name),
                            p._choice == StatusChoice.Busy, p.InWorld, _invited.GetValueOrDefault(p.Name))).ToList(),
                    People(_asked), People(_asking), People(_blocked), _inbox.ToList(), UsersCanAdd, _choice));
            }
        }
    }
}

public class FriendsTests
{
    private static readonly HttpClient Http = new();

    private sealed class StubApi(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<(string Method, string Url, string? Authorization, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            var (status, body) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (FriendsClient Client, StubApi Api) Client(Func<HttpRequestMessage, (HttpStatusCode, string)> answer, string? token = "token-1")
    {
        var api = new StubApi(answer);
        return (new FriendsClient(new StoreSettings { ApiUrl = new Uri("https://api.test/") }, new HttpClient(api), _ => Task.FromResult(token)), api);
    }

    [Fact]
    public async Task The_list_is_read_as_the_signed_in_player_and_says_what_they_do()
    {
        var (client, api) = Client(_ => (HttpStatusCode.OK, """
            {"success":true,"result":{"norseId":"elsa","status":"Away",
              "friends":[{"accountId":"account-1","norseId":"nils","status":"Online","playing":"vaesen","seenAt":"2026-12-10T18:00:00Z","unread":2},
                         {"accountId":"account-2","norseId":"tora","status":"Offline","playing":null,"seenAt":null,"unread":0}],
              "incoming":[{"accountId":"account-3","norseId":"ivar"}],"outgoing":[],"blocked":[]},"errorMessage":"","errorCode":null}
            """));

        var list = await client.SyncAsync("vaesen", TimeSpan.FromSeconds(90));

        Assert.Equal(("POST", "https://api.test/api/friends/sync", "Bearer token-1", """{"playing":"vaesen","idleSeconds":90}"""), api.Requests.Single());
        Assert.Equal(("elsa", FriendStatus.Away), (list.NorseId, list.Status));
        Assert.Equal(new Friend("account-1", "nils", FriendStatus.Online, "vaesen", new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero), 2), list.Friends[0]);
        Assert.Equal(new Friend("account-2", "tora", FriendStatus.Offline, null, null, 0), list.Friends[1]);
        Assert.Equal(new FriendPerson("account-3", "ivar"), list.Incoming.Single());
    }

    [Fact]
    public async Task Messages_are_read_and_sent_and_refusals_are_told()
    {
        var (client, api) = Client(request => request.Method == HttpMethod.Get
            ? (HttpStatusCode.OK, """{"success":true,"result":[{"id":"chatmessage-1","mine":true,"text":"Hej!","sentAt":"2026-12-10T18:00:00.1234567Z"}]}""")
            : (HttpStatusCode.BadRequest, """{"success":false,"result":null,"errorMessage":"You are not friends with this player.","errorCode":"not_friends"}"""));

        var message = (await client.GetMessagesAsync("account-1", new DateTimeOffset(2026, 12, 10, 19, 0, 0, TimeSpan.Zero))).Single();
        Assert.Equal((true, "Hej!"), (message.Mine, message.Text));
        Assert.Equal("https://api.test/api/friends/account-1/messages?before=2026-12-10T19%3A00%3A00.0000000Z", api.Requests[0].Url);

        var refused = await Assert.ThrowsAsync<FriendsException>(() => client.SendAsync("account-1", "Hello"));
        Assert.Equal(("You are not friends with this player.", "not_friends"), (refused.Message, refused.Code));
        Assert.Equal(FriendsException.SignedOut, (await Assert.ThrowsAsync<FriendsException>(() => Client(_ => default, token: null).Client.LeaveAsync())).Code);
        await Assert.ThrowsAsync<FriendsException>(() => Client(_ => (HttpStatusCode.BadGateway, "<html>")).Client.AcceptAsync("account-1"));
    }

    [Theory]
    [InlineData("(uint64 1234,)\n", 1234.0)]
    [InlineData("(uint64 0,)", 0.0)]
    [InlineData("nonsense", null)]
    public void What_GNOME_says_about_the_idle_time_is_understood(string answer, double? milliseconds) =>
        Assert.Equal(milliseconds, UserIdle.ParseGnome(answer)?.TotalMilliseconds);

    [Fact]
    public void Windows_knows_how_long_the_computer_is_untouched()
    {
        if (OperatingSystem.IsWindows())
            Assert.InRange(UserIdle.Get()!.Value, TimeSpan.Zero, TimeSpan.FromDays(50));
    }

    private static async Task WaitForAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), what);
    }

    private static void Screenshot(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 3; i++)
            Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    private sealed class Idle
    {
        public TimeSpan? Time { get; set; } = TimeSpan.Zero;
    }

    /// <summary>A launcher of its own, with someone signed in.</summary>
    private static async Task<(MainWindow Window, MainViewModel Launcher, FriendsViewModel Friends, Idle Idle)> OpenAsync(
        TestGame game, FakeSignInService service, IFriendsClient client, Action<LauncherSound>? play = null)
    {
        var idle = new Idle();
        var account = new AccountService(service.Settings(), new MemoryCredentialStore(), Http, address => service.Browse(address));
        var launcher = new MainViewModel(game.Settings(), new PlaceholderSubscriptionService(), () => { },
            games: [game.Game], account: account, friends: client, idle: () => idle.Time, play: play);
        var friends = launcher.Friends!;
        friends.PollInterval = friends.ChatPollInterval = TimeSpan.FromMilliseconds(60);
        friends.WatchInterval = TimeSpan.FromMilliseconds(20);
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        await launcher.RefreshAsync();
        Assert.False(window.FindControl<Button>("FriendsButton")!.IsEffectivelyVisible);
        launcher.ShowSignInCommand.Execute(null);
        launcher.FormEmail = "elsa@example.test";
        launcher.FormPassword = FakeSignInService.ElsaPassword;
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsSignedIn && friends.IsLoaded, "signed in with a friends list");
        return (window, launcher, friends, idle);
    }

    [AvaloniaFact]
    public async Task Two_players_become_friends_and_talk()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsaApi, nilsApi) = (api.Person("elsa"), api.Person("nils"));
        var (elsaWindow, _, elsa, _) = await OpenAsync(game, service, elsaApi);
        var (nilsWindow, nilsLauncher, nils, _) = await OpenAsync(game, service, nilsApi);

        // Nobody yet, and the player's own NorseID to give away.
        elsa.ToggleCommand.Execute(null);
        Assert.True(elsaWindow.FindControl<Border>("FriendsPanel")!.IsVisible);
        Assert.Equal("elsa", elsaWindow.FindControl<TextBlock>("OwnNorseId")!.Text);
        Assert.True(elsa.IsEmpty);
        Screenshot(elsaWindow, "30-friends-empty");

        Assert.False(elsa.AddCommand.CanExecute(null));
        elsa.AddName = "nobody";
        await elsa.AddCommand.ExecuteAsync(null);
        Assert.Equal(("There is no player with that NorseID.", true, "nobody"), (elsa.Message, elsa.IsMessageBad, elsa.AddName));

        // Typed and sent with Enter.
        elsa.AddName = "Nils";
        elsaWindow.FindControl<TextBox>("AddBox")!.Focus();
        elsaWindow.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitForAsync(() => elsa.HasOutgoing, "the request is on its way");
        Assert.Equal(("Friend request sent.", false, ""), (elsa.Message, elsa.IsMessageBad, elsa.AddName));

        // The other sees it wherever they are in the launcher, and the line leads to the panel.
        await WaitForAsync(() => nils.Badge == 1 && nils.Notifications.Notice.Length > 0, "the request arrives");
        Assert.Equal("elsa wants to be your friend", nils.Notifications.Notice);
        Screenshot(nilsWindow, "31-friend-request-notice");
        await nils.Notifications.OpenNoticeCommand.ExecuteAsync(null);
        Assert.True(nils.IsOpen && nils.IsListOpen && nils.HasIncoming);
        Screenshot(nilsWindow, "32-friend-request");
        await nils.Incoming.Single().AcceptCommand.ExecuteAsync(null);
        Assert.Equal(("elsa", "Hanging around", 0), (nils.Friends.Single().NorseId, nils.Friends.Single().StatusText, nils.Badge));
        await WaitForAsync(() => elsa.HasFriends && !elsa.HasOutgoing, "both have the other");
        Assert.Equal("nils accepted your friend request", elsa.Notifications.Notice);

        // A message while the other looks at their list: counted, not read.
        await elsa.Friends.Single().OpenChatCommand.ExecuteAsync(null);
        var chat = elsa.Chat!;
        Assert.True(elsaWindow.FindControl<DockPanel>("ChatPanel")!.IsVisible);
        Assert.True(chat.IsEmpty);
        Assert.False(chat.SendCommand.CanExecute(null));
        chat.Text = "  Shall we go to Gruvbo tonight?  ";
        Dispatcher.UIThread.RunJobs();
        elsaWindow.FindControl<TextBox>("ChatBox")!.Focus();
        elsaWindow.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitForAsync(() => chat.Messages.Count == 1, "the message is sent");
        Assert.Equal(("", "Shall we go to Gruvbo tonight?", true), (chat.Text, chat.Messages[0].Text, chat.Messages[0].IsMine));
        await WaitForAsync(() => nils.Badge == 1, "the message arrives");
        Assert.Equal(("New message from elsa", 1), (nils.Notifications.Notice, nils.Friends.Single().Unread));
        Screenshot(nilsWindow, "33-friend-message");

        // Opened: read. And what comes while it is open shows by itself.
        await nils.Notifications.OpenNoticeCommand.ExecuteAsync(null);
        await WaitForAsync(() => nils.Badge == 0 && nils.Chat!.Messages.Count == 1, "the message is read");
        Assert.Equal(0, nilsApi.Unread("elsa"));
        nils.Chat!.Text = "Yes! At eight, after supper. I have not been there since the wolf took the miller's sheep.";
        await nils.Chat.SendCommand.ExecuteAsync(null);
        await WaitForAsync(() => chat.Messages.Count == 2, "the answer shows");
        Assert.False(chat.Messages[1].IsMine);
        await WaitForAsync(() => elsaApi.Unread("nils") == 0, "the answer is read");
        Screenshot(elsaWindow, "34-friend-chat");

        // In another window: the message waits until the player is back.
        nils.IsWindowActive = false;
        chat.Text = "Good";
        await chat.SendCommand.ExecuteAsync(null);
        await WaitForAsync(() => nils.Chat.Messages.Count == 3, "the message shows");
        await Task.Delay(200);
        Assert.Equal((1, 1), (nils.Badge, nilsApi.Unread("elsa")));
        nils.IsWindowActive = true;
        await nils.SeenAsync();
        Assert.Equal((0, 0), (nils.Badge, nilsApi.Unread("elsa")));

        // Signed out: gone for the other at once, and nothing is left to see.
        await nilsLauncher.SignOutCommand.ExecuteAsync(null);
        Assert.False(nils.IsAvailable || nils.IsOpen || nils.HasFriends);
        Assert.Equal(("", FriendStatus.Offline), (nils.NorseId, nilsApi.Status));
        await WaitForAsync(() => !elsa.Friends.Single().IsHere, "the other sees them go");
        Assert.Equal("Last online a moment ago", elsa.Friends.Single().StatusText);

        // Removed while the conversation is open: it closes.
        await elsa.Friends.Single().RemoveCommand.ExecuteAsync(null);
        Assert.True(elsa.IsEmpty && elsa.IsListOpen);
        elsaWindow.Close();
        nilsWindow.Close();
    }

    [AvaloniaFact]
    public async Task A_player_is_away_after_ten_minutes_and_back_at_the_first_touch()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsaApi, nilsApi) = (api.Person("elsa"), api.Person("nils"));
        await nilsApi.RequestAsync("elsa");
        await elsaApi.AcceptAsync("nils");
        await nilsApi.SyncAsync("a-game-not-in-the-list", TimeSpan.FromMinutes(11));
        var (window, launcher, elsa, idle) = await OpenAsync(game, service, elsaApi);
        Assert.Equal(("Away, in a game", true), (elsa.Friends.Single().StatusText, elsa.Friends.Single().IsAway));
        Assert.Equal(("Hanging around", "1 online"), (elsa.StatusText, elsa.OnlineText));

        idle.Time = TimeSpan.FromMinutes(9.9);
        await Task.Delay(200);
        Assert.Equal(FriendStatus.Online, elsaApi.Status);
        idle.Time = TimeSpan.FromMinutes(10);
        await WaitForAsync(() => elsa.IsAway, "away after ten minutes");
        Assert.Equal(FriendStatus.Away, elsaApi.Status);

        // Seldom asked from here on: coming back must not wait for the next turn.
        elsa.PollInterval = TimeSpan.FromMinutes(5);
        await Task.Delay(200);
        idle.Time = TimeSpan.Zero;
        await WaitForAsync(() => elsa.IsOnline && elsaApi.Status == FriendStatus.Online, "online again at once");

        // Closing the window tells the friends before the launcher is gone.
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        await WaitForAsync(() => closed, "the window closes");
        Assert.Equal(FriendStatus.Offline, elsaApi.Status);
    }

    [Fact]
    public async Task The_API_is_told_whether_others_can_add_the_player()
    {
        var (client, api) = Client(_ => (HttpStatusCode.OK,
            """{"success":true,"result":{"norseId":"elsa","status":"Online","usersCanAdd":false,"friends":[],"incoming":[],"outgoing":[],"blocked":[]}}"""));
        Assert.False((await client.SetUsersCanAddAsync(false)).UsersCanAdd);
        Assert.Equal(("PUT", "https://api.test/api/friends/settings", """{"usersCanAdd":false}"""),
            (api.Requests.Single().Method, api.Requests.Single().Url, api.Requests.Single().Body));

        // An API from before the setting: everyone can be added.
        var (old, _) = Client(_ => (HttpStatusCode.OK,
            """{"success":true,"result":{"norseId":"elsa","status":"Online","friends":[],"incoming":[],"outgoing":[],"blocked":[]}}"""));
        Assert.True((await old.SyncAsync(null, TimeSpan.Zero)).UsersCanAdd);
    }

    [Fact]
    public async Task The_API_is_told_the_status_the_player_chooses()
    {
        var (client, api) = Client(_ => (HttpStatusCode.OK, """
            {"success":true,"result":{"norseId":"elsa","status":"Offline","choice":"Invisible","incoming":[],"outgoing":[],"blocked":[],
              "friends":[{"accountId":"account-1","norseId":"nils","status":"Online","busy":true,"playing":null,"seenAt":null,"unread":0}]}}
            """));
        var list = await client.SetStatusAsync(StatusChoice.Invisible);
        Assert.Equal((StatusChoice.Invisible, true), (list.Choice, list.Friends.Single().Busy));
        Assert.Equal(("PUT", "https://api.test/api/friends/status", """{"status":"Invisible"}"""),
            (api.Requests.Single().Method, api.Requests.Single().Url, api.Requests.Single().Body));
    }

    [AvaloniaFact]
    public async Task A_player_chooses_a_status_and_is_left_alone_when_busy()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsaApi, nilsApi, toraApi) = (api.Person("elsa"), api.Person("nils"), api.Person("tora"));
        foreach (var (friend, name) in new[] { (nilsApi, "nils"), (toraApi, "tora") })
        {
            await friend.RequestAsync("elsa");
            await elsaApi.AcceptAsync(name);
        }
        await nilsApi.SyncAsync(game.Game.Id, TimeSpan.Zero);
        await nilsApi.SetStatusAsync(StatusChoice.Busy);
        await toraApi.SyncAsync(null, TimeSpan.Zero);
        api.Person("ivar");
        var olle = api.Person("olle");
        await elsaApi.RequestAsync("ivar");
        var heard = new List<LauncherSound>();
        var (window, _, elsa, _) = await OpenAsync(game, service, elsaApi, heard.Add);
        elsa.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var nils = elsa.Friends.Single(friend => friend.NorseId == "nils");
        Assert.Equal((true, false, "Do not disturb, in " + game.Game.Name), (nils.IsBusy, nils.IsOnline, nils.StatusText));
        Assert.Equal("Hanging around", window.FindControl<TextBlock>("OwnStatus")!.Text);

        // Every choice in the menu does what it says, and the menu closes.
        var button = window.FindControl<Button>("StatusButton")!;
        async Task ChooseAsync(string name, string expected)
        {
            var menu = (Flyout)button.Flyout!;
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            if (name == "ChooseBusy")
                Screenshot(window, "45-status-menu");
            var choice = ((StackPanel)menu.Content!).Children.OfType<Button>().Single(item => item.Name == name);
            var at = choice.TranslatePoint(new Avalonia.Point(40, 15), TopLevel.GetTopLevel(choice)!)!.Value;
            TopLevel.GetTopLevel(choice)!.MouseDown(at, MouseButton.Left);
            TopLevel.GetTopLevel(choice)!.MouseUp(at, MouseButton.Left);
            await WaitForAsync(() => elsa.StatusText == expected, expected);
            Assert.False(menu.IsOpen);
        }

        await ChooseAsync("ChooseAway", "Away");
        Assert.True(elsa.IsAway);
        await ChooseAsync("ChooseInvisible", "Appearing offline");
        Assert.False(elsa.IsAway || elsa.IsOnline || elsa.IsBusy);
        Assert.Equal(FriendStatus.Offline, elsaApi.Status);
        await ChooseAsync("ChooseBusy", "Do not disturb");
        Screenshot(window, "46-status-busy");

        // Counted, but neither heard nor shown.
        heard.Clear();
        elsa.Notifications.Notice = "";
        await toraApi.SendAsync("elsa", "Are you there?");
        await olle.RequestAsync("elsa");
        await WaitForAsync(() => elsa.Badge == 2 && elsa.Notifications.HasUnread, "both are counted");
        Assert.Empty(heard);
        Assert.Equal("", elsa.Notifications.Notice);

        // What came meanwhile is not told afterwards; what comes next is.
        await ChooseAsync("ChooseOnline", "Hanging around");
        await elsa.SyncAsync();
        Assert.Empty(heard);
        await toraApi.SendAsync("elsa", "Hello?");
        await WaitForAsync(() => heard.Count == 1, "the message pops");

        // A friend is written to with the button on their row.
        var message = window.FindControl<ItemsControl>("FriendRows")!.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("message"));
        Assert.True(message.IsEffectivelyVisible);
        message.Command!.Execute(null);
        await WaitForAsync(() => elsa.IsChatOpen, "the conversation opens");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_player_can_choose_not_to_be_added()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (starApi, nilsApi) = (api.Person("star"), api.Person("nils"));
        var (window, launcher, star, _) = await OpenAsync(game, service, starApi);
        await WaitForAsync(() => star.IsLoaded, "the list is read");
        launcher.ToggleSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var box = window.FindControl<ToggleSwitch>("UsersCanAddBox")!;
        Assert.True(box.IsEffectivelyVisible && box.IsChecked == true);

        // Closed without saving: nothing changes.
        box.IsChecked = false;
        launcher.ToggleSettingsCommand.Execute(null);
        launcher.ToggleSettingsCommand.Execute(null);
        Assert.True(starApi.UsersCanAdd && box.IsChecked == true);

        box.IsChecked = false;
        await launcher.SaveSettingsCommand.ExecuteAsync(null);
        Assert.False(starApi.UsersCanAdd || launcher.IsSettingsOpen);
        var refused = await Assert.ThrowsAsync<FriendsException>(() => nilsApi.RequestAsync("star"));
        Assert.Equal("star does not take friend requests.", refused.Message);
        var syncs = starApi.Syncs;
        await WaitForAsync(() => starApi.Syncs > syncs + 1, "the list is read again");
        launcher.ToggleSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(box.IsChecked);
        Screenshot(window, "39-friends-cannot-be-added");

        // Not saved: the settings stay open and say why.
        starApi.Failure = new FriendsException("Your friends cannot be reached right now.");
        box.IsChecked = true;
        await launcher.SaveSettingsCommand.ExecuteAsync(null);
        Assert.True(launcher.IsSettingsOpen);
        Assert.Equal("Your friends cannot be reached right now.", launcher.SettingsMessage);
        Assert.False(starApi.UsersCanAdd);
        starApi.Failure = null;
        launcher.ToggleSettingsCommand.Execute(null);

        // Changed on another computer.
        await starApi.SetUsersCanAddAsync(true);
        await WaitForAsync(() => star.UsersCanAdd, "the launcher follows");
        launcher.ToggleSettingsCommand.Execute(null);
        Assert.True(box.IsChecked);
        Assert.Equal("", launcher.SettingsMessage);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_stays_when_the_API_is_away_and_someone_can_be_blocked()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var elsaApi = api.Person("elsa");
        foreach (var (name, status) in new[] { ("nils", 0), ("tora", 11), ("ivar", -1), ("sigrid", 0) })
        {
            var other = api.Person(name);
            await other.RequestAsync("elsa");
            if (name != "sigrid")
                await elsaApi.AcceptAsync(name);
            if (status >= 0)
                await other.SyncAsync(name == "nils" ? game.Game.Id : null, TimeSpan.FromMinutes(status));
        }
        var (window, _, elsa, _) = await OpenAsync(game, service, elsaApi);
        elsa.ToggleCommand.Execute(null);
        Assert.Equal(["Playing " + game.Game.Name, "Away", "Offline"], elsa.Friends.Select(friend => friend.StatusText));
        Assert.Equal("FRIENDS  2/3", elsa.FriendsTitle);
        Screenshot(window, "35-friends");

        elsaApi.Failure = new FriendsException("Your friends cannot be reached right now.");
        await WaitForAsync(() => elsa.ConnectionText.Length > 0, "the panel says so");
        Assert.Equal(3, elsa.Friends.Count);
        await elsa.Friends[0].OpenChatCommand.ExecuteAsync(null);
        elsa.Chat!.Text = "Are you there?";
        await elsa.Chat.SendCommand.ExecuteAsync(null);
        Assert.Equal(("Are you there?", "Your friends cannot be reached right now."), (elsa.Chat.Text, elsa.Chat.Message));
        elsaApi.Failure = null;
        await WaitForAsync(() => elsa.ConnectionText.Length == 0, "and when it is back");

        await elsa.Friends[0].BlockCommand.ExecuteAsync(null);
        Assert.Null(elsa.Chat);
        Assert.Equal("nils", elsa.Blocked.Single().NorseId);
        await elsa.Blocked.Single().AcceptCommand.ExecuteAsync(null);
        Assert.False(elsa.HasBlocked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Being_added_is_told_on_the_desktop_and_waits_behind_the_bell()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsaApi, nilsApi, toraApi) = (api.Person("elsa"), api.Person("nils"), api.Person("tora"));

        // Two asked while the launcher was closed: told when it opens, and they wait in the list.
        await nilsApi.RequestAsync("elsa");
        await toraApi.RequestAsync("elsa");
        elsaApi.TellUnknown();
        var (window, launcher, elsa, _) = await OpenAsync(game, service, elsaApi);
        var bell = elsa.Notifications;
        Assert.Equal(("You have 2 new notifications", 2), (bell.Notice, bell.Unread));
        Assert.True(window.FindControl<Button>("BellButton")!.IsEffectivelyVisible);
        Screenshot(window, "36-notifications-waiting");

        // Opened: seen, but still marked while the player reads them. The friends panel makes room.
        elsa.ToggleCommand.Execute(null);
        await bell.OpenNoticeCommand.ExecuteAsync(null);
        Assert.True(bell.IsOpen && !elsa.IsOpen);
        Assert.Equal((0, 0, ""), (bell.Unread, elsaApi.UnreadNotifications, bell.Notice));
        Assert.Equal([("tora wants to be your friend", true, true), ("nils wants to be your friend", true, true)], bell.Items.Select(i => (i.Text, i.IsNew, i.CanAnswer)));
        Screenshot(window, "37-notifications");
        await bell.Items[1].AcceptCommand.ExecuteAsync(null);
        Assert.Equal("nils", elsa.Friends.Single().NorseId);
        Assert.Equal("tora wants to be your friend", bell.Items.Single().Text);
        await bell.ToggleCommand.ExecuteAsync(null);
        await bell.ToggleCommand.ExecuteAsync(null);
        Assert.False(bell.Items.Single().IsNew);
        await bell.ToggleCommand.ExecuteAsync(null);
        Assert.Null(window.Popup);

        // The player is in another window: the corner of the screen says it, and clicking goes there.
        elsa.IsWindowActive = false;
        var ivarApi = api.Person("ivar");
        await ivarApi.RequestAsync("elsa");
        await WaitForAsync(() => window.Popup is not null, "it shows on the desktop");
        var popup = window.Popup!;
        Assert.Equal("ivar wants to be your friend", popup.FindControl<TextBlock>("NoticeText")!.Text);
        Assert.False(popup.ShowActivated);
        Screenshot(popup, "38-notification-on-the-desktop");
        popup.FindControl<Button>("OpenButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => window.Popup is null && elsa.IsOpen && elsaApi.UnreadNotifications == 0, "the launcher shows the request");
        Assert.Contains(elsa.Incoming, person => person.NorseId == "ivar");

        // A message too; and it goes by itself.
        elsa.IsWindowActive = false;
        elsa.ToggleCommand.Execute(null);
        bell.NoticeFor = TimeSpan.FromMilliseconds(150);
        await nilsApi.SendAsync("elsa", "Are you there?");
        await WaitForAsync(() => window.Popup is not null, "the message shows on the desktop");
        Assert.Equal("New message from nils", bell.Notice);
        await WaitForAsync(() => window.Popup is null, "and goes by itself");

        // Not wanted on the desktop: the bell still counts.
        launcher.ToggleSettingsCommand.Execute(null);
        launcher.DesktopNotifications = false;
        await launcher.SaveSettingsCommand.ExecuteAsync(null);
        bell.NoticeFor = TimeSpan.FromSeconds(7);
        await api.Person("sigrid").RequestAsync("elsa");
        await WaitForAsync(() => bell.Notice == "sigrid wants to be your friend", "it is told in the launcher");
        Assert.Null(window.Popup);
        Assert.Equal(1, bell.Unread);

        await bell.ClearCommand.ExecuteAsync(null);
        Assert.True(bell.IsEmpty);
        Assert.Equal(3, elsa.Incoming.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_message_pops_and_a_notification_rings_unless_sounds_are_off()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsaApi, nilsApi) = (api.Person("elsa"), api.Person("nils"));
        var heard = new List<LauncherSound>();
        var (window, launcher, elsa, _) = await OpenAsync(game, service, elsaApi, heard.Add);
        Assert.Empty(heard);

        await nilsApi.RequestAsync("elsa");
        await WaitForAsync(() => heard.Count > 0, "the bell rings");
        Assert.Equal([LauncherSound.Notification], heard);

        // The same request is not new at the next turn, and what the player does themself makes no sound.
        await elsa.Incoming.Single().AcceptCommand.ExecuteAsync(null);
        await elsa.SyncAsync();
        Assert.Single(heard);

        await nilsApi.SendAsync("elsa", "Hello");
        await WaitForAsync(() => heard.Count > 1, "the message pops");
        Assert.Equal(LauncherSound.Message, heard[1]);

        // With the conversation open as well, but not for what the player writes.
        elsa.ToggleCommand.Execute(null);
        await elsa.Friends.Single().OpenChatCommand.ExecuteAsync(null);
        await WaitForAsync(() => elsaApi.Unread("nils") == 0, "it has been read");
        await elsa.SyncAsync();
        elsa.Chat!.Text = "Hello yourself";
        await elsa.Chat.SendCommand.ExecuteAsync(null);
        await elsa.SyncAsync();
        Assert.Equal(2, heard.Count);
        await nilsApi.SendAsync("elsa", "Shall we play?");
        await WaitForAsync(() => heard.Count > 2, "it pops in the open conversation");
        Assert.Equal(LauncherSound.Message, heard[2]);

        // On until the player says otherwise, and only when that is saved.
        launcher.ToggleSettingsCommand.Execute(null);
        var wanted = window.FindControl<ToggleSwitch>("SoundsSwitch")!;
        Assert.True(wanted.IsChecked);
        Screenshot(window, "40-settings-sound");
        wanted.IsChecked = false;
        await launcher.SaveSettingsCommand.ExecuteAsync(null);
        await api.Person("tora").RequestAsync("elsa");
        await WaitForAsync(() => elsa.Notifications.Unread == 1, "it is told without a sound");
        Assert.Equal(3, heard.Count);
        launcher.ToggleSettingsCommand.Execute(null);
        Assert.False(wanted.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void The_sounds_are_in_the_launcher()
    {
        foreach (var sound in Enum.GetValues<LauncherSound>())
            Assert.Equal("RIFF", Encoding.ASCII.GetString(SoundPlayer.Read(sound), 0, 4));
        Assert.True(new LauncherSettings().Sounds);
    }
}
