using Newtonsoft.Json;

namespace Vaesen.Framework.Common.Models;

/// <summary>A player's own account, as the launcher's account page shows it.</summary>
public sealed class AccountView
{
    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";

    [JsonProperty("email")]
    public string? Email { get; set; }

    [JsonProperty("emailVerified")]
    public bool EmailVerified { get; set; }

    [JsonProperty("createdAt")]
    public DateTime CreatedAt { get; set; }

    /// <summary>Signing in takes a code from an authenticator app as well.</summary>
    [JsonProperty("twoStep")]
    public bool TwoStep { get; set; }

    /// <summary>Two-step sign-in can be turned on. False: that answers <c>not_configured</c>, also when the rest is managed.</summary>
    [JsonProperty("twoStepAvailable")]
    public bool TwoStepAvailable { get; set; }

    /// <summary>
    /// The API may change this sign-in. False: e-mail address, two-step sign-in, signing out everywhere and deletion
    /// are off, and answer <c>not_configured</c>.
    /// </summary>
    [JsonProperty("managed")]
    public bool Managed { get; set; }

    /// <summary>When the NorseID can be changed again. Null: now.</summary>
    [JsonProperty("norseIdChangeableAt")]
    public DateTime? NorseIdChangeableAt { get; set; }

    /// <summary>The guilds with other members that the player leads: they have to be handed over before the account can be deleted.</summary>
    [JsonProperty("leadsGuilds")]
    public List<LedGuildView> LeadsGuilds { get; set; } = [];
}

public sealed class LedGuildView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("members")]
    public int Members { get; set; }
}

public sealed class ChangeNorseIdRequest
{
    [JsonProperty("norseId")]
    public string? NorseId { get; set; }
}

public sealed class ChangeEmailRequest
{
    [JsonProperty("email")]
    public string? Email { get; set; }

    [JsonProperty("password")]
    public string? Password { get; set; }
}

public sealed class TwoStepRequest
{
    [JsonProperty("enabled")]
    public bool? Enabled { get; set; }

    [JsonProperty("password")]
    public string? Password { get; set; }
}

public sealed class PasswordRequest
{
    [JsonProperty("password")]
    public string? Password { get; set; }
}

public sealed class DeleteAccountRequest
{
    [JsonProperty("password")]
    public string? Password { get; set; }

    /// <summary>The player's own NorseID, typed: that they mean it.</summary>
    [JsonProperty("norseId")]
    public string? NorseId { get; set; }
}

/// <summary>Everything kept about a player, for them to have. Other people are in it by NorseID only.</summary>
public sealed class AccountData
{
    [JsonProperty("collectedAt")]
    public DateTime CollectedAt { get; set; }

    [JsonProperty("account")]
    public Account Account { get; set; } = new();

    /// <summary>What the sign-in service has.</summary>
    [JsonProperty("signIn")]
    public object? SignIn { get; set; }

    [JsonProperty("guilds")]
    public List<GuildData> Guilds { get; set; } = [];

    /// <summary>The characters the player made or plays.</summary>
    [JsonProperty("characters")]
    public List<Character> Characters { get; set; } = [];

    [JsonProperty("friends")]
    public List<FriendData> Friends { get; set; } = [];

    [JsonProperty("notifications")]
    public List<Notification> Notifications { get; set; } = [];

    [JsonProperty("presence")]
    public Presence? Presence { get; set; }

    [JsonProperty("purchases")]
    public List<PurchaseView> Purchases { get; set; } = [];

    [JsonProperty("gifts")]
    public List<GiftView> Gifts { get; set; } = [];

    [JsonProperty("acceptedTerms")]
    public List<PlayTermsAcceptance> AcceptedTerms { get; set; } = [];

    [JsonProperty("problemReports")]
    public List<ProblemReport> ProblemReports { get; set; } = [];
}

public sealed class GuildData
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>"Guild master", "Member" or "Invited".</summary>
    [JsonProperty("role")]
    public string Role { get; set; } = "";
}

public sealed class FriendData
{
    [JsonProperty("norseId")]
    public string NorseId { get; set; } = "";

    [JsonProperty("state")]
    public string State { get; set; } = "";

    /// <summary>Every message between the two, oldest first.</summary>
    [JsonProperty("messages")]
    public List<ChatMessageView> Messages { get; set; } = [];
}
