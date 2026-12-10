using Newtonsoft.Json;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// An investigator's attributes, each 1 to 10. They belong to the character, and so to its guild: whoever plays it
/// plays with these. Sight is one of them but does not grow like the others (only from meeting vaesen).
/// </summary>
public sealed class CharacterAttributes
{
    public const int Min = 1;
    public const int Max = 10;

    [JsonProperty("physique")]
    public int Physique { get; set; } = 4;

    [JsonProperty("precision")]
    public int Precision { get; set; } = 4;

    [JsonProperty("logic")]
    public int Logic { get; set; } = 4;

    [JsonProperty("empathy")]
    public int Empathy { get; set; } = 4;

    [JsonProperty("resolve")]
    public int Resolve { get; set; } = 4;

    [JsonProperty("sight")]
    public int Sight { get; set; } = 1;

    [JsonIgnore]
    public IEnumerable<int> All => [Physique, Precision, Logic, Empathy, Resolve, Sight];

    public CharacterAttributes Copy() => (CharacterAttributes)MemberwiseClone();
}

/// <summary>What a character of a class starts with ("Characters:Archetypes"). The game has the kit and the talent.</summary>
public sealed class Archetype
{
    /// <summary>The class it is for, as in <see cref="CharacterOptions.EffectiveClasses"/>.</summary>
    public string Class { get; set; } = "";

    /// <summary>"physique", "precision", "logic", "empathy" or "resolve".</summary>
    public string KeyAttribute { get; set; } = "";

    public CharacterAttributes Attributes { get; set; } = new();

    /// <summary>Starting skills by the game's skill tag ("Skill.Logic.Medicine"), each 0 to 100.</summary>
    public Dictionary<string, int> Skills { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The setting's archetypes, used when configuration lists none: the key attribute at 6 or 7, the others 3 to 5.</summary>
    public static readonly IReadOnlyList<Archetype> Defaults =
    [
        Make("Academic", "logic", 3, 4, 7, 4, 4, 1, ("Skill.Logic.History", 40), ("Skill.Logic.NaturalScience", 30), ("Skill.Logic.Language.Latin", 40), ("Skill.Logic.Investigation", 20)),
        Make("Doctor", "logic", 3, 5, 6, 4, 4, 1, ("Skill.Logic.Medicine", 40), ("Skill.Precision.FirstAid", 40), ("Skill.Precision.Surgery", 30), ("Skill.Logic.NaturalScience", 20)),
        Make("Hunter", "precision", 5, 7, 3, 3, 4, 1, ("Skill.Precision.Rifle", 40), ("Skill.Travel.Tracking", 40), ("Skill.Travel.Survival", 30), ("Skill.Precision.Stealth", 20)),
        Make("Occultist", "empathy", 3, 4, 5, 6, 4, 3, ("Skill.Logic.Folklore", 40), ("Skill.Empathy.Observation", 30), ("Skill.Resolve.Concentration", 30), ("Skill.Logic.Herbalism", 20)),
        Make("Officer", "precision", 5, 6, 4, 3, 5, 1, ("Skill.Precision.Pistol", 40), ("Skill.Physique.MeleeWeapons", 30), ("Skill.Empathy.Intimidation", 30), ("Skill.Travel.Riding", 30)),
        Make("Priest", "resolve", 3, 3, 4, 5, 7, 2, ("Skill.Logic.Theology", 40), ("Skill.Resolve.Faith", 40), ("Skill.Empathy.Inspiration", 30), ("Skill.Logic.Language.Latin", 20)),
        Make("Private Detective", "logic", 4, 4, 6, 5, 4, 1, ("Skill.Logic.Investigation", 40), ("Skill.Logic.Vigilance", 30), ("Skill.Empathy.Inquiry", 30), ("Skill.Precision.Lockpicking", 20)),
        Make("Servant", "physique", 6, 4, 3, 5, 5, 1, ("Skill.Physique.Endurance", 40), ("Skill.Physique.Brawling", 30), ("Skill.Empathy.Etiquette.Nobility", 30), ("Skill.Empathy.Observation", 20)),
        Make("Vagabond", "physique", 6, 5, 3, 4, 4, 2, ("Skill.Travel.Survival", 40), ("Skill.Precision.Stealth", 30), ("Skill.Precision.SleightOfHand", 30), ("Skill.Empathy.Manipulation", 20)),
        Make("Writer", "empathy", 3, 4, 5, 7, 4, 1, ("Skill.Empathy.Persuasion", 40), ("Skill.Empathy.Performance", 30), ("Skill.Empathy.Inquiry", 30), ("Skill.Logic.History", 20)),
    ];

    private static Archetype Make(string name, string key, int physique, int precision, int logic, int empathy, int resolve, int sight, params (string Tag, int Value)[] skills) => new()
    {
        Class = name,
        KeyAttribute = key,
        Attributes = new CharacterAttributes { Physique = physique, Precision = precision, Logic = logic, Empathy = empathy, Resolve = resolve, Sight = sight },
        Skills = skills.ToDictionary(s => s.Tag, s => s.Value, StringComparer.Ordinal),
    };
}
