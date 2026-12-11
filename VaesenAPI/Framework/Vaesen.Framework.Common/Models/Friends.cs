using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

public enum FriendState
{
    /// <summary>Nothing between them (any more).</summary>
    None,

    /// <summary>The owner has asked the other to be friends and waits for the answer.</summary>
    Requested,

    /// <summary>The other has asked the owner, who has not answered.</summary>
    Asked,

    Friends,

    /// <summary>
    /// The owner wants nothing from the other. The other is not told: their requests look sent and are never answered.
    /// </summary>
    Blocked,
}

/// <summary>
/// How one account (the owner) stands to another. Two accounts have two links, one for each side, always changed
/// together. The id is made from the two account ids, so there can only be one of each.
/// </summary>
public sealed class FriendLink : BaseCore
{
    [JsonProperty("ownerId")]
    public string OwnerId { get; set; } = "";

    [JsonProperty("otherId")]
    public string OtherId { get; set; } = "";

    /// <summary>The other's NorseID, copied here. <see cref="Services.IFriendService.FollowNameAsync"/> changes it when they choose another.</summary>
    [JsonProperty("otherName")]
    public string OtherName { get; set; } = "";

    [JsonProperty("state")]
    [JsonConverter(typeof(StringEnumConverter))]
    public FriendState State { get; set; }

    /// <summary>Messages from the other that the owner has not read.</summary>
    [JsonProperty("unread")]
    public int Unread { get; set; }

    /// <summary>How long an invitation to play holds.</summary>
    public static readonly TimeSpan InviteLasts = TimeSpan.FromHours(1);

    /// <summary>The game the other has asked the owner to come and play, and when.</summary>
    [JsonProperty("invitedToGame", NullValueHandling = NullValueHandling.Ignore)]
    public string? InvitedToGame { get; set; }

    [JsonProperty("invitedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? InvitedAt { get; set; }

    /// <summary>The other's invitation, while it holds.</summary>
    public GameInviteView? InviteAt(DateTime now) =>
        InvitedToGame is not null && InvitedAt is { } at && now - at < InviteLasts ? new GameInviteView { GameId = InvitedToGame, At = at } : null;

    public static string IdFor(string ownerId, string otherId) =>
        FormatId(GetDefaultPrefix<FriendLink>(), new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{ownerId}|{otherId}")).AsSpan(0, 16)));

    public static FriendLink Between(Account owner, Account other) => new()
    {
        Id = IdFor(owner.Id, other.Id),
        OwnerId = owner.Id,
        OtherId = other.Id,
        OtherName = other.Username,
    };
}

/// <summary>A message between two friends. Never changed.</summary>
public sealed class ChatMessage : BaseCore
{
    [JsonProperty("fromId")]
    public string FromId { get; set; } = "";

    [JsonProperty("toId")]
    public string ToId { get; set; } = "";

    [JsonProperty("text")]
    public string Text { get; set; } = "";

    [JsonProperty("sentAt")]
    public DateTime SentAt { get; set; }
}

public enum OnlineStatus
{
    Offline,

    /// <summary>The launcher is open, but nobody has touched the computer for <see cref="Presence.AwayAfter"/>.</summary>
    Away,

    Online,
}

/// <summary>How a player wants to look to their friends while their launcher is open. Kept until they choose something else.</summary>
public enum StatusChoice
{
    /// <summary>Online, and away by itself when the computer is untouched.</summary>
    Online,

    Away,

    /// <summary>Here, but does not want to be disturbed.</summary>
    Busy,

    /// <summary>Offline to everyone else. Nothing friends see gives away that it was chosen.</summary>
    Invisible,
}

/// <summary>
/// When an account's launcher was last heard from, when its player last did something, and the game they were playing.
/// One per account: someone with the launcher open on two computers is as present as on the one they use.
/// </summary>
public sealed class Presence : BaseCore
{
    /// <summary>A launcher asks at least every ten seconds: silent for this long means closed or cut off.</summary>
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(45);

    public static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(10);

    [JsonProperty("seenAt")]
    public DateTime SeenAt { get; set; }

    /// <summary>When the player last touched the computer, as their launcher told it.</summary>
    [JsonProperty("activeAt")]
    public DateTime ActiveAt { get; set; }

    /// <summary>The launcher said goodbye (closed, or signed out) and has not been heard from since.</summary>
    [JsonProperty("left")]
    public bool Left { get; set; }

    [JsonProperty("playing")]
    public string? Playing { get; set; }

    [JsonProperty("choice")]
    [JsonConverter(typeof(StringEnumConverter))]
    public StatusChoice Choice { get; set; }

    /// <summary>For <see cref="StatusChoice.Invisible"/>: when friends last saw the player online.</summary>
    [JsonProperty("visibleAt")]
    public DateTime? VisibleAt { get; set; }

    /// <summary>When the player was last online, as far as friends may know.</summary>
    [JsonIgnore]
    public DateTime? ShownSeenAt => Choice == StatusChoice.Invisible ? VisibleAt : SeenAt == default ? null : SeenAt;

    /// <summary>What friends see. Someone busy is online here: launchers from before the choice know no other word.</summary>
    public OnlineStatus StatusAt(DateTime now) =>
        Left || now - SeenAt >= OfflineAfter || Choice == StatusChoice.Invisible ? OnlineStatus.Offline
        : Choice == StatusChoice.Away ? OnlineStatus.Away
        : Choice == StatusChoice.Busy ? OnlineStatus.Online
        : now - ActiveAt >= AwayAfter ? OnlineStatus.Away
        : OnlineStatus.Online;

    /// <summary>"account-{guid}" has "presence-{guid}".</summary>
    public static string IdFor(string accountId) => "presence-" + accountId["account-".Length..];
}

public enum NotificationKind
{
    /// <summary>Someone asks to be friends.</summary>
    FriendRequest,

    /// <summary>Someone said yes to the owner's request.</summary>
    FriendAccepted,

    /// <summary>A friend asks the owner to come and play (<see cref="Notification.GameId"/>). Only for launchers that know it.</summary>
    GameInvite,

    /// <summary>Someone gave the owner something (<see cref="Notification.ProductName"/>). Only for launchers that know it.</summary>
    Gift,
}

/// <summary>Something that happened to an account, for its owner to see.</summary>
public sealed class Notification
{
    [JsonProperty("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonProperty("kind")]
    [JsonConverter(typeof(StringEnumConverter))]
    public NotificationKind Kind { get; set; }

    /// <summary>Whom it is about.</summary>
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";

    [JsonProperty("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonProperty("read")]
    public bool Read { get; set; }

    [JsonProperty("gameId", NullValueHandling = NullValueHandling.Ignore)]
    public string? GameId { get; set; }

    [JsonProperty("productName", NullValueHandling = NullValueHandling.Ignore)]
    public string? ProductName { get; set; }
}

/// <summary>An account's latest notifications. One per account, so what is kept never grows beyond <see cref="Max"/>.</summary>
public sealed class Inbox : BaseCore
{
    public const int Max = 30;

    /// <summary>The latest first.</summary>
    [JsonProperty("notifications")]
    public List<Notification> Notifications { get; set; } = [];

    /// <summary>"account-{guid}" has "inbox-{guid}".</summary>
    public static string IdFor(string accountId) => "inbox-" + accountId["account-".Length..];

    /// <summary>Adds a notification in place of an older one that says the same. Two gifts are two things.</summary>
    public Notification Add(NotificationKind kind, Account about, DateTime now)
    {
        if (kind != NotificationKind.Gift)
        {
            Remove(kind, about.Id);
        }

        var added = new Notification { Kind = kind, AccountId = about.Id, NorseId = about.Username, CreatedAt = now };
        Notifications.Insert(0, added);
        if (Notifications.Count > Max)
        {
            Notifications.RemoveRange(Max, Notifications.Count - Max);
        }

        return added;
    }

    public int Remove(NotificationKind kind, string aboutId) => Notifications.RemoveAll(n => n.Kind == kind && n.AccountId == aboutId);
}

/// <summary>Everything the launcher's friends list shows.</summary>
public sealed class FriendsView
{
    /// <summary>The caller's own NorseID: what they give to someone who wants to add them.</summary>
    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";

    /// <summary>How the caller looks to their friends.</summary>
    [JsonProperty("status")]
    [JsonConverter(typeof(StringEnumConverter))]
    public OnlineStatus Status { get; set; }

    /// <summary>What the caller has chosen to look like.</summary>
    [JsonProperty("choice")]
    [JsonConverter(typeof(StringEnumConverter))]
    public StatusChoice Choice { get; set; }

    /// <summary>Others may ask the caller to be friends: <see cref="Account.UsersCanAdd"/>.</summary>
    [JsonProperty("usersCanAdd")]
    public bool UsersCanAdd { get; set; } = true;

    /// <summary>Those online first, then those away, then by name.</summary>
    [JsonProperty("friends")]
    public List<FriendView> Friends { get; set; } = [];

    /// <summary>Who waits for the caller's answer.</summary>
    [JsonProperty("incoming")]
    public List<PersonView> Incoming { get; set; } = [];

    /// <summary>Whose answer the caller waits for.</summary>
    [JsonProperty("outgoing")]
    public List<PersonView> Outgoing { get; set; } = [];

    [JsonProperty("blocked")]
    public List<PersonView> Blocked { get; set; } = [];

    /// <summary>What happened to the caller, the latest first.</summary>
    [JsonProperty("notifications")]
    public List<Notification> Notifications { get; set; } = [];
}

public class PersonView
{
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";
}

public sealed class FriendView : PersonView
{
    [JsonProperty("status")]
    [JsonConverter(typeof(StringEnumConverter))]
    public OnlineStatus Status { get; set; }

    /// <summary>They do not want to be disturbed.</summary>
    [JsonProperty("busy")]
    public bool Busy { get; set; }

    /// <summary>The game they are playing (its id in the launcher's catalog), or null.</summary>
    [JsonProperty("playing")]
    public string? Playing { get; set; }

    /// <summary>When they were last online; null when they never opened a launcher that tells.</summary>
    [JsonProperty("seenAt")]
    public DateTime? SeenAt { get; set; }

    [JsonProperty("unread")]
    public int Unread { get; set; }

    /// <summary>They are in their game's world, and the caller could go there.</summary>
    [JsonProperty("canJoin")]
    public bool CanJoin { get; set; }

    /// <summary>They have asked the caller to come and play, less than an hour ago.</summary>
    [JsonProperty("invitedYou")]
    public GameInviteView? InvitedYou { get; set; }
}

public sealed class GameInviteView
{
    [JsonProperty("gameId")]
    public string GameId { get; set; } = "";

    [JsonProperty("at")]
    public DateTime At { get; set; }
}

public sealed class GameInviteRequest
{
    [JsonProperty("gameId")]
    public string? GameId { get; set; }
}

public sealed class ChatMessageView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>The caller wrote it.</summary>
    [JsonProperty("mine")]
    public bool Mine { get; set; }

    [JsonProperty("text")]
    public string Text { get; set; } = "";

    [JsonProperty("sentAt")]
    public DateTime SentAt { get; set; }
}

public sealed class FriendsSyncRequest
{
    /// <summary>The game the caller is playing, or null.</summary>
    [JsonProperty("playing")]
    public string? Playing { get; set; }

    /// <summary>How long ago the caller last touched their keyboard or mouse.</summary>
    [JsonProperty("idleSeconds")]
    public double IdleSeconds { get; set; }
}

public sealed class StatusRequest
{
    /// <summary>The name of a <see cref="StatusChoice"/>.</summary>
    [JsonProperty("status")]
    public string? Status { get; set; }
}

public sealed class FriendSettingsRequest
{
    [JsonProperty("usersCanAdd")]
    public bool? UsersCanAdd { get; set; }
}

public sealed class FriendRequestRequest
{
    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";
}

public sealed class SendMessageRequest
{
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}
