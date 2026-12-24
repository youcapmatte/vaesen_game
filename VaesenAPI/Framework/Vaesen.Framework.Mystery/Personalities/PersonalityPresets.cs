using Newtonsoft.Json;
using static Vaesen.Framework.Mystery.Personalities.Facets;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>What a facet or trait may be, both ends included.</summary>
public readonly record struct ScoreRange([property: JsonProperty("min")] int Min, [property: JsonProperty("max")] int Max)
{
    public static readonly ScoreRange Any = new(1, 5);

    public bool Contains(int value) => value >= Min && value <= Max;

    [JsonIgnore]
    public bool IsEmpty => Min > Max;

    public ScoreRange And(ScoreRange other) => new(Math.Max(Min, other.Min), Math.Min(Max, other.Max));
}

/// <summary>
/// A kind of person to ask for. It narrows some facets and leaves the rest open, so two people of one preset still
/// differ. What it says in words replaces the ready-made phrases and is a hint to a model that writes its own.
/// </summary>
public sealed class PersonalityPreset
{
    [JsonProperty("id")]
    public required string Id { get; init; }

    [JsonProperty("description")]
    public required string Description { get; init; }

    [JsonProperty("facets")]
    public IReadOnlyDictionary<string, ScoreRange> Facets { get; init; } = new Dictionary<string, ScoreRange>();

    /// <summary>What they do that is not a trait.</summary>
    [JsonProperty("habit", NullValueHandling = NullValueHandling.Ignore)]
    public string? Habit { get; init; }

    /// <summary>Not for children.</summary>
    [JsonProperty("adultOnly")]
    public bool AdultOnly { get; init; }

    [JsonIgnore]
    public string? UnderPressure { get; init; }

    [JsonIgnore]
    public string? WinsOver { get; init; }

    [JsonIgnore]
    public string? ShutsDown { get; init; }

    [JsonIgnore]
    public string? Speech { get; init; }

    [JsonIgnore]
    public string? Lying { get; init; }
}

/// <summary>The presets. They combine ("aggressive" and "heavyDrinker") as long as their ranges meet.</summary>
public static class PersonalityPresets
{
    public const string Aggressive = "aggressive";
    public const string Cheerful = "cheerful";
    public const string Cynical = "cynical";
    public const string Dreamer = "dreamer";
    public const string Dutiful = "dutiful";
    public const string Gossip = "gossip";
    public const string HeavyDrinker = "heavyDrinker";
    public const string Manipulative = "manipulative";
    public const string Melancholy = "melancholy";
    public const string Nervous = "nervous";
    public const string Proud = "proud";
    public const string Stern = "stern";
    public const string Timid = "timid";
    public const string Warmhearted = "warmhearted";

    /// <summary>The ids, for a model's output schema.</summary>
    public static readonly IReadOnlyList<string> All =
        [Aggressive, Cheerful, Cynical, Dreamer, Dutiful, Gossip, HeavyDrinker, Manipulative, Melancholy, Nervous, Proud, Stern, Timid, Warmhearted];

    public static readonly IReadOnlyList<PersonalityPreset> Definitions =
    [
        new()
        {
            Id = Aggressive, Description = "Quick to anger, domineering and hard on others.",
            Facets = Ranges((Assertiveness, 4, 5), (Politeness, 1, 2), (Compassion, 1, 2), (Volatility, 4, 5)),
            UnderPressure = "Pressed, you raise your voice, step closer, and make the other one pay for asking.",
            WinsOver = "You respect someone who stands their ground without mocking you.",
            ShutsDown = "Being laughed at, or told in front of others what to do, ends the talk.",
            Speech = "You speak loudly and in short sentences, and give orders where others would ask.",
            Lying = "You lie badly and cover it with anger.",
        },
        new()
        {
            Id = Cheerful, Description = "Light of heart, lively and easy to like.",
            Facets = Ranges((Sociability, 4, 5), (Energy, 4, 5), (Gloom, 1, 2)),
            UnderPressure = "Pressed, you joke, and when the jokes run out you go oddly quiet.",
            Speech = "You speak quickly and warmly, and laugh at your own remarks.",
        },
        new()
        {
            Id = Cynical, Description = "Expects the worst of people and says so.",
            Facets = Ranges((Trust, 1, 2), (Compassion, 1, 3), (Politeness, 1, 3)),
            WinsOver = "You soften to someone who admits what they want instead of dressing it up.",
            ShutsDown = "Fine words and noble motives make you stop listening.",
            Speech = "You are dry and sparing with words, and find the sting in most things.",
        },
        new()
        {
            Id = Dreamer, Description = "Lives half in stories and signs; unpractical.",
            Facets = Ranges((Imagination, 4, 5), (Artistry, 4, 5), (Orderliness, 1, 3)),
            WinsOver = "You open up to anyone who listens to your notions without smiling.",
            Speech = "You wander from the point, and stop in the middle of a sentence to follow a thought.",
        },
        new()
        {
            Id = Dutiful, Description = "Steady, conscientious and loyal to their place and people.",
            Facets = Ranges((Reliability, 4, 5), (Diligence, 4, 5), (Volatility, 1, 3)),
            UnderPressure = "Pressed, you fall back on what your duty is, and repeat it.",
            ShutsDown = "Being asked to go behind the back of those you serve closes your mouth.",
            Lying = "You hate to lie, and do it only for someone else's sake, stiffly.",
        },
        new()
        {
            Id = Gossip, Description = "Knows everyone's business and enjoys passing it on.",
            Facets = Ranges((Sociability, 4, 5), (Curiosity, 4, 5), (Reliability, 1, 3)),
            WinsOver = "A piece of news in exchange, and a good listener, will win you.",
            ShutsDown = "Being called a gossip offends you deeply.",
            Speech = "You lower your voice for the interesting parts and hurry past the rest.",
            Lying = "You do not lie so much as improve things.",
        },
        new()
        {
            Id = HeavyDrinker, Description = "Drinks too much, and is another person when drunk. Combines with most others.",
            Facets = Ranges((Diligence, 1, 3), (Reliability, 1, 3)),
            AdultOnly = true,
            Habit = "You drink most days, from the afternoon on. Sober, you are short-spoken, ashamed and quick to change the subject if it is mentioned. Drunk, whatever you are by nature comes out twice as strong.",
        },
        new()
        {
            Id = Manipulative, Description = "Charming on purpose; uses people and is rarely caught at it.",
            Facets = Ranges((Compassion, 1, 2), (Trust, 1, 2), (Assertiveness, 4, 5), (Volatility, 1, 2), (Anxiety, 1, 3)),
            UnderPressure = "Pressed, you stay pleasant, answer a slightly different question, and turn suspicion toward someone else.",
            WinsOver = "Nobody wins you, but you are generous with those who may be useful.",
            ShutsDown = "When you see that someone is not taken in, you become polite, brief and busy.",
            Speech = "You speak softly and attentively, use people's names, and let them think the idea was theirs.",
            Lying = "You lie smoothly, wrapped in things that are true.",
        },
        new()
        {
            Id = Melancholy, Description = "Weighed down by an old sorrow.",
            Facets = Ranges((Gloom, 4, 5), (Energy, 1, 3)),
            WinsOver = "You are moved by someone who is not in a hurry and does not try to cheer you.",
            ShutsDown = "Forced good cheer drives you back into yourself.",
            Speech = "You speak low, with long pauses, and let sentences die away.",
        },
        new()
        {
            Id = Nervous, Description = "Always on edge, easily frightened.",
            Facets = Ranges((Anxiety, 4, 5), (Assertiveness, 1, 3)),
            UnderPressure = "Pressed, you talk too much, contradict yourself, and look for the door.",
            WinsOver = "A calm voice, and being told that you have done nothing wrong, steadies you.",
            ShutsDown = "Threats and raised voices make you useless for the rest of the day.",
            Speech = "You begin again, correct yourself, and ask whether anyone else is listening.",
            Lying = "You lie poorly: you give too many details, and your hands betray you.",
        },
        new()
        {
            Id = Proud, Description = "Jealous of their standing and slow to admit a fault.",
            Facets = Ranges((Assertiveness, 4, 5), (Trust, 1, 3), (Politeness, 2, 4)),
            UnderPressure = "Pressed, you remind people of who you are.",
            WinsOver = "Being asked for your judgement, by someone who then takes it, wins you.",
            ShutsDown = "You will not forgive being treated as one of the common run.",
            Speech = "You choose your words with care, and correct other people's.",
        },
        new()
        {
            Id = Stern, Description = "Strict with themselves and with everyone else.",
            Facets = Ranges((Orderliness, 4, 5), (Reliability, 4, 5), (Compassion, 1, 3), (Volatility, 1, 3)),
            UnderPressure = "Pressed, you grow colder and quieter, and ask the questions yourself.",
            WinsOver = "You value punctuality, plain speech and someone who owns to a mistake.",
            ShutsDown = "Levity about serious matters ends the talk.",
            Speech = "You speak in few and finished sentences, and leave silences for others to fill.",
        },
        new()
        {
            Id = Timid, Description = "Shy, yielding and afraid to give offence.",
            Facets = Ranges((Assertiveness, 1, 2), (Sociability, 1, 2), (Politeness, 3, 5), (Volatility, 1, 3)),
            UnderPressure = "Pressed, you agree with whatever was said last, and look at the floor.",
            WinsOver = "Patience, and being spoken to alone, brings you out.",
            ShutsDown = "Being stared at by several people at once strikes you dumb.",
            Speech = "You speak quietly, in half sentences, and say you are sorry a great deal.",
            Lying = "You do not lie outright; you fall silent and hope nobody noticed.",
        },
        new()
        {
            Id = Warmhearted, Description = "Kind, trusting and quick to help.",
            Facets = Ranges((Compassion, 4, 5), (Trust, 3, 5), (Politeness, 3, 5)),
            WinsOver = "Anyone in trouble has your heart at once.",
            ShutsDown = "Cruelty to someone weaker is the one thing that makes you cold.",
            Speech = "You ask how people are, and wait for the answer.",
            Lying = "You lie only to spare someone, and it shows.",
        },
    ];

    private static readonly Dictionary<string, PersonalityPreset> ById = Definitions.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

    public static PersonalityPreset? Find(string id) => ById.GetValueOrDefault(id);

    /// <summary>The presets as a list for a prompt.</summary>
    public static string ForPrompt() => string.Join("; ", Definitions.Select(p => $"{p.Id} ({p.Description.TrimEnd('.').ToLowerInvariant()})"));

    private static Dictionary<string, ScoreRange> Ranges(params (string Facet, int Min, int Max)[] ranges) =>
        ranges.ToDictionary(r => r.Facet, r => new ScoreRange(r.Min, r.Max), StringComparer.Ordinal);
}
