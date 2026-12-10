namespace Vaesen.Framework.Common.Models;

/// <summary>The "Characters" configuration section: game rules for characters.</summary>
public sealed class CharacterOptions
{
    public const string SectionName = "Characters";

    /// <summary>Vaesen's archetypes, used when configuration doesn't list classes.</summary>
    public static readonly IReadOnlyList<string> DefaultClasses =
    [
        "Academic",
        "Doctor",
        "Hunter",
        "Occultist",
        "Officer",
        "Priest",
        "Private Detective",
        "Servant",
        "Vagabond",
        "Writer",
    ];

    /// <summary>Classes a character can have. Empty means <see cref="DefaultClasses"/>.</summary>
    public List<string> Classes { get; set; } = [];

    public IReadOnlyList<string> EffectiveClasses => Classes.Count > 0 ? Classes : DefaultClasses;

    /// <summary>What a character of each class starts with. Empty means <see cref="Archetype.Defaults"/>.</summary>
    public List<Archetype> Archetypes { get; set; } = [];

    /// <summary>The class's archetype, or null for no class or one without an archetype (such a character starts at the plain values).</summary>
    public Archetype? ArchetypeOf(string? characterClass) =>
        (Archetypes.Count > 0 ? Archetypes : Archetype.Defaults).FirstOrDefault(a => string.Equals(a.Class, characterClass, StringComparison.OrdinalIgnoreCase));

    /// <summary>What a character's appearance may contain ("Characters:Appearance").</summary>
    public AppearanceOptions Appearance { get; set; } = new();
}
