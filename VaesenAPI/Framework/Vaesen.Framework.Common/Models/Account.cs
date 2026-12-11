using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// A player's account: the login identity that owns characters and a subscription.
/// Id: "account-{guid}". Stored by <see cref="Repositorys.AccountRepository"/>.
/// </summary>
public sealed class Account : BaseCore
{
    /// <summary>Unique, case-insensitive. Shown in game and the name friends know the player by (their NorseID).</summary>
    [JsonProperty("username")]
    public string Username { get; set; } = "";

    [JsonProperty("email")]
    public string? Email { get; set; }

    /// <summary>
    /// Auth0's user_id for this person (the "sub" claim in their tokens), e.g. "auth0|65f1c2..." or
    /// "google-oauth2|1234...". Null until the account is linked to Auth0. At most one account per Auth0 user.
    /// </summary>
    [JsonProperty("auth0UserId")]
    public string? Auth0UserId { get; set; }

    [JsonProperty("subscription")]
    public AccountSubscription Subscription { get; set; } = new();

    /// <summary>
    /// Ids of the guilds this account is a member of ("guild-{guid}"). Stored on the account, so loading an account
    /// gives its guilds without another read. Listing a guild's members will need membership items of its own.
    /// </summary>
    [JsonProperty("guildIds")]
    public List<string> GuildIds { get; set; } = [];

    /// <summary>Guilds that have invited this account and wait for its answer. Mirrors <see cref="Guild.Invitations"/>.</summary>
    [JsonProperty("invitedToGuildIds")]
    public List<string> InvitedToGuildIds { get; set; } = [];

    /// <summary>
    /// The mysteries this account has bought ("mystery-{guid}"). A mystery is bought by the player, not by a guild:
    /// everyone who travels to a case must own it, and whoever owns it may play it with any guild they are in.
    /// </summary>
    [JsonProperty("ownedMysteryIds")]
    public List<string> OwnedMysteryIds { get; set; } = [];

    /// <summary>
    /// Other players may ask this one to be friends. The player's own choice, for those who would get too many requests;
    /// they can still add others themselves. True for accounts from before it could be chosen.
    /// </summary>
    [JsonProperty("usersCanAdd")]
    public bool UsersCanAdd { get; set; } = true;

    /// <summary>
    /// When the player last chose a NorseID (<see cref="Username"/>) themself. Null: never, so it is still the one made
    /// from their e-mail address.
    /// </summary>
    [JsonProperty("norseIdChangedAt")]
    public DateTime? NorseIdChangedAt { get; set; }

    /// <summary>
    /// The player signs in with their password and a code. Auth0 has the say (the flag on its user that the sign-in
    /// looks at); this is the API's copy, for when Auth0 cannot be asked.
    /// </summary>
    [JsonProperty("twoStep")]
    public bool TwoStep { get; set; }

    /// <summary>The player has asked for the account to be deleted, and it has been begun. Null for every other account.</summary>
    [JsonProperty("deletionStartedAt")]
    public DateTime? DeletionStartedAt { get; set; }

    public bool OwnsMystery(string mysteryId) => OwnedMysteryIds.Contains(mysteryId, StringComparer.Ordinal);
}

/// <summary>
/// The account's subscription as last reported by the payment provider. The provider is the source of truth;
/// this is the API's copy, used to decide whether the player may enter the game.
/// </summary>
public sealed class AccountSubscription
{
    [JsonProperty("status")]
    [JsonConverter(typeof(StringEnumConverter))]
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.None;

    /// <summary>Plan identifier, e.g. "monthly". Null when there's no subscription.</summary>
    [JsonProperty("plan")]
    public string? Plan { get; set; }

    /// <summary>When the paid period ends (or ended).</summary>
    [JsonProperty("currentPeriodEnd")]
    public DateTime? CurrentPeriodEnd { get; set; }

    /// <summary>True if the account may play at <paramref name="now"/>.</summary>
    public bool IsActive(DateTime now) =>
        Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing
        && (CurrentPeriodEnd is null || CurrentPeriodEnd > now);
}

public enum SubscriptionStatus
{
    None,
    Trialing,
    Active,
    PastDue,
    Canceled,
}
