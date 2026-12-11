using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NorseGames.Launcher.Core;
using static NorseGames.Launcher.Tests.ExtrasWindowTests;

namespace NorseGames.Launcher.Tests;

/// <summary>Alone, since the language is the whole program's.</summary>
[CollectionDefinition("Languages", DisableParallelization = true)]
public class LanguageCollection;

/// <summary>That every text the launcher shows has a translation, and that the window takes the longer ones.</summary>
[Collection("Languages")]
public partial class LanguageTests
{
    private static readonly string[] Codes = ["sv", "nb", "da", "de"];

    public static TheoryData<string> Languages => new(Codes);

    [GeneratedRegex(@"\{vm:T '((?:\\'|[^'])*)'")]
    private static partial Regex InMarkup();

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Place();

    /// <summary>The English texts in the launcher's source: what stands in <c>Texts.T("…")</c> and <c>{vm:T '…'}</c>, and the list of those that come from elsewhere.</summary>
    internal static SortedSet<string> TextsInSource([CallerFilePath] string here = "")
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(here))!;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var project in new[] { "NorseGames.Launcher", "NorseGames.Launcher.Core" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*", SearchOption.AllDirectories))
            {
                var place = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
                if (place.Contains("obj") || place.Contains("bin"))
                    continue;
                if (file.EndsWith(".axaml"))
                    found.UnionWith(InMarkup().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value.Replace("\\'", "'")));
                else if (file.EndsWith(".cs"))
                    AddFromCode(File.ReadAllText(file), found);
                else if (Path.GetFileName(file) == "from-elsewhere.txt")
                    found.UnionWith(File.ReadLines(file).Where(line => line.Length > 0 && line[0] != '#'));
            }
        }
        return found;
    }

    /// <summary>Every literal in the first argument of a call, so both sides of a choice count.</summary>
    private static void AddFromCode(string code, SortedSet<string> found)
    {
        const string call = "Texts.T(";
        for (var start = code.IndexOf(call, StringComparison.Ordinal); start >= 0; start = code.IndexOf(call, start + 1, StringComparison.Ordinal))
        {
            var depth = 0;
            for (var i = start + call.Length; i < code.Length; i++)
            {
                if (code[i] == '"')
                {
                    var end = i + 1;
                    while (code[end] != '"')
                        end += code[end] == '\\' ? 2 : 1;
                    found.Add(JsonSerializer.Deserialize<string>(code[i..(end + 1)])!);
                    i = end;
                }
                else if (code[i] is '(' or '[' or '{')
                    depth++;
                else if ((code[i] is ')' or ']' or '}' && depth-- == 0) || (code[i] == ',' && depth == 0))
                    break;
            }
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_text_is_translated(string code)
    {
        var texts = TextsInSource();
        var translated = Texts.Of(code);
        Assert.True(texts.Count > 400, $"only {texts.Count} texts were found in the source");
        string[] missing = [.. texts.Where(text => !translated.TryGetValue(text, out var to) || to.Length == 0)];
        Assert.Empty(missing);
        Assert.Empty(translated.Keys.Except(texts));
        Assert.Empty(translated.Where(pair => !Places(pair.Key).SequenceEqual(Places(pair.Value))).Select(pair => pair.Key));
        Assert.Empty(translated.Where(pair => pair.Key.StartsWith(' ') != pair.Value.StartsWith(' ')).Select(pair => pair.Key));
        return;

        static IEnumerable<string> Places(string text) => Place().Matches(text).Select(match => match.Value).Distinct().Order();
    }

    [Theory]
    [InlineData("en", "Germany")]
    [InlineData("sv", "Tyskland")]
    [InlineData("de", "Deutschland")]
    public void Countries_are_named_in_the_players_language(string code, string germany)
    {
        Texts.Use(code);
        try
        {
            var countries = Country.Load();
            Assert.Equal(germany, countries.Single(country => country.Code == "DE").Name);
            Assert.Equal(countries.Select(country => country.Code).Order(), Country.All.Select(country => country.Code).Order());
        }
        finally
        {
            Texts.Use("en");
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Languages))]
    public async Task The_launcher_speaks_the_players_language(string code)
    {
        Texts.Use(code);
        try
        {
            using var game = new TestGame();
            using var service = new FakeSignInService();
            game.Write("Game.exe", "exe");
            await game.PublishAsync("0.9.0", GamePlatform.Current);
            PublishNews(game);
            var api = new FakeFriends();
            var (elsa, nils) = (api.Person("elsa"), api.Person("nils"));
            await nils.RequestAsync("elsa");
            await elsa.AcceptAsync("nils");
            var down = new ServerStatusViewModel(_ => Task.FromResult<ServerStatus?>(new ServerStatus(ServerState.Maintenance, "")), _ => Task.FromResult(true));
            var open = Open(game, service, elsa, down, canStay: true);
            await open.Launcher.StartAsync();
            open.Launcher.ShowSignInCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-1-sign-in");
            open.Launcher.ShowSignUpCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-2-create-account");
            await SignInAsync(open.Launcher);
            await WaitForAsync(() => open.Launcher.SelectedGame.HasStoreItems && open.Launcher.Friends!.HasFriends);
            await down.RefreshAsync();
            Assert.Equal(Texts.Of(code)["Install"], open.Launcher.SelectedGame.PrimaryText);
            Assert.NotEqual("Install", open.Launcher.SelectedGame.StatusText);
            Screenshot(open.Window, $"lang-{code}-3-game");

            open.Launcher.SelectedGame.ToggleSettingsCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-4-options");
            open.Launcher.SelectedGame.AskUninstallCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-5-uninstall");
            open.Launcher.SelectedGame.ToggleSettingsCommand.Execute(null);

            open.Launcher.Shop.OpenCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-6-shop");
            open.Launcher.SelectedGame.StoreItems[0].GiveCommand.Execute(null);
            await WaitForAsync(() => open.Launcher.IsOrderOpen);
            Screenshot(open.Window, $"lang-{code}-7-gift");
            open.Launcher.Order!.CancelCommand.Execute(null);

            await open.Launcher.ShowAccountCommand.ExecuteAsync(null);
            Screenshot(open.Window, $"lang-{code}-8-account");
            open.Launcher.AccountPage!.BeginCommand.Execute(AccountChange.Delete);
            Screenshot(open.Window, $"lang-{code}-9-delete");
            open.Launcher.AccountPage.CloseCommand.Execute(null);

            open.Launcher.Friends!.ToggleCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-10-friends");
            open.Launcher.Friends.ToggleCommand.Execute(null);
            open.Launcher.ToggleSettingsCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-11-settings");
            open.Launcher.ToggleSettingsCommand.Execute(null);
            open.Launcher.Report!.OpenCommand.Execute(null);
            Screenshot(open.Window, $"lang-{code}-12-report");
            open.Launcher.Report.CloseCommand.Execute(null);
            open.Window.Close();
            Dispatcher.UIThread.RunJobs();
            Screenshot(open.Window, $"lang-{code}-13-close");
        }
        finally
        {
            Texts.Use("en");
        }
    }
}
