using Newtonsoft.Json;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>Someone who needs a personality. Everything may be left out: then it is anyone at all.</summary>
public sealed class PersonalityRequest
{
    /// <summary>The caller's own id for them; needed, and unique, when several are asked for at once.</summary>
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>Who they are to others or in the story ("the bride's father").</summary>
    [JsonProperty("role")]
    public string Role { get; set; } = "";

    /// <summary>0: not known.</summary>
    [JsonProperty("age")]
    public int Age { get; set; }

    [JsonProperty("gender")]
    public string Gender { get; set; } = "";

    [JsonProperty("occupation")]
    public string Occupation { get; set; } = "";

    [JsonProperty("rank")]
    public string Rank { get; set; } = "";

    /// <summary>Anything else the words should agree with: what they want and fear, how they speak. No secrets of a case.</summary>
    [JsonProperty("about")]
    public string About { get; set; } = "";

    /// <summary>Ids of <see cref="PersonalityPresets"/>; several are combined.</summary>
    [JsonProperty("presets")]
    public List<string> Presets { get; set; } = [];

    /// <summary>Traits or facets that must have this value (1-5), by id.</summary>
    [JsonProperty("fixed")]
    public Dictionary<string, int> Fixed { get; set; } = new(StringComparer.Ordinal);

    /// <summary>One of <see cref="PersonalityDetails"/>.</summary>
    [JsonProperty("detail")]
    public string Detail { get; set; } = PersonalityDetails.Basic;

    /// <summary>May they have one deliberate exception to their nature? About one in three then does.</summary>
    [JsonProperty("allowException")]
    public bool AllowException { get; set; } = true;

    /// <summary>Null: a new one is drawn, and given back in the sheet.</summary>
    [JsonProperty("seed")]
    public int? Seed { get; set; }
}
