using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>The newer parts of the real window: news, the servers' status, time played, uninstalling, account, gifts, invitations, reports.</summary>
public class ExtrasWindowTests
{
    private static readonly HttpClient Http = new();

    internal sealed class FakeAccount : IAccountClient
    {
        public AccountDetails Details { get; set; } = new("elsa", "elsa@example.test", true, new DateTimeOffset(2026, 10, 21, 12, 0, 0, TimeSpan.Zero), false, true, null, [], TwoStepAvailable: true);
        public List<string> Done { get; } = [];

        private Task<AccountDetails> Change(string password, string what, Func<AccountDetails, AccountDetails> change)
        {
            if (password != FakeSignInService.ElsaPassword)
                throw new ApiException("Wrong password.", ApiException.WrongPassword);
            Done.Add(what);
            return Task.FromResult(Details = change(Details));
        }

        public Task<AccountDetails> GetAsync(CancellationToken ct = default) => Task.FromResult(Details);
        public Task<AccountDetails> ChangeNorseIdAsync(string norseId, CancellationToken ct = default) =>
            Change(FakeSignInService.ElsaPassword, "norseid", d => d with { NorseId = norseId, NorseIdChangeableAt = DateTimeOffset.UtcNow.AddDays(30) });
        public Task<AccountDetails> ChangeEmailAsync(string email, string password, CancellationToken ct = default) =>
            Change(password, "email", d => d with { Email = email, EmailVerified = false });
        public Task<AccountDetails> SetTwoStepAsync(bool enabled, string password, CancellationToken ct = default) => Change(password, "twostep", d => d with { TwoStep = enabled });
        public Task SignOutEverywhereAsync(string password, CancellationToken ct = default) => Change(password, "everywhere", d => d);
        public Task DeleteAsync(string password, string norseId, CancellationToken ct = default) => Change(password, "delete " + norseId, d => d);
        public Task<string> GetDataAsync(CancellationToken ct = default) => Task.FromResult("{}");
    }

    internal sealed class FakeReports : IReportClient
    {
        public List<(ProblemReport Report, byte[]? Logs)> Sent { get; } = [];
        public Task<(string Id, bool LogsSent)> SendAsync(ProblemReport report, byte[]? logs, CancellationToken ct = default)
        {
            Sent.Add((report, logs));
            return Task.FromResult(("R-1042", true));
        }
    }

    internal sealed class FakeDesktop : IDesktop
    {
        public bool CanStartWithComputer => true;
        public bool StartsWithComputer { get; set; }
        public bool CanMakeShortcuts => true;
        public List<string> Shortcuts { get; } = [];
        public void CreateShortcut(GameDefinition game, string icon) => Shortcuts.Add(game.Id);
        public void RemoveShortcut(GameDefinition game) => Shortcuts.Remove(game.Id);
    }

    internal sealed class Launched
    {
        public required MainWindow Window { get; init; }
        public required MainViewModel Launcher { get; init; }
        public required LauncherSettings Settings { get; init; }
        public FakeAccount Account { get; init; } = new();
        public FakeReports Reports { get; init; } = new();
        public FakeDesktop Desktop { get; init; } = new();
        public FakeStore Store { get; init; } = new();

        public T Find<T>(string name) where T : Control =>
            Window.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name) ?? throw new InvalidOperationException("There is no " + name);
    }

    internal static Launched Open(TestGame game, FakeSignInService? service = null, IFriendsClient? friends = null, ServerStatusViewModel? servers = null, bool canStay = false)
    {
        var settings = game.Settings();
        var (account, reports, desktop, store) = (new FakeAccount(), new FakeReports(), new FakeDesktop(), new FakeStore());
        var news = new NewsService(() => new FolderUpdateSource(game.PublishDirectory), Path.Combine(game.Root, "news"));
        var signIn = service is null ? null : new AccountService(service.Settings(), new MemoryCredentialStore(), Http, _ => { });
        var launcher = new MainViewModel(settings, new PlaceholderSubscriptionService(), () => { }, games: [game.Game], account: signIn, store: store,
            openBrowser: _ => { }, friends: friends, news: news, servers: servers, accountPage: account, reports: reports, desktop: desktop)
        {
            PaymentPollInterval = TimeSpan.FromMilliseconds(40),
            CanStayByTheClock = canStay,
        };
        if (launcher.Friends is { } list)
            list.PollInterval = list.WatchInterval = TimeSpan.FromMilliseconds(40);
        var window = new MainWindow { DataContext = launcher };
        window.Show();
        return new Launched { Window = window, Launcher = launcher, Settings = settings, Account = account, Reports = reports, Desktop = desktop, Store = store };
    }

    internal static async Task SignInAsync(MainViewModel launcher)
    {
        launcher.ShowSignInCommand.Execute(null);
        launcher.FormEmail = "elsa@example.test";
        launcher.FormPassword = FakeSignInService.ElsaPassword;
        launcher.SubmitAccountFormCommand.Execute(null);
        await WaitForAsync(() => launcher.IsSignedIn || launcher.IsSecondStep);
    }

    internal static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "the launcher did not reach the expected state in time");
    }

    internal static void Screenshot(Window window, string name)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 3; i++)
            Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"));
    }

    internal static void PublishNews(TestGame game)
    {
        var picture = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "NorseGames.Launcher", "Assets", "News", "default.jpg"));
        var name = Convert.ToHexStringLower(SHA256.HashData(picture)) + ".jpg";
        Directory.CreateDirectory(Path.Combine(game.PublishDirectory, "news", "pictures"));
        File.WriteAllBytes(Path.Combine(game.PublishDirectory, "news", "pictures", name), picture);
        File.WriteAllText(Path.Combine(game.PublishDirectory, "news", "vaesen.json"), $$"""
            {"formatVersion":1,"entries":[
              {"id":"vaesen-0.9.0","version":"0.9.0","published":"2026-12-11T15:19:00Z","title":"The people of Gruvbo turn to look at you",
               "summary":"Villagers now walk, turn and look like living people, and the weather is the real weather over Uppland. Pictures and sound fill the wait while a place loads.",
               "items":["Villagers turn on the spot and follow you with their eyes.","Rain stays outside: it no longer falls through the roof of the castle.","A new loading screen each time, with the sound of the place you are going to."],
               "picture":"news/pictures/{{name}}"},
              {"id":"vaesen-0.8.0","version":"0.8.0","published":"2026-12-09T15:19:00Z","title":"Wounds and tests","summary":"Attributes, skills and injuries decide how a mystery goes.","items":["Four attributes and their skills."],"picture":null}]}
            """);
    }

    [AvaloniaFact]
    public async Task The_games_page_says_what_is_new_and_how_the_servers_are()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        await game.PublishAsync("0.9.0", GamePlatform.Current);
        PublishNews(game);
        var told = new ServerStatus(ServerState.Maintenance, "The servers are being updated.", null);
        var servers = new ServerStatusViewModel(_ => Task.FromResult<ServerStatus?>(told), _ => Task.FromResult(true));
        using var service = new FakeSignInService();
        var open = Open(game, service, servers: servers);
        Assert.False(open.Find<NewsCard>("News").IsVisible);

        await open.Launcher.StartAsync();
        await servers.RefreshAsync();
        await SignInAsync(open.Launcher);
        await WaitForAsync(() => open.Launcher.SelectedGame.HasStoreItems);

        Assert.True(open.Find<NewsCard>("News").IsVisible);
        Assert.Equal("The people of Gruvbo turn to look at you", open.Find<TextBlock>("NewsTitle").Text);
        Assert.True(open.Find<Border>("ServerBanner").IsVisible);
        Screenshot(open.Window, "60-news-and-status");

        open.Find<Button>("ReadMoreButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("What's new in Vaesen", open.Find<TextBlock>("NewsPanelTitle").Text);
        Assert.Equal(2, open.Find<ItemsControl>("NewsEntries").ItemCount);
        Screenshot(open.Window, "61-news");
        open.Launcher.CloseNewsCommand.Execute(null);

        told = ServerStatus.Well;
        await servers.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.False(open.Find<Border>("ServerBanner").IsVisible);
        Screenshot(open.Window, "62-news");
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task Time_played_is_kept_and_a_game_is_uninstalled_after_a_question()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var game = new TestGame();
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Path.Combine(game.BuildDirectory, "Game.exe"));
        await game.PublishAsync("0.9.0", GamePlatform.Current);
        var open = Open(game);
        var page = open.Launcher.SelectedGame;
        await page.RefreshAsync();
        Assert.Equal("", page.PlayedText);
        page.PrimaryCommand.Execute(null);
        await WaitForAsync(() => page.State == GameState.Ready);

        open.Settings.For(game.Game).LaunchArguments = "-n 3 127.0.0.1";
        open.Settings.For(game.Game).PlayedSeconds = 3600 * 12;
        await open.Launcher.PlayAsync("vaesen");
        await WaitForAsync(() => page.State == GameState.Running);
        Assert.Contains("Close Vaesen first", await page.JoinAsync("account-1"));
        Assert.False(page.UninstallCommand.CanExecute(null));
        await WaitForAsync(() => page.State == GameState.Ready);
        Assert.InRange(open.Settings.For(game.Game).PlayedSeconds, 3600 * 12 + 1, 3600 * 12 + 30);
        Assert.Equal("Played for 12 hours, last a moment ago", page.PlayedText);

        page.ToggleSettingsCommand.Execute(null);
        page.CreateShortcutCommand.Execute(null);
        Assert.Equal(["vaesen"], open.Desktop.Shortcuts);
        Assert.Equal("Vaesen is on your desktop now.", page.OptionsMessage);
        Screenshot(open.Window, "63-options");
        page.AskUninstallCommand.Execute(null);
        Screenshot(open.Window, "64-uninstall");
        await page.UninstallCommand.ExecuteAsync(null);
        Assert.Equal(GameState.NotInstalled, page.State);
        Assert.Empty(open.Desktop.Shortcuts);
        Assert.False(Directory.Exists(game.InstallDirectory));
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_coming_version_is_fetched_by_itself_and_the_test_version_is_a_choice()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        await game.PublishAsync("0.9.0", GamePlatform.Current);
        var open = Open(game);
        var page = open.Launcher.SelectedGame;
        await page.RefreshAsync();
        page.ToggleSettingsCommand.Execute(null);
        await Task.Delay(200);
        Dispatcher.UIThread.RunJobs();
        Assert.False(page.HasTestVersion);
        page.ToggleSettingsCommand.Execute(null);
        page.PrimaryCommand.Execute(null);
        await WaitForAsync(() => page.State == GameState.Ready);

        game.WriteBytes("Content/new.pak", 300_000, seed: 2);
        await ExtrasTests.PublishForLaterAsync(game, "0.10.0", GamePlatform.Current);
        await page.RefreshAsync();
        await WaitForAsync(() => page.AheadText.EndsWith("and is downloaded already."));
        Assert.Single(Directory.GetFiles(game.Installation.AheadDirectory));
        Screenshot(open.Window, "65-ahead");

        await BuildPublisher.PublishAsync(new PublishOptions
        {
            Game = game.Game, BuildDirectory = game.BuildDirectory, OutputDirectory = game.PublishDirectory, Version = "0.11.0-test1",
            Platform = GamePlatform.Current, Executable = "Game.exe", Channel = "test",
        });
        page.ToggleSettingsCommand.Execute(null);
        await WaitForAsync(() => page.HasTestVersion);
        page.TestVersion = true;
        await page.SaveSettingsCommand.ExecuteAsync(null);
        await WaitForAsync(() => page.State == GameState.UpdateAvailable);
        Assert.Contains("0.11.0-test1", page.StatusText);

        // The test is over: the launcher goes back by itself.
        Directory.Delete(Path.Combine(game.PublishDirectory, "test"), recursive: true);
        await page.RefreshAsync();
        Assert.Equal((GameState.Ready, false), (page.State, open.Settings.For(game.Game).TestVersion));
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task The_player_changes_their_account()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var open = Open(game, service);
        await SignInAsync(open.Launcher);
        var page = open.Launcher.AccountPage!;
        open.Account.Details = open.Account.Details with { LeadsGuilds = [new LedGuild("guild-1", "The Ravens", 3)] };
        await open.Launcher.ShowAccountCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("elsa", open.Find<TextBlock>("AccountNorseId").Text);
        Assert.Equal("You lead The Ravens. Hand it over or close it in the game first.", page.GuildsNote);
        Assert.False(open.Find<Button>("DeleteAccountButton").IsEffectivelyEnabled);
        Assert.True(open.Find<Border>("TwoStepLine").IsVisible);
        Screenshot(open.Window, "66-account");
        // An Auth0 plan without it.
        open.Account.Details = open.Account.Details with { TwoStepAvailable = false };
        await page.LoadCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(open.Find<Border>("TwoStepLine").IsVisible);

        page.BeginCommand.Execute(AccountChange.Email);
        page.Value = "elsa.b@example.test";
        Assert.False(page.SubmitCommand.CanExecute(null));
        page.Password = "not it";
        await page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(("That is not your password.", "", AccountChange.Email), (page.Message, page.Password, page.Change));
        Screenshot(open.Window, "67-account-email");
        page.Password = FakeSignInService.ElsaPassword;
        await page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(("elsa.b@example.test", AccountChange.None), (open.Launcher.AccountEmail, page.Change));
        Assert.Contains("elsa.b@example.test", page.Notice);

        page.BeginCommand.Execute(AccountChange.NorseId);
        page.Value = "elsa-b";
        await page.SubmitCommand.ExecuteAsync(null);
        Assert.False(page.CanChangeNorseId);
        await page.ChangePasswordCommand.ExecuteAsync(null);
        Assert.Equal(["elsa.b@example.test"], service.ResetRequests);

        open.Account.Details = open.Account.Details with { LeadsGuilds = [] };
        await page.LoadCommand.ExecuteAsync(null);
        page.BeginCommand.Execute(AccountChange.Delete);
        page.Value = "elsa-b";
        page.Password = FakeSignInService.ElsaPassword;
        Screenshot(open.Window, "68-account-delete");
        await page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(["email", "norseid", "delete elsa-b"], open.Account.Done);
        Assert.True(open.Launcher.IsSignedOut);
        Assert.False(page.IsOpen || page.IsLoaded);
        Assert.Equal("Your account has been deleted.", open.Launcher.AccountNotice);
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task Signing_in_with_a_second_step()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService { SecondStep = "none" };
        var open = Open(game, service);
        await SignInAsync(open.Launcher);
        Assert.Equal((AccountFormKind.ConnectApp, ""), (open.Launcher.AccountForm, open.Launcher.FormPassword));
        Assert.NotNull(open.Launcher.AppPicture);
        Assert.StartsWith("EN2X KIKP", open.Launcher.AppSecret);
        Screenshot(open.Window, "69-connect-app");

        open.Launcher.FormCode = "000000";
        await open.Launcher.SubmitAccountFormCommand.ExecuteAsync(null);
        Assert.Equal("That code is not right. Enter the one the app shows now.", open.Launcher.FormMessage);
        open.Launcher.FormCode = FakeSignInService.AppCode;
        await open.Launcher.SubmitAccountFormCommand.ExecuteAsync(null);
        Assert.True(open.Launcher.IsSignedIn);
        Assert.Equal(AccountFormKind.RecoveryCodes, open.Launcher.AccountForm);
        Assert.Equal(FakeSignInService.RecoveryCode, open.Find<SelectableTextBlock>("RecoveryText").Text);
        Screenshot(open.Window, "70-recovery-code");
        await open.Launcher.SubmitAccountFormCommand.ExecuteAsync(null);
        Assert.Equal((AccountFormKind.None, ""), (open.Launcher.AccountForm, open.Launcher.RecoveryCodes));

        // Next time only the code.
        await open.Launcher.SignOutCommand.ExecuteAsync(null);
        await SignInAsync(open.Launcher);
        Assert.Equal(AccountFormKind.SecondStep, open.Launcher.AccountForm);
        Screenshot(open.Window, "71-second-step");
        service.TicketExpired = true;
        open.Launcher.FormCode = FakeSignInService.AppCode;
        await open.Launcher.SubmitAccountFormCommand.ExecuteAsync(null);
        Assert.Equal((AccountFormKind.SignIn, "That took too long. Sign in again."), (open.Launcher.AccountForm, open.Launcher.FormMessage));
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task Something_is_bought_for_a_friend_or_as_a_code_and_a_code_is_used()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var api = new FakeFriends();
        var (elsa, nils) = (api.Person("elsa"), api.Person("nils"));
        await nils.RequestAsync("elsa");
        await elsa.AcceptAsync("nils");
        var open = Open(game, service, elsa);
        await SignInAsync(open.Launcher);
        await WaitForAsync(() => open.Launcher.SelectedGame.HasStoreItems && open.Launcher.Friends!.HasFriends);
        open.Launcher.Shop.OpenCommand.Execute(null);
        Screenshot(open.Window, "72-shop");
        var item = open.Launcher.SelectedGame.StoreItems[0];
        Assert.True(item.CanGive);
        Assert.False(open.Launcher.SelectedGame.StoreItems.Single(i => i.IsSubscription).CanGive);

        // To a friend.
        item.GiveCommand.Execute(null);
        await WaitForAsync(() => open.Launcher.IsOrderOpen);
        var order = open.Launcher.Order!;
        Assert.Equal(["Somebody else: give me a code", "nils"], order.Receivers.Select(receiver => receiver.Name));
        order.Receiver = order.Receivers[1];
        order.IsAccepted = true;
        Screenshot(open.Window, "73-gift-order");
        order.ContinueCommand.Execute(null);
        await WaitForAsync(() => item.IsBuying && open.Store.Checkouts.Count == 1);
        open.Store.Pay();
        await WaitForAsync(() => open.Launcher.SelectedGame.StoreItems[0].Notice == "nils has it now.");
        Assert.False(open.Launcher.SelectedGame.StoreItems[0].IsOwned);

        // As a code.
        item = open.Launcher.SelectedGame.StoreItems[0];
        item.GiveCommand.Execute(null);
        await WaitForAsync(() => open.Launcher.IsOrderOpen);
        open.Launcher.Order!.IsAccepted = true;
        open.Launcher.Order.ContinueCommand.Execute(null);
        await WaitForAsync(() => open.Store.Checkouts.Count == 2);
        open.Store.Pay();
        var gifts = open.Launcher.Gifts!;
        await WaitForAsync(() => gifts.IsOpen && gifts.Gifts.Count == 2);
        Assert.Equal(("ABCD-EFGH-JKLM-NPQR", "", "Given to nils  ·  11 December 2026"), (gifts.Gifts[0].Code, gifts.Gifts[1].Code, gifts.Gifts[1].StateText));

        gifts.Code = "WRONG";
        await gifts.RedeemCommand.ExecuteAsync(null);
        Assert.Equal((true, "That code is not right."), (gifts.IsMessageBad, gifts.Message));
        open.Store.Codes["RIGHT"] = "vaesen";
        gifts.Code = " RIGHT ";
        await gifts.RedeemCommand.ExecuteAsync(null);
        Assert.Equal((false, "Vaesen is in your library now."), (gifts.IsMessageBad, gifts.Message));
        await WaitForAsync(() => open.Launcher.SelectedGame.StoreItems[0].IsOwned);
        Screenshot(open.Window, "74-gifts");
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_friends_invitation_shows_and_is_answered()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        game.Write("Game.exe", "exe");
        await game.PublishAsync("0.9.0", GamePlatform.Current);
        var api = new FakeFriends();
        var (elsa, nils) = (api.Person("elsa"), api.Person("nils"));
        await nils.RequestAsync("elsa");
        await elsa.AcceptAsync("nils");
        await nils.SyncAsync("vaesen", TimeSpan.Zero);
        var open = Open(game, service, elsa);
        await open.Launcher.SelectedGame.RefreshAsync();
        await SignInAsync(open.Launcher);
        var friends = open.Launcher.Friends!;
        await WaitForAsync(() => friends.HasFriends);
        Assert.False(friends.Friends.Single().CanJoin || friends.Friends.Single().HasInvited);
        nils.InWorld = true;
        await WaitForAsync(() => friends.Friends.Single().CanJoin);

        await nils.InviteAsync("elsa", "vaesen");
        await WaitForAsync(() => friends.Friends.Single().HasInvited && friends.Notifications.Notice.Length > 0);
        Assert.Equal("nils asks you to join their game", friends.Notifications.Notice);
        Assert.Equal("Come to Vaesen with me!", friends.Friends.Single().InviteText);
        friends.ToggleCommand.Execute(null);
        Screenshot(open.Window, "75-invitation");
        // Not installed: said, and the invitation stays.
        await friends.Friends.Single().JoinCommand.ExecuteAsync(null);
        Assert.Equal((true, "Install Vaesen first, then join your friend."), (friends.IsMessageBad, friends.Message));
        Assert.True(friends.Friends.Single().HasInvited);
        friends.Notifications.ToggleCommand.Execute(null);
        Assert.Equal(("Join", "No thanks", true), (friends.Notifications.Items[0].AcceptText, friends.Notifications.Items[0].DeclineText, friends.Notifications.Items[0].CanAnswer));
        Screenshot(open.Window, "76-invitation-notification");
        await friends.Notifications.Items[0].DeclineCommand.ExecuteAsync(null);
        await WaitForAsync(() => !friends.Friends.Single().HasInvited);

        nils.Give("nils");
        elsa.Give("nils");
        await WaitForAsync(() => friends.Notifications.Items.Any(row => row.Kind == FriendNotification.Gift));
        Assert.Equal("nils has given you something. It is in your library.", friends.Notifications.Items.First(row => row.Kind == FriendNotification.Gift).Text);
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task A_problem_is_reported()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var open = Open(game, service);
        Assert.False(open.Launcher.CanReport);
        await SignInAsync(open.Launcher);
        Assert.True(open.Launcher.CanReport);
        var report = open.Launcher.Report!;
        report.OpenCommand.Execute(null);
        Assert.Equal(["Vaesen", "The launcher"], report.Subjects.Select(subject => subject.Name));
        Assert.False(report.SendCommand.CanExecute(null));
        report.Description = "My horse walks through the bridge at Gruvbo.";
        report.WithLogs = false;
        Screenshot(open.Window, "77-report");
        await report.SendCommand.ExecuteAsync(null);
        Assert.Equal(("vaesen", "My horse walks through the bridge at Gruvbo."), (open.Reports.Sent.Single().Report.GameId, open.Reports.Sent.Single().Report.Description));
        Assert.Equal("Thank you. We got your report. Its number is R-1042.", report.Thanks);
        Screenshot(open.Window, "78-report-sent");
        open.Window.Close();
    }

    [AvaloniaFact]
    public async Task Closing_asks_once_and_then_stays_by_the_clock()
    {
        using var game = new TestGame();
        using var service = new FakeSignInService();
        var open = Open(game, service, canStay: true);
        await SignInAsync(open.Launcher);
        var (away, closed) = (0, false);
        open.Window.WentAway += () => away++;
        open.Window.Closed += (_, _) => closed = true;

        open.Window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(open.Launcher.IsCloseAsked && open.Window.IsVisible);
        Screenshot(open.Window, "79-close-question");
        open.Launcher.AnswerCloseCommand.Execute(true);
        await WaitForAsync(() => away == 1);
        Assert.False(open.Window.IsVisible || closed);
        Assert.True(open.Launcher.IsOutOfSight() && open.Settings.StayByTheClock == true);

        open.Window.ShowAgain();
        Assert.True(open.Window.IsVisible);
        open.Launcher.ToggleSettingsCommand.Execute(null);
        Screenshot(open.Window, "80-settings");
        open.Launcher.StartsWithComputer = true;
        open.Launcher.ClosesToTheClock = false;
        await open.Launcher.SaveSettingsCommand.ExecuteAsync(null);
        Assert.True(open.Desktop.StartsWithComputer);
        open.Window.Close();
        await WaitForAsync(() => closed);
        Assert.Equal(1, away);
    }
}
