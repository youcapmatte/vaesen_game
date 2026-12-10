using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// A playable character: a person with a first and last name. It belongs to a guild, not to an account: which member
/// plays it right now is recorded in the guild's <see cref="Guild.CharacterAssignments"/>. Id: "character-{guid}".
/// </summary>
public sealed class Character : BaseCore
{
    /// <summary>Health a new character starts with when none is given.</summary>
    public const int DefaultHealthPoints = 100;

    [JsonProperty("guildId")]
    public string GuildId { get; set; } = "";

    /// <summary>The character name: "{FirstName} {LastName}". Unique across the game, case-insensitive.</summary>
    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("firstName")]
    public string FirstName { get; set; } = "";

    [JsonProperty("lastName")]
    public string LastName { get; set; } = "";

    /// <summary>The character's class, free text for now (e.g. "Occultist").</summary>
    [JsonProperty("class")]
    public string? Class { get; set; }

    [JsonProperty("healthPoints")]
    public int HealthPoints { get; set; } = DefaultHealthPoints;

    /// <summary>
    /// Attributes, each 1 to 10. Null in storage for a character made before they existed: it is then read with what
    /// its class starts with.
    /// </summary>
    [JsonProperty("attributes", NullValueHandling = NullValueHandling.Ignore)]
    public CharacterAttributes? Attributes { get; set; }

    /// <summary>Skills by the game's skill tag ("Skill.Logic.Medicine"), each 0 to 100. A skill left out is 0.</summary>
    [JsonProperty("skills", NullValueHandling = NullValueHandling.Ignore)]
    public Dictionary<string, int>? Skills { get; set; }

    /// <summary>How the character looks (the character creator's result). Null for characters made before it existed.</summary>
    [JsonProperty("appearance", NullValueHandling = NullValueHandling.Ignore)]
    public CharacterAppearance? Appearance { get; set; }

    /// <summary>The world instance the character is in or was in last; decides where Play puts it. Null before it has played.</summary>
    [JsonProperty("lastLocation", NullValueHandling = NullValueHandling.Ignore)]
    public CharacterLocation? LastLocation { get; set; }

    /// <summary>
    /// What the character carries, wears and has on its quick keys, as the game server last saved it. Null before it has
    /// played with saving in place: it then starts with what a new character is given.
    /// </summary>
    [JsonProperty("inventory", NullValueHandling = NullValueHandling.Ignore)]
    public CharacterInventory? Inventory { get; set; }

    /// <summary>
    /// The injuries the character has, as the game server last saved them: they stay with the character between
    /// mysteries. Null for one that has never been hurt.
    /// </summary>
    [JsonProperty("injuries", NullValueHandling = NullValueHandling.Ignore)]
    public List<CharacterInjury>? Injuries { get; set; }

    /// <summary>When <see cref="Injuries"/> were saved: the game lets them heal for the time since, when the character plays again.</summary>
    [JsonProperty("injuriesSavedAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? InjuriesSavedAt { get; set; }

    public static string FullName(string firstName, string lastName) => $"{firstName} {lastName}";
}

/// <summary>
/// A character's belongings. An item is named by the game's class for it
/// ("/Game/Vaesen/Blueprints/Items/BP_Item_LampOil.BP_Item_LampOil_C"); the API does not know what the items are.
/// </summary>
public sealed class CharacterInventory
{
    public const int MaxStacks = 200;

    /// <summary>The stacks carried, in the order the player has them.</summary>
    [JsonProperty("carried")]
    public List<ItemStack> Carried { get; set; } = [];

    /// <summary>What is worn or held, by slot ("Head", "MainHand").</summary>
    [JsonProperty("equipped")]
    public List<EquippedItem> Equipped { get; set; } = [];

    /// <summary>The kind of item on each quick key; null for an empty one.</summary>
    [JsonProperty("quickSlots")]
    public List<string?> QuickSlots { get; set; } = [];
}

public sealed class ItemStack
{
    [JsonProperty("item")]
    public string Item { get; set; } = "";

    [JsonProperty("quantity")]
    public int Quantity { get; set; } = 1;

    /// <summary>For a pouch: what is in it.</summary>
    [JsonProperty("contents", NullValueHandling = NullValueHandling.Ignore)]
    public List<ItemStack>? Contents { get; set; }
}

public sealed class EquippedItem
{
    [JsonProperty("slot")]
    public string Slot { get; set; } = "";

    [JsonProperty("item")]
    public string Item { get; set; } = "";
}

/// <summary>Where a character is (or was last): which world instance, and when it entered and left.</summary>
public sealed class CharacterLocation
{
    /// <summary>The world definition, e.g. "gyllencreutz".</summary>
    [JsonProperty("worldId")]
    public string WorldId { get; set; } = "";

    /// <summary>The instance: its GameLift game session name, e.g. "gyllencreutz-guild-{guid}".</summary>
    [JsonProperty("sessionName")]
    public string SessionName { get; set; } = "";

    [JsonProperty("enteredAt")]
    public DateTime EnteredAt { get; set; }

    /// <summary>When it left (logged out, lost the connection); null while it's in the world.</summary>
    [JsonProperty("leftAt", NullValueHandling = NullValueHandling.Ignore)]
    public DateTime? LeftAt { get; set; }
}

/// <summary>Changes to a character. Fields left null are kept as they are.</summary>
public sealed class UpdateCharacterRequest
{
    /// <summary>Renames the character (its name becomes "{firstName} {lastName}").</summary>
    [JsonProperty("firstName")]
    public string? FirstName { get; set; }

    /// <summary>Renames the character (its name becomes "{firstName} {lastName}").</summary>
    [JsonProperty("lastName")]
    public string? LastName { get; set; }

    /// <summary>"" clears the class.</summary>
    [JsonProperty("class")]
    public string? Class { get; set; }

    [JsonProperty("healthPoints")]
    public int? HealthPoints { get; set; }

    /// <summary>Replaces the attributes (all six).</summary>
    [JsonProperty("attributes")]
    public CharacterAttributes? Attributes { get; set; }

    /// <summary>Sets these skills; the others stay as they are.</summary>
    [JsonProperty("skills")]
    public Dictionary<string, int>? Skills { get; set; }

    /// <summary>Who made the change (stored as updatedBy). Optional.</summary>
    [JsonProperty("updatedByAccountId")]
    public string? UpdatedByAccountId { get; set; }
}

/// <summary>
/// An injury a character has. The game owns what the injuries are (its Vaesen Rules settings); the API keeps them.
/// </summary>
public sealed class CharacterInjury
{
    public const int MaxInjuries = 64;

    /// <summary>The game's id for the kind of injury ("SprainLeg").</summary>
    [JsonProperty("injuryDefinitionId")]
    public string InjuryDefinitionId { get; set; } = string.Empty;

    /// <summary>Where: a gameplay tag ("Injury.Location.Leg.Left").</summary>
    [JsonProperty("location")]
    public string Location { get; set; } = string.Empty;

    [JsonProperty("severity")]
    public string Severity { get; set; } = string.Empty;

    [JsonProperty("treated")]
    public bool Treated { get; set; }

    [JsonProperty("bleeding")]
    public bool Bleeding { get; set; }

    /// <summary>In-world minutes until it is healed.</summary>
    [JsonProperty("remainingHealTime")]
    public double RemainingHealTime { get; set; }

    /// <summary>In-world minutes until it worsens, untreated; 0 for one that does not.</summary>
    [JsonProperty("worsensIn")]
    public double WorsensIn { get; set; }

    [JsonProperty("permanent")]
    public bool Permanent { get; set; }

    [JsonProperty("appliedAtMysteryId")]
    public string? AppliedAtMysteryId { get; set; }
}

/// <summary>Checks and injuries a game server reports, a batch at a time, for balancing.</summary>
public sealed class RuleLogRequest
{
    public const int MaxEntries = 500;

    [JsonProperty("entries")]
    public List<Newtonsoft.Json.Linq.JObject> Entries { get; set; } = [];
}
