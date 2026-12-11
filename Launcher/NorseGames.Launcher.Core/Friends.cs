using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NorseGames.Launcher.Core;

public enum FriendStatus
{
    Offline,
    /// <summary>The launcher is open, but nobody has touched the computer for ten minutes.</summary>
    Away,
    Online,
}

/// <summary>How the player wants to look to their friends. Kept by the API until they choose something else.</summary>
public enum StatusChoice
{
    /// <summary>Online, and away by itself when the computer is untouched.</summary>
    Online,
    Away,
    /// <summary>Does not want to be disturbed.</summary>
    Busy,
    /// <summary>Offline to everyone else.</summary>
    Invisible,
}

/// <summary>Someone who has asked, been asked or been blocked.</summary>
public sealed record FriendPerson(string AccountId, string NorseId);

/// <param name="Playing">The id of the game they are playing, or null.</param>
/// <param name="SeenAt">When they were last online, or null when never.</param>
/// <param name="Unread">Messages from them the player has not read.</param>
/// <param name="Busy">Online, but does not want to be disturbed.</param>
/// <param name="CanJoin">They are in their game's world, and the player could go there.</param>
/// <param name="InvitedYou">They have asked the player to come, or null.</param>
public sealed record Friend(string AccountId, string NorseId, FriendStatus Status, string? Playing, DateTimeOffset? SeenAt, int Unread, bool Busy = false,
    bool CanJoin = false, FriendInvite? InvitedYou = null);

/// <summary>A friend asks the player to come to where they are in a game.</summary>
public sealed record FriendInvite(string GameId, DateTimeOffset At);

/// <summary>Something that happened to the player. Kept by the API until they clear it.</summary>
/// <param name="Kind">One of the names here; an API newer than the launcher may have others.</param>
/// <param name="Read">The player has looked at it.</param>
public sealed record FriendNotification(string Id, string Kind, string AccountId, string NorseId, DateTimeOffset CreatedAt, bool Read)
{
    public const string FriendRequest = "FriendRequest";
    public const string FriendAccepted = "FriendAccepted";
    /// <summary>A friend asks the player to come to their game.</summary>
    public const string GameInvite = "GameInvite";
    /// <summary>A friend has bought the player something.</summary>
    public const string Gift = "Gift";
}

/// <summary>The friends list as the API tells it.</summary>
/// <param name="NorseId">The player's own: what others add them by.</param>
/// <param name="Status">How the player looks to their friends.</param>
/// <param name="Incoming">Who waits for the player's answer.</param>
/// <param name="Outgoing">Whose answer the player waits for.</param>
/// <param name="Notifications">What happened to the player, the latest first.</param>
/// <param name="UsersCanAdd">Others may ask the player to be friends.</param>
/// <param name="Choice">What the player has chosen to look like.</param>
public sealed record FriendsList(
    string NorseId, FriendStatus Status, IReadOnlyList<Friend> Friends,
    IReadOnlyList<FriendPerson> Incoming, IReadOnlyList<FriendPerson> Outgoing, IReadOnlyList<FriendPerson> Blocked,
    IReadOnlyList<FriendNotification>? Notifications = null, bool UsersCanAdd = true,
    StatusChoice Choice = StatusChoice.Online);

public sealed record FriendMessage(string Id, bool Mine, string Text, DateTimeOffset SentAt);

/// <summary>The API said no, or could not be reached. The message can be shown.</summary>
public sealed class FriendsException(string message, string? code = null, Exception? inner = null) : Exception(message, inner)
{
    public const string SignedOut = "signed_out";

    public string? Code { get; } = code;
}

public interface IFriendsClient
{
    /// <summary>The messages one request gives at most: a full page means there may be earlier ones.</summary>
    const int MessagesPerPage = 50;

    /// <summary>Reads the list, and tells friends that the player is here: what they play, and how long the computer has been untouched.</summary>
    Task<FriendsList> SyncAsync(string? playing, TimeSpan idle, CancellationToken ct = default);

    /// <summary>Tells friends that the player has gone, at once.</summary>
    Task LeaveAsync(CancellationToken ct = default);

    Task<FriendsList> RequestAsync(string norseId, CancellationToken ct = default);

    /// <summary>Whether others may ask the player to be friends.</summary>
    Task<FriendsList> SetUsersCanAddAsync(bool usersCanAdd, CancellationToken ct = default);

    /// <summary>How the player looks to their friends from now on.</summary>
    Task<FriendsList> SetStatusAsync(StatusChoice choice, CancellationToken ct = default);
    Task<FriendsList> AcceptAsync(string accountId, CancellationToken ct = default);

    /// <summary>Ends a friendship, declines a request or takes one back.</summary>
    Task<FriendsList> RemoveAsync(string accountId, CancellationToken ct = default);
    Task<FriendsList> BlockAsync(string accountId, CancellationToken ct = default);
    Task<FriendsList> UnblockAsync(string accountId, CancellationToken ct = default);

    /// <summary>The newest messages with a friend, oldest of them first; those sent before a time when one is given.</summary>
    Task<IReadOnlyList<FriendMessage>> GetMessagesAsync(string accountId, DateTimeOffset? before = null, CancellationToken ct = default);
    Task<FriendMessage> SendAsync(string accountId, string text, CancellationToken ct = default);
    Task<FriendsList> MarkReadAsync(string accountId, CancellationToken ct = default);

    /// <summary>Asks a friend to come to where the player is in a game.</summary>
    Task<FriendsList> InviteAsync(string accountId, string gameId, CancellationToken ct = default);
    /// <summary>No thanks to a friend's invitation.</summary>
    Task<FriendsList> DeclineInviteAsync(string accountId, CancellationToken ct = default);

    /// <summary>The player has looked at their notifications.</summary>
    Task<FriendsList> ReadNotificationsAsync(CancellationToken ct = default);
    Task<FriendsList> ClearNotificationsAsync(CancellationToken ct = default);
}

/// <summary>Friends over HTTP, as the signed-in player.</summary>
/// <param name="accessToken">A token that shows the API who the player is; null when nobody is signed in.</param>
public sealed class FriendsClient(StoreSettings settings, HttpClient http, Func<CancellationToken, Task<string?>> accessToken) : IFriendsClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task<FriendsList> SyncAsync(string? playing, TimeSpan idle, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, "sync", new { playing, idleSeconds = idle.TotalSeconds }, ct);

    public Task LeaveAsync(CancellationToken ct = default) => SendAsync<bool>(HttpMethod.Post, "leave", null, ct);

    public Task<FriendsList> RequestAsync(string norseId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, "requests", new { norseId }, ct);

    public Task<FriendsList> SetUsersCanAddAsync(bool usersCanAdd, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Put, "settings", new { usersCanAdd }, ct);

    public Task<FriendsList> SetStatusAsync(StatusChoice choice, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Put, "status", new { status = choice.ToString() }, ct);

    public Task<FriendsList> AcceptAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, Of(accountId) + "/accept", null, ct);

    public Task<FriendsList> RemoveAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Delete, Of(accountId), null, ct);

    public Task<FriendsList> BlockAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Put, Of(accountId) + "/block", null, ct);

    public Task<FriendsList> UnblockAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Delete, Of(accountId) + "/block", null, ct);

    public async Task<IReadOnlyList<FriendMessage>> GetMessagesAsync(string accountId, DateTimeOffset? before = null, CancellationToken ct = default) =>
        await SendAsync<List<FriendMessage>>(HttpMethod.Get,
            Of(accountId) + "/messages" + (before is { } at ? "?before=" + Uri.EscapeDataString(at.UtcDateTime.ToString("o")) : ""), null, ct);

    public Task<FriendMessage> SendAsync(string accountId, string text, CancellationToken ct = default) =>
        SendAsync<FriendMessage>(HttpMethod.Post, Of(accountId) + "/messages", new { text }, ct);

    public Task<FriendsList> MarkReadAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, Of(accountId) + "/messages/read", null, ct);

    public Task<FriendsList> InviteAsync(string accountId, string gameId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, Of(accountId) + "/invite", new { gameId }, ct);

    public Task<FriendsList> DeclineInviteAsync(string accountId, CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Delete, Of(accountId) + "/invite", null, ct);

    public Task<FriendsList> ReadNotificationsAsync(CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Post, "notifications/read", null, ct);

    public Task<FriendsList> ClearNotificationsAsync(CancellationToken ct = default) =>
        SendAsync<FriendsList>(HttpMethod.Delete, "notifications", null, ct);

    private static string Of(string accountId) => Uri.EscapeDataString(accountId);

    private sealed record Envelope<T>(bool Success, T? Result, string? ErrorMessage, string? ErrorCode);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var token = await accessToken(ct) ?? throw new FriendsException(Texts.T("Sign in to see your friends."), FriendsException.SignedOut);
        using var request = new HttpRequestMessage(method, new Uri(settings.ApiUrl, "api/friends/" + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new FriendsException(Texts.T("This sign-in is no longer valid. Sign out and sign in again."), FriendsException.SignedOut);
            var answer = JsonSerializer.Deserialize<Envelope<T>>(await response.Content.ReadAsStringAsync(ct), JsonOptions);
            if (!response.IsSuccessStatusCode || answer is not { Success: true, Result: not null })
                throw new FriendsException(answer?.ErrorMessage is { Length: > 0 } message ? Texts.T(message) : Texts.T("That could not be done right now."), answer?.ErrorCode);
            return answer.Result;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new FriendsException(Texts.T("Your friends cannot be reached right now."), null, e);
        }
    }
}
