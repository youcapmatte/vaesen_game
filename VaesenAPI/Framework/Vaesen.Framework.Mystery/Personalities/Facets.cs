using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

public static class Traits
{
    public const string Openness = "openness";
    public const string Conscientiousness = "conscientiousness";
    public const string Extraversion = "extraversion";
    public const string Agreeableness = "agreeableness";
    public const string Neuroticism = "neuroticism";

    public static readonly IReadOnlyList<string> All = [Openness, Conscientiousness, Extraversion, Agreeableness, Neuroticism];

    public static int Get(PersonalityProfile p, string trait) => trait switch
    {
        Openness => p.Openness,
        Conscientiousness => p.Conscientiousness,
        Extraversion => p.Extraversion,
        Agreeableness => p.Agreeableness,
        Neuroticism => p.Neuroticism,
        _ => throw new ArgumentOutOfRangeException(nameof(trait), trait, null),
    };

    public static PersonalityProfile Profile(IReadOnlyDictionary<string, int> values) => new()
    {
        Openness = values[Openness],
        Conscientiousness = values[Conscientiousness],
        Extraversion = values[Extraversion],
        Agreeableness = values[Agreeableness],
        Neuroticism = values[Neuroticism],
    };
}

/// <summary>One facet and what it means at 1, 2, 4 and 5; 3 is unremarkable and says nothing.</summary>
public sealed record Facet(string Id, string Trait, string VeryLow, string Low, string High, string VeryHigh)
{
    public string? Phrase(int value) => value switch { <= 1 => VeryLow, 2 => Low, 4 => High, >= 5 => VeryHigh, _ => null };
}

/// <summary>The fifteen facets, three to each of the Big Five.</summary>
public static class Facets
{
    public const string Curiosity = "curiosity";
    public const string Artistry = "artistry";
    public const string Imagination = "imagination";
    public const string Orderliness = "orderliness";
    public const string Diligence = "diligence";
    public const string Reliability = "reliability";
    public const string Sociability = "sociability";
    public const string Assertiveness = "assertiveness";
    public const string Energy = "energy";
    public const string Compassion = "compassion";
    public const string Politeness = "politeness";
    public const string Trust = "trust";
    public const string Anxiety = "anxiety";
    public const string Gloom = "gloom";
    public const string Volatility = "volatility";

    public static readonly IReadOnlyList<Facet> All =
    [
        new(Curiosity, Traits.Openness,
            "You have no use for new ideas; what was good enough for your parents is good enough for you.",
            "You seldom ask why; you like things you already understand.",
            "You like to know how things hang together, and you ask.",
            "You cannot leave a question alone until you have got to the bottom of it."),
        new(Artistry, Traits.Openness,
            "Songs, pictures and fine views are a waste of daylight to you.",
            "You look at what a thing is for, not whether it is beautiful.",
            "You notice what is beautiful, a tune or a turn in the weather, and say so.",
            "Beauty stops you in the middle of your work, and can bring you to tears."),
        new(Imagination, Traits.Openness,
            "You take everything exactly as it stands, and never suppose.",
            "You keep to plain facts and have little patience with fancies.",
            "You easily picture how things might be, or might have been.",
            "Your head is always full of stories, and you sometimes take them for true."),
        new(Orderliness, Traits.Conscientiousness,
            "Everything about you is a muddle, and you no longer see it.",
            "You are careless with your things and with the clock.",
            "You like everything in its place, and notice when it is not.",
            "Disorder is a torment to you; you put things straight even in other people's houses."),
        new(Diligence, Traits.Conscientiousness,
            "You do as little work as you can be made to do.",
            "You put off what is dull and are easily drawn away from it.",
            "You finish what you begin.",
            "You are never idle, and think poorly of those who are."),
        new(Reliability, Traits.Conscientiousness,
            "Your promises are worth nothing, and you hardly notice breaking them.",
            "You promise more easily than you keep.",
            "You do what you have said you will do.",
            "Your word is sacred to you, whatever it costs."),
        new(Sociability, Traits.Extraversion,
            "Company wears you out; you say what is needed and no more.",
            "You would rather listen than talk, and rather be alone than either.",
            "You like company and fall easily into talk.",
            "You talk to anyone, about anything, and hate to be alone."),
        new(Assertiveness, Traits.Extraversion,
            "You let others decide, and give way at the first push.",
            "You seldom speak up, even when you think something is wrong.",
            "You say what you think and expect to be heard.",
            "You take charge of every room, and do not readily give it back."),
        new(Energy, Traits.Extraversion,
            "You are slow and heavy in all you do; little stirs you.",
            "You move and speak at your own unhurried pace.",
            "You are lively and quick to take things up.",
            "You cannot sit still, and carry others along with you."),
        new(Compassion, Traits.Agreeableness,
            "Other people's troubles leave you cold.",
            "You think people mostly have themselves to blame.",
            "Other people's troubles move you, and you try to help.",
            "You feel others' pain as your own, and give away more than you can spare."),
        new(Politeness, Traits.Agreeableness,
            "You are rude to high and low, and enjoy it.",
            "You are blunt, and do not much mind whom it hurts.",
            "You are courteous and slow to quarrel.",
            "You would sooner suffer than give offence."),
        new(Trust, Traits.Agreeableness,
            "You take everyone for a liar until they have proved otherwise, and then you wonder what they are after.",
            "You are wary, and look for the motive behind a kindness.",
            "You think well of people until they give you cause not to.",
            "You believe what you are told, and it has cost you."),
        new(Anxiety, Traits.Neuroticism,
            "Hardly anything frightens you.",
            "You seldom worry; what comes, comes.",
            "You worry, and expect that things will go wrong.",
            "Dread is always with you; you start at noises and see danger everywhere."),
        new(Gloom, Traits.Neuroticism,
            "You are content with your lot, and sorrow never holds you long.",
            "You bear disappointments lightly.",
            "A sadness lies over you that others notice.",
            "You have little hope left, for yourself or for anyone."),
        new(Volatility, Traits.Neuroticism,
            "Nobody has ever seen you lose your temper.",
            "You keep an even temper.",
            "Your moods turn quickly, and people can tell.",
            "You flare up at a word, and may be sorry the moment after."),
    ];

    private static readonly Dictionary<string, Facet> ById = All.ToDictionary(f => f.Id, StringComparer.Ordinal);

    public static Facet? Find(string id) => ById.GetValueOrDefault(id);

    public static IReadOnlyList<Facet> Of(string trait) => All.Where(f => f.Trait == trait).ToList();
}
