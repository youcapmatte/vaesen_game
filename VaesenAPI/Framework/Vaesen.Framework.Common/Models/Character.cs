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

    /// <summary>Willpower a new character starts with when none is given.</summary>
    public const int DefaultWillpower = 10;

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
    /// How well the character keeps their head, 1 to 20: what a Fear check is rolled against. A character saved before
    /// it existed has the default.
    /// </summary>
    [JsonProperty("willpower")]
    public int Willpower { get; set; } = DefaultWillpower;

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

    [JsonProperty("willpower")]
    public int? Willpower { get; set; }

    /// <summary>Who made the change (stored as updatedBy). Optional.</summary>
    [JsonProperty("updatedByAccountId")]
    public string? UpdatedByAccountId { get; set; }
}
