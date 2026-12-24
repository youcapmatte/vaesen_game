using Newtonsoft.Json;

namespace Vaesen.Framework.Mystery.Models;

/// <summary>
/// Who someone is by nature: the Big Five, their fifteen facets, and what that means in words. Made once by
/// <see cref="Personalities.IPersonalityService"/> and kept with the character, so they stay recognisable. The words
/// are written to the character ("You take your time before you answer"), because an NPC's prompt carries them as they are.
/// </summary>
public sealed class PersonalitySheet
{
    /// <summary>The five traits, each 1-5. Every facet is within one point of its trait.</summary>
    [JsonProperty("traits")]
    public PersonalityProfile Traits { get; set; } = new();

    /// <summary>The fifteen facets (<see cref="Personalities.Facets"/>) by id, each 1-5.</summary>
    [JsonProperty("facets")]
    public Dictionary<string, int> Facets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The presets it was made from (<see cref="Personalities.PersonalityPresets"/>).</summary>
    [JsonProperty("presets")]
    public List<string> Presets { get; set; } = [];

    /// <summary>What they do that is not a trait: how someone who drinks is sober, and drunk.</summary>
    [JsonProperty("habits")]
    public List<string> Habits { get; set; } = [];

    /// <summary>The one deliberate exception to their nature, or null: most people have none.</summary>
    [JsonProperty("exception", NullValueHandling = NullValueHandling.Ignore)]
    public PersonalityException? Exception { get; set; }

    [JsonProperty("temperament")]
    public string Temperament { get; set; } = "";

    [JsonProperty("underPressure")]
    public string UnderPressure { get; set; } = "";

    [JsonProperty("winsOver")]
    public string WinsOver { get; set; } = "";

    [JsonProperty("shutsDown")]
    public string ShutsDown { get; set; } = "";

    [JsonProperty("speech")]
    public string Speech { get; set; } = "";

    /// <summary>How they lie or dodge. Never whether: what a character may tell is the case's to decide.</summary>
    [JsonProperty("lying")]
    public string Lying { get; set; } = "";

    [JsonProperty("quirks")]
    public List<string> Quirks { get; set; } = [];

    /// <summary>Lines that sound like them; examples of manner, not things that happened.</summary>
    [JsonProperty("sampleLines")]
    public List<string> SampleLines { get; set; } = [];

    /// <summary>One of <see cref="PersonalityDetails"/>: who wrote the words. Basic when a model was asked and did not answer.</summary>
    [JsonProperty("detail")]
    public string Detail { get; set; } = PersonalityDetails.Basic;

    /// <summary>The same request with the same seed gives the same numbers.</summary>
    [JsonProperty("seed")]
    public int Seed { get; set; }
}

/// <summary>Where someone goes against their own nature ("calm, except near fire").</summary>
public sealed class PersonalityException
{
    /// <summary>The facet that turns round.</summary>
    [JsonProperty("facet")]
    public string Facet { get; set; } = "";

    /// <summary>What they are like then, and when and why, written to them.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}

/// <summary>Who writes the words of a <see cref="PersonalitySheet"/>. The numbers always come from code.</summary>
public static class PersonalityDetails
{
    /// <summary>Ready-made phrases: free, no model call.</summary>
    public const string Basic = "basic";

    /// <summary>The small model: ordinary people who can be talked to.</summary>
    public const string Light = "light";

    /// <summary>The creative model, knowing their part in the story.</summary>
    public const string Full = "full";

    public static readonly IReadOnlyList<string> All = [Basic, Light, Full];
}
