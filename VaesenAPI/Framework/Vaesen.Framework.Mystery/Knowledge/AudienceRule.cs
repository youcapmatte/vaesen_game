using System.Globalization;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>
/// Who could know a world or local fact (KB-043, KB-044): predicates on a character's fixed traits, all of which must
/// hold. "level:level-forsby-october", "literate", "loreTier:water-spirit&gt;=2", "stance&gt;=believes".
///
/// A condition on what changes in play (trust, a roll, a known fact) is not an audience rule and is refused here:
/// those say what a character will tell (<see cref="Disclosure"/>), never what they know.
/// </summary>
public sealed class AudienceRule
{
    public const string Everyone = "everyone";
    public const string Level = "level";
    public const string Occupation = "occupation";
    public const string Literate = "literate";
    public const string Educated = "educated";
    public const string LoreTier = "loreTier";
    public const string Stance = "stance";

    /// <summary>In the grammar, but waiting for data the engine does not hold yet. They parse, and hold for no one.</summary>
    public static readonly IReadOnlyList<string> NotYet = ["region", "knowsPlace", "rank", "institution", "ageAtEvent", "sinceEvent"];

    private readonly List<Func<EpistemicProfile, bool>> _tests = [];

    private AudienceRule(IReadOnlyList<string> predicates)
    {
        Predicates = predicates;
    }

    public IReadOnlyList<string> Predicates { get; }

    /// <summary>Why the rule cannot be used; empty when it can.</summary>
    public List<string> Errors { get; } = [];

    /// <summary>Predicates that parse but cannot be evaluated yet (<see cref="NotYet"/>).</summary>
    public List<string> Unsupported { get; } = [];

    public bool IsValid => Errors.Count == 0;

    public static AudienceRule For(params string[] predicates) => Parse(predicates);

    public static AudienceRule Parse(IEnumerable<string> predicates)
    {
        var list = predicates.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var rule = new AudienceRule(list);
        if (list.Count == 0)
        {
            rule.Errors.Add("An audience rule needs at least one predicate; write 'everyone' for a fact anyone knows.");
        }

        foreach (var predicate in list)
        {
            rule.Add(predicate);
        }

        return rule;
    }

    /// <summary>Whether someone with this profile could know the fact. An invalid rule holds for no one.</summary>
    public bool Holds(EpistemicProfile profile) => IsValid && _tests.TrueForAll(test => test(profile));

    private void Add(string predicate)
    {
        if (AccessRequirement.Parse(predicate) is not null || predicate.StartsWith("tension", StringComparison.Ordinal))
        {
            Errors.Add($"'{predicate}' is a disclosure condition. An audience rule may use only fixed traits: who could know, not who is told.");
            return;
        }

        var (kind, value) = Split(predicate);
        switch (kind)
        {
            case Everyone when value.Length == 0:
                _tests.Add(_ => true);
                return;
            case Literate when value.Length == 0:
                _tests.Add(p => Literacy.Rank(p.Literacy) >= Literacy.Rank(Literacy.Reads));
                return;
            case Educated when value.Length == 0:
                _tests.Add(p => Literacy.Rank(p.Literacy) >= Literacy.Rank(Literacy.Educated));
                return;
            case Level when value.Length > 0:
                _tests.Add(p => p.HomeLevelId == value);
                return;
            case Occupation when value.Length > 0:
                _tests.Add(p => p.Occupation.Contains(value, StringComparison.OrdinalIgnoreCase));
                return;
            case LoreTier when AtLeast(value) is (var family, var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tier):
                _tests.Add(p => p.LoreTier(family) >= tier);
                return;
            case Stance when Stances.All.Contains(value):
                _tests.Add(p => Stances.Rank(p.Stance) >= Stances.Rank(value));
                return;
        }

        if (NotYet.Contains(kind))
        {
            Unsupported.Add(predicate);
            _tests.Add(_ => false);
            return;
        }

        Errors.Add($"'{predicate}' is not an audience predicate. Allowed: everyone, level:<id>, occupation:<word>, literate, educated, "
            + $"loreTier:<family>>=<0-3>, stance>=<{string.Join("|", Stances.All)}>.");
    }

    /// <summary>"level:x" is (level, x); "stance>=believes" is (stance, believes); "literate" is (literate, "").</summary>
    private static (string Kind, string Value) Split(string predicate)
    {
        var colon = predicate.IndexOf(':', StringComparison.Ordinal);
        var atLeast = predicate.IndexOf(">=", StringComparison.Ordinal);
        return colon > 0 && (atLeast < 0 || colon < atLeast) ? (predicate[..colon], predicate[(colon + 1)..].Trim())
            : atLeast > 0 ? (predicate[..atLeast].Trim(), predicate[(atLeast + 2)..].Trim())
            : (predicate, "");
    }

    private static (string Left, string Right)? AtLeast(string value)
    {
        var at = value.IndexOf(">=", StringComparison.Ordinal);
        return at > 0 ? (value[..at].Trim(), value[(at + 2)..].Trim()) : null;
    }
}
