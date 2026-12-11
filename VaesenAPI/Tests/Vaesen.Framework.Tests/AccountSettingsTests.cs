using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Tests.Fakes;

namespace Vaesen.Framework.Tests;

/// <summary>A player's own account, as the launcher's account page uses it.</summary>
public sealed class AccountSettingsTests : IAsyncLifetime
{
    private const string Mine = "/api/account";
    private const string Password = FakeIdentityProvider.Password;

    private readonly VaesenApiFactory _factory = new();
    private HttpClient _admin = null!;

    public Task InitializeAsync()
    {
        _admin = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpClient Client, string Id)> PersonAsync(string name)
    {
        var subject = "auth0|" + name;
        _factory.Profiles.Set(subject, name + "@example.test");
        _factory.Identity.Add(subject, name + "@example.test");
        var client = _factory.CreatePlayerClient(subject);
        return (client, (await (await client.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!.Id);
    }

    private static async Task<AccountView> GetAsync(HttpClient client) => (await (await client.GetAsync(Mine)).ReadResultAsync<AccountView>()).Result!;

    private static async Task<string?> CodeAsync(HttpResponseMessage response) => (await response.ReadResultAsync<object>()).ErrorCode;

    private static Task<HttpResponseMessage> RenameAsync(HttpClient client, string norseId) => client.PutAsJsonAsync(Mine + "/norse-id", new { norseId });

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, string norseId, string password = Password) =>
        client.PostAsJsonAsync(Mine + "/delete", new { password, norseId });

    private static async Task MakeFriendsAsync(HttpClient one, string oneId, HttpClient other, string otherName)
    {
        await one.PostAsJsonAsync("/api/friends/requests", new { norseId = otherName });
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsync($"/api/friends/{oneId}/accept", null)).StatusCode);
    }

    private static async Task<FriendsView> FriendsAsync(HttpClient client) =>
        (await (await client.PostAsJsonAsync("/api/friends/sync", new { })).ReadResultAsync<FriendsView>()).Result!;

    private async Task<Guild> GuildAsync(string founderId, string name) =>
        (await (await _admin.PostAsJsonAsync("/api/guilds", new { name, createdByAccountId = founderId })).ReadResultAsync<Guild>()).Result!;

    private async Task<Character> CharacterAsync(string guildId, string accountId, string firstName) =>
        (await (await _admin.PostAsJsonAsync($"/api/guilds/{guildId}/characters", new { firstName, lastName = "Falk", createdByAccountId = accountId })).ReadResultAsync<Character>()).Result!;

    private Task<HttpResponseMessage> JoinGuildAsync(string guildId, string accountId) => _admin.PostAsJsonAsync($"/api/guilds/{guildId}/members", new { accountId });

    [Fact]
    public async Task TheAccount_IsShown_AndNeedsASignIn()
    {
        var (elsa, _) = await PersonAsync("elsa");

        var view = await GetAsync(elsa);

        Assert.Equal(("elsa", "elsa@example.test", true, false, true), (view.NorseId, view.Email, view.EmailVerified, view.TwoStep, view.Managed));
        Assert.Null(view.NorseIdChangeableAt);
        Assert.Empty(view.LeadsGuilds);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.GetAsync(Mine)).StatusCode);
    }

    [Fact]
    public async Task WithoutAccessToTheSignInService_TheAccountIsShown_AndWhatNeedsItIsOff()
    {
        var (elsa, _) = await PersonAsync("elsa");
        _factory.Identity.IsConfigured = false;

        var view = await GetAsync(elsa);

        Assert.Equal((false, "elsa@example.test", true), (view.Managed, view.Email, view.EmailVerified));
        Assert.Equal("not_configured", await CodeAsync(await elsa.PutAsJsonAsync(Mine + "/email", new { email = "new@example.test", password = Password })));
        Assert.Equal("not_configured", await CodeAsync(await elsa.PutAsJsonAsync(Mine + "/two-step", new { enabled = true, password = Password })));
        Assert.Equal("not_configured", await CodeAsync(await DeleteAsync(elsa, "elsa")));
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(elsa, "Elsa-of-Uppsala")).StatusCode);
    }

    [Fact]
    public async Task AnotherNorseId_IsKnownEverywhere_AndTheOldOneIsFree()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        var (olle, _) = await PersonAsync("olle");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");
        await elsa.PostAsJsonAsync("/api/friends/requests", new { norseId = "olle" });
        var guild = await GuildAsync(elsaId, "Lantern Watch");

        var view = (await (await RenameAsync(elsa, "Draugr_Elsa")).ReadResultAsync<AccountView>()).Result!;

        Assert.Equal("Draugr_Elsa", view.NorseId);
        Assert.Equal(_factory.Clock.GetUtcNow().UtcDateTime.AddDays(30), view.NorseIdChangeableAt);
        Assert.Equal("Draugr_Elsa", (await FriendsAsync(nils)).Friends.Single().NorseId);
        var waiting = await FriendsAsync(olle);
        Assert.Equal(("Draugr_Elsa", "Draugr_Elsa"), (waiting.Incoming.Single().NorseId, waiting.Notifications.Single().NorseId));
        var people = (await (await _admin.GetAsync($"/api/guilds/{guild.Id}/people")).ReadResultAsync<GuildPeople>()).Result!;
        Assert.Equal("Draugr_Elsa", people.Members.Single().Username);
        Assert.Equal("nils", (await FriendsAsync(elsa)).Friends.Single().NorseId);

        // Someone else may have the old one at once.
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(nils, "elsa")).StatusCode);
        Assert.Equal(("elsa", nilsId), ((await FriendsAsync(elsa)).Friends.Single().NorseId, (await FriendsAsync(elsa)).Friends.Single().AccountId));
    }

    [Fact]
    public async Task ANorseId_CanBeChangedOnceAMonth_AndNotToSomeoneElses()
    {
        var (elsa, _) = await PersonAsync("elsa");
        await PersonAsync("nils");

        Assert.Equal("invalid", await CodeAsync(await RenameAsync(elsa, "a b")));
        Assert.Equal("username_taken", await CodeAsync(await RenameAsync(elsa, "NILS")));
        Assert.Equal("elsa", (await GetAsync(elsa)).NorseId);

        // The name they have is no change and takes nothing from the month; other capitals are one.
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(elsa, "elsa")).StatusCode);
        Assert.Equal("Elsa", (await (await RenameAsync(elsa, "Elsa")).ReadResultAsync<AccountView>()).Result!.NorseId);
        Assert.Equal("too_soon", await CodeAsync(await RenameAsync(elsa, "elsa3")));
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(elsa, "Elsa")).StatusCode);

        _factory.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(elsa, "elsa3")).StatusCode);
    }

    [Fact]
    public async Task AnotherAddress_TakesThePassword_AndIsUnconfirmed()
    {
        var (elsa, _) = await PersonAsync("elsa");
        await PersonAsync("nils");
        Task<HttpResponseMessage> Change(string email, string password) => elsa.PutAsJsonAsync(Mine + "/email", new { email, password });

        Assert.Equal("invalid", await CodeAsync(await Change("no address", Password)));
        Assert.Equal("wrong_password", await CodeAsync(await Change("elsa@new.test", "guess")));
        Assert.Equal("email_taken", await CodeAsync(await Change("Nils@example.test", Password)));
        Assert.Equal("elsa@example.test", (await GetAsync(elsa)).Email);

        var view = (await (await Change("elsa@new.test", Password)).ReadResultAsync<AccountView>()).Result!;

        Assert.Equal(("elsa@new.test", false), (view.Email, view.EmailVerified));
        Assert.Equal("elsa@new.test", (await (await elsa.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!.Email);
        Assert.Equal("invalid", await CodeAsync(await Change("elsa@new.test", Password)));
    }

    [Fact]
    public async Task TwoStep_AndSigningOutEverywhere_TakeThePassword()
    {
        var (elsa, _) = await PersonAsync("elsa");
        Task<HttpResponseMessage> Set(bool enabled, string password) => elsa.PutAsJsonAsync(Mine + "/two-step", new { enabled, password });

        Assert.Equal("wrong_password", await CodeAsync(await Set(true, "guess")));
        Assert.True((await (await Set(true, Password)).ReadResultAsync<AccountView>()).Result!.TwoStep);
        Assert.True(_factory.Identity.Users["auth0|elsa"].TwoStep);
        Assert.False((await (await Set(false, Password)).ReadResultAsync<AccountView>()).Result!.TwoStep);

        Assert.Equal("wrong_password", await CodeAsync(await elsa.PostAsJsonAsync(Mine + "/sign-out-everywhere", new { password = "guess" })));
        Assert.Empty(_factory.Identity.SignedOut);
        Assert.True((await (await elsa.PostAsJsonAsync(Mine + "/sign-out-everywhere", new { password = Password })).ReadResultAsync<bool>()).Result);
        Assert.Equal(["auth0|elsa"], _factory.Identity.SignedOut);
    }

    [Fact]
    public async Task WhereTheSignInHasNoSecondStep_ItCannotBeTurnedOn_OnlyOff()
    {
        var (elsa, _) = await PersonAsync("elsa");
        Assert.True((await GetAsync(elsa)).TwoStepAvailable);
        _factory.Identity.HasTwoStep = false;

        var view = await GetAsync(elsa);

        Assert.Equal((true, false), (view.Managed, view.TwoStepAvailable));
        Assert.Equal("not_configured", await CodeAsync(await elsa.PutAsJsonAsync(Mine + "/two-step", new { enabled = true, password = Password })));
        Assert.False(_factory.Identity.Users["auth0|elsa"].TwoStep);
        Assert.Equal(HttpStatusCode.OK, (await elsa.PutAsJsonAsync(Mine + "/two-step", new { enabled = false, password = Password })).StatusCode);
    }

    [Fact]
    public async Task PasswordsCannotBeGuessed_ByTryingMany_OnAnyOfTheRoutes()
    {
        var (elsa, _) = await PersonAsync("elsa");
        for (var i = 0; i < AccountLimits.PasswordsPerWindow; i++)
        {
            Assert.Equal("wrong_password", await CodeAsync(i % 2 == 0
                ? await DeleteAsync(elsa, "elsa", "guess " + i)
                : await elsa.PostAsJsonAsync(Mine + "/sign-out-everywhere", new { password = "guess " + i })));
        }

        var refused = await DeleteAsync(elsa, "elsa");

        Assert.Equal((HttpStatusCode.TooManyRequests, "too_many_tries"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(HttpStatusCode.OK, (await elsa.GetAsync(Mine)).StatusCode);
    }

    [Fact]
    public async Task Deleting_IsRefused_WithoutTheName_OrWhileLeadingOthers()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (_, nilsId) = await PersonAsync("nils");
        var guild = await GuildAsync(elsaId, "Lantern Watch");
        await JoinGuildAsync(guild.Id, nilsId);

        Assert.Equal("invalid", await CodeAsync(await DeleteAsync(elsa, "nils")));
        Assert.Equal("leads_guilds", await CodeAsync(await DeleteAsync(elsa, "elsa")));
        var led = (await GetAsync(elsa)).LeadsGuilds.Single();
        Assert.Equal((guild.Id, "Lantern Watch", 2), (led.Id, led.Name, led.Members));

        await _admin.PutAsJsonAsync($"/api/guilds/{guild.Id}/guild-master", new { accountId = nilsId, byAccountId = elsaId });
        Assert.Empty((await GetAsync(elsa)).LeadsGuilds);
    }

    [Fact]
    public async Task Deleting_LeavesNothingOfThePerson_ButWhatTheyPaid()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");
        await elsa.PostAsJsonAsync($"/api/friends/{nilsId}/messages", new { text = "A secret" });
        await nils.PostAsJsonAsync($"/api/friends/{elsaId}/messages", new { text = "Another secret" });
        var alone = await GuildAsync(elsaId, "Alone");
        await CharacterAsync(alone.Id, elsaId, "Ylva");
        var shared = await GuildAsync(nilsId, "Shared");
        await JoinGuildAsync(shared.Id, elsaId);
        var hers = await CharacterAsync(shared.Id, elsaId, "Asa");
        var his = await CharacterAsync(shared.Id, nilsId, "Bo");
        await elsa.PostAsJsonAsync("/api/support/reports", new { gameId = "vaesen", description = "It broke", hasLogs = true });
        await elsa.PostAsJsonAsync("/api/store/checkout", new { productId = "vaesen", acceptedTerms = "draft-2" });
        _factory.Payments.Pay(_factory.Payments.LastCheckoutId);
        await elsa.PostAsJsonAsync("/api/store/checkout", new { productId = "vaesen-yearly", acceptedTerms = "draft-2" });
        var subscription = _factory.Payments.Subscribe(_factory.Payments.LastCheckoutId, _factory.Clock.GetUtcNow());

        var deleted = await DeleteAsync(elsa, "Elsa");

        Assert.True((await deleted.ReadResultAsync<bool>()).Result);
        Assert.False(_factory.Payments.Subscriptions[subscription].Running);
        Assert.DoesNotContain("auth0|elsa", _factory.Identity.Users.Keys);
        Assert.Empty(_factory.Reports.Reports);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync($"/api/guilds/{alone.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync($"/api/characters/{hers.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync($"/api/characters/{his.Id}")).StatusCode);
        Assert.Equal([nilsId], (await (await _admin.GetAsync($"/api/guilds/{shared.Id}")).ReadResultAsync<Guild>()).Result!.MemberAccountIds);
        var left = await FriendsAsync(nils);
        Assert.Empty(left.Friends);
        Assert.Empty(left.Notifications);

        var everything = _factory.Database.Everything();
        Assert.DoesNotContain(everything, item => item.Contains("secret", StringComparison.Ordinal)
            || item.Contains("elsa", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["Character", "Guild", "Purchase"], everything.Where(i => i.Contains(elsaId, StringComparison.Ordinal)).Select(i => i.Split(' ')[0]).Distinct().Order());

        // A token from before makes no new account, and the name is free.
        Assert.Equal(HttpStatusCode.Conflict, (await elsa.PostAsync("/api/identity/sign-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(nils, "elsa")).StatusCode);
    }

    [Fact]
    public async Task Deleting_StopsBeforeAnythingIsGone_WhenTheSubscriptionCannotBeEnded()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var guild = await GuildAsync(elsaId, "Alone");
        await elsa.PostAsJsonAsync("/api/store/checkout", new { productId = "vaesen", acceptedTerms = "draft-2" });
        _factory.Payments.Failure = new PaymentException("Down.");

        Assert.Equal("payment_failed", await CodeAsync(await DeleteAsync(elsa, "elsa")));

        _factory.Payments.Failure = null;
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync($"/api/guilds/{guild.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await elsa.PostAsync("/api/identity/sign-in", null)).StatusCode);
    }

    [Fact]
    public async Task Deleting_ThatStoppedHalfWay_GoesOnWhenAskedAgain_AlsoWhenTheSignInIsGone()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        await GuildAsync(elsaId, "Alone");
        _factory.Identity.FailingCall = nameof(IIdentityProvider.DeleteUserAsync);

        Assert.Equal("sign_in_unavailable", await CodeAsync(await DeleteAsync(elsa, "elsa")));

        // Nothing but finishing it can be done with the account.
        Assert.Equal("account_deleted", await CodeAsync(await elsa.PostAsJsonAsync("/api/friends/sync", new { })));
        Assert.Equal("elsa", (await GetAsync(elsa)).NorseId);

        // As if it had stopped a step later: the sign-in is gone, the account is not.
        _factory.Identity.FailingCall = null;
        _factory.Identity.Users.Clear();
        Assert.True((await (await DeleteAsync(elsa, "elsa", "")).ReadResultAsync<bool>()).Result);
        Assert.Null(await _factory.Services.GetRequiredService<IAccountStore>().GetAsync(elsaId));
    }

    [Fact]
    public async Task ACharacterAnotherMemberIsPlaying_StaysWithTheGuild()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (_, nilsId) = await PersonAsync("nils");
        var shared = await GuildAsync(nilsId, "Shared");
        await JoinGuildAsync(shared.Id, elsaId);
        var character = await CharacterAsync(shared.Id, elsaId, "Asa");
        await _admin.PutAsJsonAsync($"/api/guilds/{shared.Id}/characters/{character.Id}/player", new { accountId = nilsId });

        Assert.True((await (await DeleteAsync(elsa, "elsa")).ReadResultAsync<bool>()).Result);

        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync($"/api/characters/{character.Id}")).StatusCode);
    }

    [Fact]
    public async Task TheData_HasWhatIsKept_AndOthersOnlyByName()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        var (nils, nilsId) = await PersonAsync("nils");
        await MakeFriendsAsync(elsa, elsaId, nils, "nils");
        await elsa.PostAsJsonAsync($"/api/friends/{nilsId}/messages", new { text = "Hello" });
        var guild = await GuildAsync(elsaId, "Lantern Watch");
        await CharacterAsync(guild.Id, elsaId, "Ylva");
        await elsa.PostAsJsonAsync("/api/support/reports", new { gameId = "vaesen", description = "It broke" });

        var data = (await (await elsa.GetAsync(Mine + "/data")).ReadResultAsync<AccountData>()).Result!;

        Assert.Equal((elsaId, "elsa@example.test"), (data.Account.Id, data.Account.Email));
        Assert.Equal("Guild master", data.Guilds.Single().Role);
        Assert.Equal("Ylva Falk", data.Characters.Single().Name);
        Assert.Equal(("nils", "Hello", true), (data.Friends.Single().NorseId, data.Friends.Single().Messages.Single().Text, data.Friends.Single().Messages.Single().Mine));
        Assert.Equal("It broke", data.ProblemReports.Single().Description);
    }

    [Fact]
    public async Task AReport_IsKept_AndGetsAnAddressForItsLogs()
    {
        var (elsa, elsaId) = await PersonAsync("elsa");
        Task<HttpResponseMessage> Report(string description, bool hasLogs) => elsa.PostAsJsonAsync("/api/support/reports",
            new { gameId = "vaesen", gameVersion = "0.9.0", launcherVersion = "0.10.0", platform = "Win64", description, hasLogs });

        var sent = (await (await Report("It broke", true)).ReadResultAsync<ProblemReportView>()).Result!;

        Assert.Equal($"https://reports.test/{sent.Id}/logs.zip", sent.UploadUrl);
        var kept = _factory.Reports.Reports[sent.Id];
        Assert.Equal((elsaId, "vaesen", "0.9.0", "Win64", "It broke", true), (kept.AccountId, kept.GameId, kept.GameVersion, kept.Platform, kept.Description, kept.HasLogs));
        Assert.Null((await (await Report("No logs", false)).ReadResultAsync<ProblemReportView>()).Result!.UploadUrl);
        Assert.Equal("invalid", await CodeAsync(await Report(" ", false)));

        _factory.Reports.IsConfigured = false;
        var kept2 = (await (await Report("Nowhere to put it", true)).ReadResultAsync<ProblemReportView>()).Result!;
        Assert.Null(kept2.UploadUrl);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.PostAsJsonAsync("/api/support/reports", new { description = "x" })).StatusCode);
    }
}
