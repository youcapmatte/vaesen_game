using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>How well a character reads (KB-040), lowest first.</summary>
public static class Literacy
{
    public const string None = "none";
    public const string Reads = "reads";
    public const string Educated = "educated";
    public const string Scholar = "scholar";

    public static readonly IReadOnlyList<string> All = [None, Reads, Educated, Scholar];

    public static int Rank(string? value) => Math.Max(0, All.ToList().IndexOf(value ?? None));
}

/// <summary>How a character stands toward the old ways (KB-040), lowest first.</summary>
public static class Stances
{
    public const string Scoffs = "scoffs";
    public const string HalfBelieves = "halfBelieves";
    public const string Believes = "believes";
    public const string Practises = "practises";

    public static readonly IReadOnlyList<string> All = [Scoffs, HalfBelieves, Believes, Practises];

    public static int Rank(string? value) => Math.Max(0, All.ToList().IndexOf(value ?? Scoffs));
}

/// <summary>
/// The fixed traits that decide what a character could know of the world (KB-040). Audience rules read only this, so
/// who knows a world or local fact never depends on trust, tension or anything else that changes in play.
/// </summary>
public sealed class EpistemicProfile
{
    /// <summary>The level they live on; null for someone from elsewhere.</summary>
    public string? HomeLevelId { get; set; }

    public string? HomePlaceId { get; set; }

    public string Occupation { get; set; } = "";

    public string Rank { get; set; } = "";

    public int Age { get; set; }

    /// <summary>One of <see cref="Knowledge.Literacy"/>.</summary>
    public string Literacy { get; set; } = Knowledge.Literacy.Reads;

    /// <summary>One of <see cref="Stances"/>.</summary>
    public string Stance { get; set; } = Stances.HalfBelieves;

    /// <summary>Lore tier (0 to 3, KB-041) for creature families not named in <see cref="LoreTiers"/>.</summary>
    public int DefaultLoreTier { get; set; } = 1;

    /// <summary>Lore tier per creature family ("water-spirit").</summary>
    public Dictionary<string, int> LoreTiers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Worked out from the character's record, not written for them (until content writes profiles, KB-202).</summary>
    public bool Derived { get; set; }

    public int LoreTier(string family) => LoreTiers.TryGetValue(family, out var tier) ? tier : DefaultLoreTier;
}

/// <summary>A profile worked out from what a case and a roster already say about a person.</summary>
public static class EpistemicProfiles
{
    private static readonly string[] ScholarWords = ["docent", "professor", "scholar", "folklorist", "librarian", "archivist"];

    private static readonly string[] EducatedWords =
    [
        "vicar", "priest", "comminister", "curate", "pastor", "parson", "teacher", "schoolmaster", "doctor", "physician", "clerk", "sheriff",
        "constable", "länsman", "editor", "manager", "engineer", "surveyor", "merchant", "officer", "student", "lawyer", "judge", "apothecary",
        "inspector", "bookkeeper", "station master", "stationmaster",
    ];

    private static readonly string[] EducatedRanks = ["nobility", "gentry", "clergy", "burgher", "official"];

    private static readonly string[] OldWaysWords = ["wise woman", "cunning", "healer", "herbalist"];

    /// <summary>
    /// The profile of someone with this identity. <paramref name="loreFamilies"/> are the creature families they hold
    /// old knowledge of in the case (a knowledge entry with the source "lore").
    /// </summary>
    public static EpistemicProfile Derive(CharacterIdentity identity, string? homeLevelId, string? homePlaceId, string? rosterRole, IEnumerable<string> loreFamilies)
    {
        var occupation = identity.Occupation ?? "";
        var rank = identity.Rank ?? "";
        var scholar = Has(occupation, ScholarWords);
        var educated = scholar || Has(occupation, EducatedWords) || Has(rank, EducatedRanks) || rosterRole is RosterRoles.Clergy or RosterRoles.Official or RosterRoles.Teacher;
        var oldWays = rosterRole == RosterRoles.OldWays || Has(occupation, OldWaysWords);

        var profile = new EpistemicProfile
        {
            HomeLevelId = homeLevelId,
            HomePlaceId = homePlaceId,
            Occupation = occupation,
            Rank = rank,
            Age = identity.Age,
            Literacy = scholar ? Literacy.Scholar : educated ? Literacy.Educated : Literacy.Reads,
            // The educated have read their way out of the tales; a folklore scholar has read his way back in.
            Stance = oldWays ? Stances.Practises : scholar ? Stances.Believes : educated ? Stances.Scoffs : Stances.HalfBelieves,
            DefaultLoreTier = oldWays ? 2 : scholar ? 3 : educated ? 0 : 1,
            Derived = true,
        };
        foreach (var family in loreFamilies)
        {
            profile.LoreTiers[family] = Math.Max(2, profile.LoreTier(family));
            if (Stances.Rank(profile.Stance) < Stances.Rank(Stances.Believes))
            {
                profile.Stance = Stances.Believes;
            }
        }

        return profile;
    }

    private static bool Has(string text, IEnumerable<string> words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
}
