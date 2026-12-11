using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>News, status, uninstalling, coming versions, one launcher at a time, reports and the account at the API.</summary>
public sealed class ExtrasTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "norse-games-launcher-tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Host => Directory.CreateDirectory(Path.Combine(_root, "host")).FullName;
    private NewsService News(string? host = null) => new(() => new FolderUpdateSource(host ?? Host), Path.Combine(_root, "kept"));

    private static void Put(string root, string path, byte[] content)
    {
        var full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    private static void Put(string root, string path, string content) => Put(root, path, Encoding.UTF8.GetBytes(content));

    [Fact]
    public async Task News_are_read_newest_first_in_the_players_language_and_kept_for_next_time()
    {
        Put(Host, "news/vaesen.json", """
            {"formatVersion":1,"entries":[
              {"id":"a","version":"0.8.0","published":"2026-12-01T10:00:00Z","title":"Old","summary":"Before.","items":null,"picture":null},
              {"id":"b","version":"0.9.0","published":"2026-12-11T10:00:00Z","title":"New","summary":"Now.","items":["One"],"picture":null,
               "translations":{"sv":{"title":"Nytt","summary":"Nu.","items":["Ett"]}}},
              {"id":"c","version":"0.9.1","published":"2026-12-12T10:00:00Z","title":"","summary":"No title."}]}
            """);
        var news = News();
        Assert.Empty(news.LoadCached("vaesen"));

        var entries = (await news.FetchAsync("vaesen"))!;

        Assert.Equal(["b", "a"], entries.Select(entry => entry.Id));
        Assert.Equal(("Nytt", "Nu."), (entries[0].In("sv").Title, entries[0].In("sv").Summary));
        Assert.Equal("New", entries[0].In("de").Title);
        Assert.Equal("Old", entries[1].In("sv").Title);
        Assert.Equal(["b", "a"], News().LoadCached("vaesen").Select(entry => entry.Id));

        // No file is no news; a file that cannot be read says nothing, and what was shown stays.
        Assert.Empty((await news.FetchAsync("ragnarok"))!);
        Put(Host, "news/vaesen.json", "<html>");
        Assert.Null(await news.FetchAsync("vaesen"));
    }

    [Fact]
    public async Task A_news_picture_is_only_taken_when_it_is_what_its_name_says()
    {
        var picture = new byte[] { 1, 2, 3 };
        var sha = Convert.ToHexStringLower(SHA256.HashData(picture));
        Put(Host, $"news/pictures/{sha}.jpg", picture);
        Put(Host, $"news/pictures/{new string('a', 64)}.jpg", picture);
        NewsEntry With(string? path) => new("a", "1", DateTimeOffset.UtcNow, "T", "S", Picture: path);
        var news = News();

        Assert.Equal(picture, await news.GetPictureAsync(With($"news/pictures/{sha}.jpg")));
        Assert.Null(await news.GetPictureAsync(With($"news/pictures/{new string('a', 64)}.jpg")));
        Assert.Null(await news.GetPictureAsync(With("news/pictures/../../secret.jpg")));
        Assert.Null(await news.GetPictureAsync(With($"news/pictures/{sha}.exe")));
        Assert.Null(await news.GetPictureAsync(With(null)));
    }

    [Theory]
    [InlineData("""{"formatVersion":1,"state":"maintenance","message":"Back soon.","until":null,"translations":{"sv":"Strax tillbaka."}}""", ServerState.Maintenance, "Strax tillbaka.")]
    [InlineData("""{"formatVersion":1,"state":"down","message":"Broken."}""", ServerState.Down, "Broken.")]
    [InlineData("""{"formatVersion":1,"state":"ok","message":""}""", ServerState.Ok, "")]
    [InlineData("""{"formatVersion":1,"state":"something-new","message":"?"}""", ServerState.Ok, "")]
    [InlineData("<html>", ServerState.Ok, "")]
    [InlineData(null, ServerState.Ok, "")]
    public async Task The_status_is_what_the_host_says(string? file, ServerState state, string inSwedish)
    {
        if (file is not null)
            Put(Host, "status.json", file);
        var status = (await News().GetStatusAsync())!;
        Assert.Equal((state, inSwedish), (status.State, status.In("sv")));
    }

    [Fact]
    public async Task Servers_that_do_not_answer_are_told_of_the_second_time_and_not_when_the_player_has_no_connection()
    {
        ServerStatus? told = ServerStatus.Well;
        var there = false;
        var servers = new ServerStatusViewModel(_ => Task.FromResult<ServerStatus?>(told), _ => Task.FromResult(there));
        await servers.RefreshAsync();
        Assert.False(servers.IsShown);
        await servers.RefreshAsync();
        Assert.True(servers is { IsShown: true, IsDown: true });
        there = true;
        await servers.RefreshAsync();
        Assert.False(servers.IsShown);

        told = null;
        there = false;
        await servers.RefreshAsync();
        await servers.RefreshAsync();
        await servers.RefreshAsync();
        Assert.False(servers.IsShown);

        told = new ServerStatus(ServerState.Maintenance, "", DateTimeOffset.UtcNow.AddHours(2));
        await servers.RefreshAsync();
        Assert.StartsWith("The servers are down for maintenance. Expected back ", servers.Text);
        Assert.False(servers.IsDown);
    }

    [Fact]
    public async Task Uninstalling_takes_the_games_files_and_leaves_the_players_own()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.Write("Content/Paks/a.pak", "a");
        game.Write("Content/Movies/b.mp4", "b");
        await game.Updater().UpdateAsync(await game.PublishAsync("0.4.0"));
        File.SetAttributes(Path.Combine(game.InstallDirectory, "Content", "Paks", "a.pak"), FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(game.InstallDirectory, "Content", "Movies", "mine.mp4"), "holiday");

        game.Installation.Uninstall();

        Assert.Equal([Path.Combine(game.InstallDirectory, "Content", "Movies", "mine.mp4")], Directory.GetFiles(game.InstallDirectory, "*", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(game.InstallDirectory, "Content", "Paks")));
        Assert.Null(game.Installation.LoadManifest());
        Assert.Throws<InvalidOperationException>(game.Installation.Uninstall);
    }

    /// <summary>Uploads a version as ReleaseClient does with a release date: everything but making it the current one.</summary>
    internal static async Task PublishForLaterAsync(TestGame game, string version, string platform)
    {
        var current = Path.Combine(game.PublishDirectory, "live", platform, "manifest.json");
        var now = await File.ReadAllBytesAsync(current);
        await game.PublishAsync(version, platform);
        await File.WriteAllBytesAsync(current, now);
        await File.WriteAllTextAsync(Path.Combine(game.PublishDirectory, "live", platform, "upcoming.json"),
            JsonSerializer.Serialize(new { formatVersion = 1, version, releaseAt = DateTimeOffset.UtcNow.AddDays(1) }));
    }

    [Fact]
    public async Task A_coming_version_is_downloaded_ahead_and_the_update_needs_no_more()
    {
        using var game = new TestGame();
        game.Write("Game.exe", "exe");
        game.WriteBytes("Content/old.pak", 200_000, seed: 1);
        await game.Updater().UpdateAsync(await game.PublishAsync("0.4.0"));
        Assert.Null(await game.Updater().FindUpcomingAsync());

        game.WriteBytes("Content/new.pak", 300_000, seed: 2);
        game.WriteBytes("Content/same-again.pak", 300_000, seed: 2);
        await PublishForLaterAsync(game, "0.5.0", GamePlatform.Win64);
        var upcoming = (await game.Updater().FindUpcomingAsync())!;
        Assert.Equal("0.5.0", upcoming.Version);
        await game.Updater().FetchAheadAsync(upcoming);

        // The game is as it was, and the same file was fetched once.
        Assert.Equal("0.4.0", game.Installation.LoadManifest()!.Version);
        Assert.False(File.Exists(Path.Combine(game.InstallDirectory, "Content", "new.pak")));
        Assert.Single(Directory.GetFiles(game.Installation.AheadDirectory));

        // Out. The host has lost the file: only what was fetched ahead can make this work.
        var remote = await game.PublishAsync("0.5.0");
        var sha = remote.Files.Single(file => file.Path == "Content/new.pak").Sha256;
        File.Delete(Path.Combine(game.PublishDirectory, UpdateSource.ObjectPath(sha)));
        await game.Updater().UpdateAsync(remote);

        Assert.Equal("0.5.0", game.Installation.LoadManifest()!.Version);
        Assert.Equal(300_000, new FileInfo(Path.Combine(game.InstallDirectory, "Content", "same-again.pak")).Length);
        Assert.False(Directory.Exists(game.Installation.AheadDirectory));
        Assert.Null(await game.Updater().FindUpcomingAsync());
    }

    [Fact]
    public async Task A_second_launcher_hands_over_to_the_first_and_one_for_other_servers_does_not()
    {
        using var first = SingleInstance.Claim(_root, "live", [], TimeSpan.FromSeconds(5))!;
        var opened = new TaskCompletionSource<string[]>();
        first.Opened += arguments => opened.TrySetResult(arguments);

        Assert.Null(await Task.Run(() => SingleInstance.Claim(_root, "live", ["--play", "vaesen"], TimeSpan.FromSeconds(5))));
        var arguments = await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("vaesen", LauncherArguments.GameToPlay(arguments));

        using (var other = SingleInstance.Claim(_root, "test", [], TimeSpan.FromSeconds(1)))
            Assert.NotNull(other);

        // The first gives up its place: the next takes it.
        first.Dispose();
        using var next = SingleInstance.Claim(_root, "live", [], TimeSpan.FromSeconds(5));
        Assert.NotNull(next);
    }

    [Fact]
    public void Logs_lose_what_is_nobodys_business()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = ReportLogs.Clean($"Opened {home}{Path.DirectorySeparatorChar}thing for elsa.b@example.test with eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJhIn0.c2ln and Authorization: Bearer abcdef123456 password=hunter22");
        foreach (var secret in new[] { home, "elsa.b", "eyJ", "abcdef123456", "hunter22" })
            Assert.DoesNotContain(secret, text);
        Assert.Contains("[home]", text);
    }

    [Fact]
    public void The_zip_has_the_logs_and_no_memory_dump()
    {
        Put(_root, "launcher/launcher.log", "opened");
        Put(_root, "Saved/Logs/VaesenReport.log", "world");
        Put(_root, "Saved/Crashes/1/CrashContext.runtime-xml", "<a/>");
        Put(_root, "Saved/Crashes/1/UEMinidump.dmp", "memory");
        var zip = ReportLogs.Collect(Path.Combine(_root, "launcher"), [Path.Combine(_root, "Saved", "Logs"), Path.Combine(_root, "Saved", "Crashes")])!;
        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.Equal(["game/Crashes/1/CrashContext.runtime-xml", "game/Logs/VaesenReport.log", "launcher/launcher.log"], archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        Assert.Null(ReportLogs.Collect(null, []));
    }

    private sealed class StubApi(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<(string Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(($"{request.Method} {request.RequestUri}", request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            var (status, body) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (ApiClient Api, StubApi Stub, HttpClient Http) Api(Func<HttpRequestMessage, (HttpStatusCode, string)> answer)
    {
        var stub = new StubApi(answer);
        var http = new HttpClient(stub);
        return (new ApiClient(new StoreSettings { ApiUrl = new Uri("https://api.test/") }, http, _ => Task.FromResult<string?>("token-1")), stub, http);
    }

    [Fact]
    public async Task The_account_is_read_and_changed_as_the_contract_says()
    {
        var (api, stub, _) = Api(request => request.RequestUri!.AbsolutePath.EndsWith("/email")
            ? (HttpStatusCode.Forbidden, """{"success":false,"errorMessage":"Wrong password.","errorCode":"wrong_password"}""")
            : request.RequestUri.AbsolutePath.EndsWith("/delete")
                ? (HttpStatusCode.OK, """{"success":true,"result":true}""")
                : (HttpStatusCode.OK, """
                    {"success":true,"result":{"norseId":"elsa","email":"elsa@example.test","emailVerified":true,"createdAt":"2026-12-01T10:00:00Z","twoStep":false,"managed":true,
                     "norseIdChangeableAt":null,"leadsGuilds":[{"id":"guild-1","name":"The Ravens","members":3}]}}
                    """));
        var account = new AccountClient(api);

        var details = await account.GetAsync();
        Assert.Equal(("elsa", true, "The Ravens"), (details.NorseId, details.Managed, details.LeadsGuilds!.Single().Name));
        await account.ChangeNorseIdAsync("elsa-b");
        Assert.Equal(ApiException.WrongPassword, (await Assert.ThrowsAsync<ApiException>(() => account.ChangeEmailAsync("new@example.test", "no"))).Code);
        await account.SetTwoStepAsync(true, "birches");
        await account.DeleteAsync("birches", "elsa");
        Assert.Equal(
            [
                ("GET https://api.test/api/account", ""),
                ("PUT https://api.test/api/account/norse-id", """{"norseId":"elsa-b"}"""),
                ("PUT https://api.test/api/account/email", """{"email":"new@example.test","password":"no"}"""),
                ("PUT https://api.test/api/account/two-step", """{"enabled":true,"password":"birches"}"""),
                ("POST https://api.test/api/account/delete", """{"password":"birches","norseId":"elsa"}"""),
            ], stub.Requests);
    }

    [Fact]
    public async Task A_report_counts_also_when_its_logs_do_not_get_through()
    {
        var (api, stub, http) = Api(request => request.Method == HttpMethod.Put
            ? (HttpStatusCode.Forbidden, "")
            : (HttpStatusCode.OK, """{"success":true,"result":{"id":"report-7","uploadUrl":"https://files.test/logs.zip"}}"""));
        var report = new ProblemReport("vaesen", "0.9.0", "0.10.0", "Win64", "It stops at the bridge.");

        Assert.Equal(("report-7", false), await new ReportClient(api, http).SendAsync(report, [1, 2]));
        Assert.Equal(["POST https://api.test/api/support/reports", "PUT https://files.test/logs.zip"], stub.Requests.Select(request => request.Request));
        Assert.Contains("\"hasLogs\":true", stub.Requests[0].Body);
    }

    [Fact]
    public void A_shortcut_starts_the_game_and_starting_with_Windows_is_quiet()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var key = @"Software\NorseGamesLauncherTests\" + Guid.NewGuid().ToString("N");
        var launcher = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var desktop = new WindowsDesktop(launcher, key, _root);
        try
        {
            Assert.False(desktop.StartsWithComputer);
            desktop.StartsWithComputer = true;
            Assert.True(desktop.StartsWithComputer);
            using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)!)
                Assert.Equal($"\"{launcher}\" --quiet", run.GetValue("Norse Launcher"));
            desktop.StartsWithComputer = false;
            Assert.False(desktop.StartsWithComputer);

            var game = LegacyVaesenLauncher.Game;
            desktop.CreateShortcut(game, launcher);
            var shortcut = Path.Combine(_root, "Vaesen.lnk");
            Assert.Equal(launcher, LauncherInstaller.ShortcutTarget(shortcut), ignoreCase: true);
            desktop.RemoveShortcut(game);
            Assert.False(File.Exists(shortcut));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\NorseGamesLauncherTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public async Task An_account_with_a_second_step_connects_an_app_and_then_asks_for_its_code()
    {
        using var service = new FakeSignInService { SecondStep = "none" };
        using var http = new HttpClient();
        AccountService Account() => new(service.Settings(), new MemoryCredentialStore(), http, _ => { });

        var first = Account();
        var asked = await Assert.ThrowsAsync<SignInException>(() => first.SignInWithPasswordAsync("elsa@example.test", FakeSignInService.ElsaPassword));
        Assert.Equal(SignInException.SecondStep, asked.Code);
        var setup = (await first.PrepareSecondStepAsync())!;
        Assert.StartsWith("otpauth://", setup.Address);
        Assert.Equal([FakeSignInService.RecoveryCode], setup.RecoveryCodes);
        await Assert.ThrowsAsync<SignInException>(() => first.FinishSecondStepAsync("111 111"));
        Assert.Equal("Elsa Bergman", (await first.FinishSecondStepAsync("246 810")).Name);

        var second = Account();
        await Assert.ThrowsAsync<SignInException>(() => second.SignInWithPasswordAsync("elsa@example.test", FakeSignInService.ElsaPassword));
        Assert.Null(await second.PrepareSecondStepAsync());
        await second.FinishSecondStepAsync(FakeSignInService.RecoveryCode.ToLowerInvariant());
        Assert.Equal("THENEXT24CHARACTERSTOKEEP", second.NewRecoveryCode);

        var slow = Account();
        await Assert.ThrowsAsync<SignInException>(() => slow.SignInWithPasswordAsync("elsa@example.test", FakeSignInService.ElsaPassword));
        service.TicketExpired = true;
        Assert.Equal(SignInException.StartAgain, (await Assert.ThrowsAsync<SignInException>(() => slow.FinishSecondStepAsync("246810"))).Code);
    }
}
