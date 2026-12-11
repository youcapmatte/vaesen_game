using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests;

public class FriendsTests
{
    private const string Friends = "/api/friends";

    /// <summary>Someone signed in, whose NorseID is the first part of their address.</summary>
    private static async Task<(HttpClient Client, string Id)> PersonAsync(VaesenApiFactory factory, string name)
    {
        var subject = "auth0|" + name;
        factory.Profiles.Set(subject, name + "@example.test");
        var client = factory.CreatePlayerClient(subject);
        var account = (await (await client.PostAsync("/api/identity/sign-in", null)).ReadResultAsync<Account>()).Result!;
        Assert.Equal(name, account.Username);
        return (client, account.Id);
    }

    private static async Task<FriendsView> SyncAsync(HttpClient client, string? playing = null, double idleSeconds = 0) =>
        (await (await client.PostAsJsonAsync($"{Friends}/sync", new { playing, idleSeconds })).ReadResultAsync<FriendsView>()).Result!;

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, string norseId) =>
        client.PostAsJsonAsync($"{Friends}/requests", new { norseId });

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string to, string text) =>
        client.PostAsJsonAsync($"{Friends}/{to}/messages", new { text });

    private static async Task<IReadOnlyList<ChatMessageView>> MessagesAsync(HttpClient client, string with, string query = "") =>
        (await (await client.GetAsync($"{Friends}/{with}/messages{query}")).ReadResultAsync<List<ChatMessageView>>()).Result!;

    private static async Task MakeFriendsAsync(HttpClient one, HttpClient other, string otherName, string oneId)
    {
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(one, otherName)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsync($"{Friends}/{oneId}/accept", null)).StatusCode);
    }

    [Fact]
    public async Task ARequest_IsSeenByBoth_AndAccepted_MakesThemFriends()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");

        var asked = (await (await AskAsync(elsa, "NILS")).ReadResultAsync<FriendsView>()).Result!;

        Assert.Equal("elsa", asked.NorseId);
        Assert.Equal((nilsId, "nils"), (asked.Outgoing.Single().AccountId, asked.Outgoing.Single().NorseId));
        var waiting = await SyncAsync(nils);
        Assert.Equal((elsaId, "elsa"), (waiting.Incoming.Single().AccountId, waiting.Incoming.Single().NorseId));
        Assert.Empty(waiting.Friends);

        // Whoever asked cannot answer for the other.
        Assert.Equal(HttpStatusCode.NotFound, (await elsa.PostAsync($"{Friends}/{nilsId}/accept", null)).StatusCode);

        var accepted = (await (await nils.PostAsync($"{Friends}/{elsaId}/accept", null)).ReadResultAsync<FriendsView>()).Result!;
        Assert.Equal("elsa", accepted.Friends.Single().NorseId);
        Assert.Empty(accepted.Incoming);
        var view = await SyncAsync(elsa);
        Assert.Equal("nils", view.Friends.Single().NorseId);
        Assert.Empty(view.Outgoing);
    }

    [Fact]
    public async Task AskingSomeoneWhoHasAsked_MakesThemFriendsAtOnce()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, _) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");

        await AskAsync(elsa, "nils");
        await AskAsync(nils, "elsa");

        Assert.Single((await SyncAsync(elsa)).Friends);
        Assert.Single((await SyncAsync(nils)).Friends);
    }

    [Fact]
    public async Task ARequest_NeedsSomeoneElseWhoExists()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, _) = await PersonAsync(factory, "elsa");

        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(elsa, "nobody")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(elsa, "elsa")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(elsa, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await elsa.PutAsync($"{Friends}/not-an-id/block", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync($"{Friends}/sync", new { })).StatusCode);
    }

    [Fact]
    public async Task SomeoneWhoCannotBeAdded_IsNotAsked_ButCanAsk()
    {
        await using var factory = new VaesenApiFactory();
        var (star, starId) = await PersonAsync(factory, "star");
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");
        var (olle, olleId) = await PersonAsync(factory, "olle");
        Assert.True((await SyncAsync(star)).UsersCanAdd);
        await AskAsync(elsa, "star");

        async Task<HttpResponseMessage> SetAsync(object body) => await star.PutAsJsonAsync($"{Friends}/settings", body);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(new { })).StatusCode);
        Assert.False((await (await SetAsync(new { usersCanAdd = false })).ReadResultAsync<FriendsView>()).Result!.UsersCanAdd);
        Assert.False((await SyncAsync(star)).UsersCanAdd);
        Assert.True((await SyncAsync(elsa)).UsersCanAdd);

        // Nobody new gets through, and someone who is blocked is told the same as everyone else.
        await star.PutAsync($"{Friends}/{olleId}/block", null);
        foreach (var client in new[] { nils, olle })
        {
            var refused = await AskAsync(client, "star");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(("cannot_be_added", "star does not take friend requests."),
                await refused.ReadResultAsync<FriendsView>() is var said ? (said.ErrorCode, said.ErrorMessage) : default);
            Assert.Empty((await SyncAsync(client)).Outgoing);
        }

        // Who asked before can still be answered, and the one who cannot be added may add others.
        Assert.Equal("elsa", (await SyncAsync(star)).Incoming.Single().NorseId);
        Assert.Equal(HttpStatusCode.OK, (await star.PostAsync($"{Friends}/{elsaId}/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(star, "nils")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(nils, "star")).StatusCode);
        Assert.Equal(2, (await SyncAsync(star)).Friends.Count);

        await SetAsync(new { usersCanAdd = true });
        await star.DeleteAsync($"{Friends}/{olleId}/block");
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(olle, "star")).StatusCode);
        Assert.Equal("olle", (await SyncAsync(star)).Incoming.Single().NorseId);
        Assert.NotEmpty(starId);
    }

    [Fact]
    public async Task ARequest_CanBeDeclined_TakenBack_AndAFriendRemoved()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");

        await AskAsync(elsa, "nils");
        await nils.DeleteAsync($"{Friends}/{elsaId}");
        Assert.Empty((await SyncAsync(elsa)).Outgoing);

        await AskAsync(elsa, "nils");
        await elsa.DeleteAsync($"{Friends}/{nilsId}");
        Assert.Empty((await SyncAsync(nils)).Incoming);

        await MakeFriendsAsync(elsa, nils, "nils", elsaId);
        await nils.DeleteAsync($"{Friends}/{elsaId}");
        Assert.Empty((await SyncAsync(elsa)).Friends);
        Assert.Equal("not_friends", (await (await SendAsync(elsa, nilsId, "Hello?")).ReadResultAsync<ChatMessageView>()).ErrorCode);
    }

    [Fact]
    public async Task Messages_GoBothWays_AndCountAsUnreadUntilSeen()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");
        var (tora, _) = await PersonAsync(factory, "tora");
        Assert.Equal("not_friends", (await (await SendAsync(elsa, nilsId, "Hi")).ReadResultAsync<ChatMessageView>()).ErrorCode);
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);

        var sent = (await (await SendAsync(elsa, nilsId, "  Shall we play?  ")).ReadResultAsync<ChatMessageView>()).Result!;
        Assert.Equal((true, "Shall we play?"), (sent.Mine, sent.Text));
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await SendAsync(elsa, nilsId, "Tonight");
        factory.Clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(2, (await SyncAsync(nils)).Friends.Single().Unread);
        Assert.Equal(0, (await SyncAsync(elsa)).Friends.Single().Unread);
        var read = (await (await nils.PostAsync($"{Friends}/{elsaId}/messages/read", null)).ReadResultAsync<FriendsView>()).Result!;
        Assert.Equal(0, read.Friends.Single().Unread);

        await SendAsync(nils, elsaId, "At eight");
        Assert.Equal([("Shall we play?", false), ("Tonight", false), ("At eight", true)], (await MessagesAsync(nils, elsaId)).Select(m => (m.Text, m.Mine)));
        var all = await MessagesAsync(elsa, nilsId);
        Assert.Equal([true, true, false], all.Select(m => m.Mine));
        var before = "?before=" + Uri.EscapeDataString(all[2].SentAt.ToString("o"));
        Assert.Equal(["Shall we play?", "Tonight"], (await MessagesAsync(elsa, nilsId, before)).Select(m => m.Text));

        // Nobody else can read it, and empty or endless messages are refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await tora.GetAsync($"{Friends}/{elsaId}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(elsa, nilsId, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(elsa, nilsId, new string('a', FriendService.MaxMessageLength + 1))).StatusCode);
    }

    [Fact]
    public async Task ManyMessagesAtOnce_AreAllCounted()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => SendAsync(elsa, nilsId, "Message " + i)));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(4, (await SyncAsync(nils)).Friends.Single().Unread);
    }

    [Fact]
    public async Task AFriend_IsOnline_WhileTheirLauncherAsks()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);
        var never = (await SyncAsync(elsa)).Friends.Single();
        Assert.Equal(OnlineStatus.Offline, never.Status);
        Assert.Null(never.SeenAt);

        await SyncAsync(nils);
        var idle = (await SyncAsync(elsa)).Friends.Single();
        Assert.Equal(OnlineStatus.Online, idle.Status);
        Assert.Null(idle.Playing);
        await SyncAsync(nils, "vaesen");
        Assert.Equal("vaesen", (await SyncAsync(elsa)).Friends.Single().Playing);

        factory.Clock.Advance(Presence.OfflineAfter);
        var gone = (await SyncAsync(elsa)).Friends.Single();
        Assert.Equal(OnlineStatus.Offline, gone.Status);
        Assert.Null(gone.Playing);
        Assert.NotNull(gone.SeenAt);

        // Closing the launcher says so at once, and opening it again too.
        await SyncAsync(nils);
        await nils.PostAsync($"{Friends}/leave", null);
        Assert.Equal(OnlineStatus.Offline, (await SyncAsync(elsa)).Friends.Single().Status);
        await SyncAsync(nils);
        Assert.Equal(OnlineStatus.Online, (await SyncAsync(elsa)).Friends.Single().Status);
    }

    [Fact]
    public async Task AFriend_IsAway_AfterTenMinutesUntouched_AndBackAtTheFirstTouch()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);
        async Task<OnlineStatus> NilsAsync() => (await SyncAsync(elsa)).Friends.Single().Status;

        Assert.Equal(OnlineStatus.Online, (await SyncAsync(nils, "vaesen", idleSeconds: 595)).Status);
        Assert.Equal(OnlineStatus.Online, await NilsAsync());
        factory.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(OnlineStatus.Away, (await SyncAsync(nils, "vaesen", idleSeconds: 600)).Status);
        Assert.Equal(OnlineStatus.Away, await NilsAsync());
        Assert.Equal("vaesen", (await SyncAsync(elsa)).Friends.Single().Playing);

        Assert.Equal(OnlineStatus.Online, (await SyncAsync(nils, "vaesen", idleSeconds: 0)).Status);
        Assert.Equal(OnlineStatus.Online, await NilsAsync());

        // Another computer left on does not make them away.
        await SyncAsync(nils, "vaesen", idleSeconds: 5000);
        Assert.Equal(OnlineStatus.Online, await NilsAsync());
    }

    private static async Task<FriendsView> ChooseAsync(HttpClient client, string status) =>
        (await (await client.PutAsJsonAsync($"{Friends}/status", new { status })).ReadResultAsync<FriendsView>()).Result!;

    [Fact]
    public async Task AStatus_CanBeChosen_AndHoldsUntilAnotherIs()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);
        async Task<(OnlineStatus, bool, string?)> NilsAsync()
        {
            var friend = (await SyncAsync(elsa)).Friends.Single();
            return (friend.Status, friend.Busy, friend.Playing);
        }

        Assert.Equal(StatusChoice.Online, (await SyncAsync(nils, "vaesen")).Choice);
        Assert.Equal(StatusChoice.Away, (await ChooseAsync(nils, "away")).Choice);
        Assert.Equal((OnlineStatus.Away, false, "vaesen"), await NilsAsync());
        Assert.Equal(OnlineStatus.Away, (await SyncAsync(nils, "vaesen")).Status);

        // Busy stays busy also when the computer is left alone, and ends with the launcher.
        await ChooseAsync(nils, "Busy");
        await SyncAsync(nils, "vaesen", idleSeconds: 5000);
        Assert.Equal((OnlineStatus.Online, true, "vaesen"), await NilsAsync());
        await nils.PostAsync($"{Friends}/leave", null);
        Assert.Equal((OnlineStatus.Offline, false, null), await NilsAsync());
        Assert.Equal(StatusChoice.Busy, (await SyncAsync(nils)).Choice);

        await ChooseAsync(nils, "Online");
        Assert.Equal((OnlineStatus.Online, false, null), await NilsAsync());
        foreach (var wrong in new object[] { new { }, new { status = "Asleep" }, new { status = "2" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await nils.PutAsJsonAsync($"{Friends}/status", wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PutAsJsonAsync($"{Friends}/status", new { status = "Away" })).StatusCode);
    }

    [Fact]
    public async Task SomeoneInvisible_LooksLikeTheyLeft_AndCanStillWrite()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);

        // Chosen before the launcher was ever heard from: friends know of no time.
        await ChooseAsync(nils, "Invisible");
        await SyncAsync(nils, "vaesen");
        Assert.Null((await SyncAsync(elsa)).Friends.Single().SeenAt);

        await ChooseAsync(nils, "Online");
        await SyncAsync(nils, "vaesen");
        var chosenAt = factory.Clock.GetUtcNow().UtcDateTime;
        var own = await ChooseAsync(nils, "Invisible");
        Assert.Equal((OnlineStatus.Offline, StatusChoice.Invisible), (own.Status, own.Choice));

        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        await SyncAsync(nils, "vaesen");
        await SendAsync(nils, elsaId, "Psst");
        var seen = (await SyncAsync(elsa)).Friends.Single();
        Assert.Equal((OnlineStatus.Offline, false, null, 1), (seen.Status, seen.Busy, seen.Playing, seen.Unread));
        Assert.Equal(chosenAt, seen.SeenAt!.Value, TimeSpan.FromSeconds(1));

        // Closing the launcher says nothing new either.
        await nils.PostAsync($"{Friends}/leave", null);
        Assert.Equal(chosenAt, (await SyncAsync(elsa)).Friends.Single(f => f.AccountId == nilsId).SeenAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task SomeoneBlocked_IsNotTold_AndReachesNobody()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");
        await MakeFriendsAsync(elsa, nils, "nils", elsaId);

        var blocked = (await (await elsa.PutAsync($"{Friends}/{nilsId}/block", null)).ReadResultAsync<FriendsView>()).Result!;
        Assert.Equal("nils", blocked.Blocked.Single().NorseId);
        Assert.Empty(blocked.Friends);
        Assert.Empty((await SyncAsync(nils)).Friends);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(nils, elsaId, "Why?")).StatusCode);

        // To the one who is blocked it looks like any request that has not been answered.
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(nils, "elsa")).StatusCode);
        Assert.Single((await SyncAsync(nils)).Outgoing);
        Assert.Empty((await SyncAsync(elsa)).Incoming);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(elsa, "nils")).StatusCode);

        await elsa.DeleteAsync($"{Friends}/{nilsId}/block");
        Assert.Empty((await SyncAsync(elsa)).Blocked);
        Assert.Empty((await SyncAsync(nils)).Outgoing);
        await AskAsync(nils, "elsa");
        Assert.Single((await SyncAsync(elsa)).Incoming);
    }

    [Fact]
    public async Task WithAnAccessKeySet_FriendsAreOpenToSignedInPeopleWithoutIt_AndToNobodyElse()
    {
        await using var factory = new VaesenApiFactory();
        var keyed = factory.WithWebHostBuilder(builder => builder.UseSetting("Access:Key", "test-access-key"));
        var client = keyed.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubHeader, "auth0|elsa");

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"{Friends}/sync", new { })).StatusCode);

        var stranger = keyed.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.PostAsJsonAsync($"{Friends}/sync", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(stranger, "elsa")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync($"{Friends}/account-1/messages")).StatusCode);
    }

    [Fact]
    public async Task ARequestAndAYes_AreNotified_AndKeptUntilCleared()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, elsaId) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");

        await AskAsync(elsa, "nils");
        var told = Assert.Single((await SyncAsync(nils)).Notifications);
        Assert.Equal((NotificationKind.FriendRequest, elsaId, "elsa", false), (told.Kind, told.AccountId, told.NorseId, told.Read));
        Assert.Empty((await SyncAsync(elsa)).Notifications);

        // Taken back: nothing to tell any more. Asked again and again: told once.
        await elsa.DeleteAsync($"{Friends}/{nilsId}");
        Assert.Empty((await SyncAsync(nils)).Notifications);
        await AskAsync(elsa, "nils");
        await AskAsync(elsa, "nils");
        Assert.Single((await SyncAsync(nils)).Notifications);

        var read = (await (await nils.PostAsync($"{Friends}/notifications/read", null)).ReadResultAsync<FriendsView>()).Result!;
        Assert.True(read.Notifications.Single().Read);

        // Answered: gone for the one who answered, told to the one who asked.
        var accepted = (await (await nils.PostAsync($"{Friends}/{elsaId}/accept", null)).ReadResultAsync<FriendsView>()).Result!;
        Assert.Empty(accepted.Notifications);
        var yes = Assert.Single((await SyncAsync(elsa)).Notifications);
        Assert.Equal((NotificationKind.FriendAccepted, nilsId, "nils", false), (yes.Kind, yes.AccountId, yes.NorseId, yes.Read));

        Assert.Empty((await (await elsa.DeleteAsync($"{Friends}/notifications")).ReadResultAsync<FriendsView>()).Result!.Notifications);
        Assert.Single((await SyncAsync(elsa)).Friends);
    }

    [Fact]
    public async Task SomeoneBlocked_NotifiesNobody_AndTheListHasAnEnd()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, _) = await PersonAsync(factory, "elsa");
        var (nils, nilsId) = await PersonAsync(factory, "nils");
        await elsa.PutAsync($"{Friends}/{nilsId}/block", null);
        await AskAsync(nils, "elsa");
        Assert.Empty((await SyncAsync(elsa)).Notifications);

        for (var i = 0; i < Inbox.Max + 2; i++)
        {
            var (other, _) = await PersonAsync(factory, "player" + i);
            Assert.Equal(HttpStatusCode.OK, (await AskAsync(other, "elsa")).StatusCode);
        }

        var list = (await SyncAsync(elsa)).Notifications;
        Assert.Equal((Inbox.Max, "player" + (Inbox.Max + 1)), (list.Count, list[0].NorseId));
    }

    [Fact]
    public async Task Flooding_IsStopped_ForThatPersonOnly()
    {
        await using var factory = new VaesenApiFactory();
        var (elsa, _) = await PersonAsync(factory, "elsa");
        var (nils, _) = await PersonAsync(factory, "nils");

        HttpResponseMessage last = null!;
        for (var i = 0; i <= FriendLimits.RequestsPerMinute; i++)
        {
            last = await AskAsync(elsa, "nobody");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.Equal("too_fast", (await last.ReadResultAsync<FriendsView>()).ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(nils, "nobody")).StatusCode);
    }
}
