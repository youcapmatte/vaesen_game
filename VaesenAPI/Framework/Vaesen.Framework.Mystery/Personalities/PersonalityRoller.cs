using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>
/// The numbers of a personality, drawn so that they belong to one person:
/// the five traits first, most of them near the middle and leaning together the way they do in people (the even-tempered
/// are more often kind and careful); then each facet within one point of its trait, so nobody is both calm and
/// neurotic; then pairs of facets from different traits that do not go together are drawn again.
/// </summary>
public static class PersonalityRoller
{
    private const double Spread = 0.85;
    private const int Tries = 400;

    /// <summary>Two facets that are not both high in one person.</summary>
    private static readonly (string A, string B)[] Clashes =
    [
        (Facets.Anxiety, Facets.Assertiveness),
        (Facets.Anxiety, Facets.Trust),
        (Facets.Gloom, Facets.Energy),
        (Facets.Gloom, Facets.Sociability),
        (Facets.Volatility, Facets.Politeness),
    ];

    private sealed record Shape(int Trait, int[] Facets, double Weight);

    /// <summary>The numbers for <paramref name="request"/>, or why there are none (<see cref="ErrorCodes.Invalid"/>).</summary>
    public static ResultBase<PersonalitySheet> Roll(PersonalityRequest request)
    {
        var ret = new ResultBase<PersonalitySheet>();
        var presets = new List<PersonalityPreset>();
        foreach (var id in request.Presets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (PersonalityPresets.Find(id) is not { } preset)
            {
                return ret.Fail($"There is no preset '{id}'. There are: {string.Join(", ", PersonalityPresets.All)}.", ErrorCodes.Invalid);
            }

            if (preset.AdultOnly && request.Age is > 0 and < 16)
            {
                return ret.Fail($"The preset '{preset.Id}' is not for a child of {request.Age}.", ErrorCodes.Invalid);
            }

            presets.Add(preset);
        }

        foreach (var (id, value) in request.Fixed)
        {
            if (!Traits.All.Contains(id) && Facets.Find(id) is null)
            {
                return ret.Fail($"There is no trait or facet '{id}'.", ErrorCodes.Invalid);
            }

            if (value is < 1 or > 5)
            {
                return ret.Fail($"'{id}' must be 1-5, not {value}.", ErrorCodes.Invalid);
            }
        }

        var ranges = new Dictionary<string, ScoreRange>(StringComparer.Ordinal);
        foreach (var facet in Facets.All)
        {
            var range = request.Fixed.TryGetValue(facet.Id, out var set) ? new ScoreRange(set, set) : ScoreRange.Any;
            foreach (var preset in presets.Where(p => p.Facets.ContainsKey(facet.Id)))
            {
                range = range.And(preset.Facets[facet.Id]);
            }

            if (range.IsEmpty)
            {
                return ret.Fail($"{Asked(request, presets)} cannot be one person: they do not agree on {facet.Id}.", ErrorCodes.Invalid);
            }

            ranges[facet.Id] = range;
        }

        var shapes = new Dictionary<string, List<Shape>>(StringComparer.Ordinal);
        foreach (var trait in Traits.All)
        {
            var range = request.Fixed.TryGetValue(trait, out var set) ? new ScoreRange(set, set) : ScoreRange.Any;
            shapes[trait] = Shapes(range, Facets.Of(trait).Select(f => ranges[f.Id]).ToArray());
            if (shapes[trait].Count == 0)
            {
                return ret.Fail($"{Asked(request, presets)} cannot be one person: nothing between 1 and 5 fits {trait} and its facets ({string.Join(", ", Facets.Of(trait).Select(f => f.Id))}).", ErrorCodes.Invalid);
            }
        }

        var seed = request.Seed ?? Random.Shared.Next();
        var dice = new Random(seed);
        for (var attempt = 0; attempt < Tries; attempt++)
        {
            var (traits, facets) = Draw(shapes, dice);

            // At first even a mild clash (both high) is drawn again. When what was asked for leans that way, only the
            // extreme ones are.
            var limit = attempt < Tries / 2 ? 8 : 10;
            if (Clashes.Any(c => facets[c.A] >= 4 && facets[c.B] >= 4 && facets[c.A] + facets[c.B] >= limit))
            {
                continue;
            }

            return ret.Ok(new PersonalitySheet
            {
                Traits = Traits.Profile(traits),
                Facets = facets,
                Presets = presets.Select(p => p.Id).ToList(),
                Seed = seed,
            });
        }

        return ret.Fail($"{Asked(request, presets)} cannot be one person: too much of it pulls in opposite directions.", ErrorCodes.Invalid);
    }

    /// <summary>
    /// Every way a trait and its three facets can look within the ranges: each facet at most one from the trait, and the
    /// trait their rounded average.
    /// </summary>
    private static List<Shape> Shapes(ScoreRange trait, ScoreRange[] facets)
    {
        var found = new List<Shape>();
        for (var t = trait.Min; t <= trait.Max; t++)
        {
            var near = facets.Select(f => f.And(new ScoreRange(t - 1, t + 1))).ToArray();
            for (var a = near[0].Min; a <= near[0].Max; a++)
            {
                for (var b = near[1].Min; b <= near[1].Max; b++)
                {
                    for (var c = near[2].Min; c <= near[2].Max; c++)
                    {
                        if (Math.Abs(a + b + c - 3 * t) <= 1)
                        {
                            var off = Math.Abs(a - t) + Math.Abs(b - t) + Math.Abs(c - t);
                            found.Add(new Shape(t, [a, b, c], Math.Pow(0.6, off)));
                        }
                    }
                }
            }
        }

        // The spread between facets is per trait value; how common the value itself is comes in the draw.
        return found.GroupBy(s => s.Trait).SelectMany(g => g.Select(s => s with { Weight = s.Weight / g.Sum(x => x.Weight) })).ToList();
    }

    private static (Dictionary<string, int> Traits, Dictionary<string, int> Facets) Draw(Dictionary<string, List<Shape>> shapes, Random dice)
    {
        // The two leanings the five traits share in people: steadiness (kind, careful, calm) and liveliness (open, outgoing).
        var steady = Gauss(dice) * 0.4;
        var lively = Gauss(dice) * 0.35;
        var traits = new Dictionary<string, int>(StringComparer.Ordinal);
        var facets = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var trait in Traits.All)
        {
            var centre = 3 + trait switch
            {
                Traits.Agreeableness or Traits.Conscientiousness => steady,
                Traits.Neuroticism => -steady,
                _ => lively,
            };
            var weights = shapes[trait].Select(s => s.Weight * Math.Exp(-Math.Pow(s.Trait - centre, 2) / (2 * Spread * Spread))).ToList();
            var roll = dice.NextDouble() * weights.Sum();
            var pick = 0;
            while (pick < weights.Count - 1 && (roll -= weights[pick]) > 0)
            {
                pick++;
            }

            var shape = shapes[trait][pick];
            traits[trait] = shape.Trait;
            var own = Facets.Of(trait);
            for (var i = 0; i < own.Count; i++)
            {
                facets[own[i].Id] = shape.Facets[i];
            }
        }

        return (traits, facets);
    }

    private static double Gauss(Random dice) =>
        Math.Sqrt(-2 * Math.Log(1 - dice.NextDouble())) * Math.Cos(2 * Math.PI * dice.NextDouble());

    private static string Asked(PersonalityRequest request, List<PersonalityPreset> presets) =>
        string.Join(" and ", new[]
        {
            presets.Count > 0 ? "The preset" + (presets.Count > 1 ? "s " : " ") + string.Join(" + ", presets.Select(p => p.Id)) : null,
            request.Fixed.Count > 0 ? (presets.Count > 0 ? "the fixed " : "The fixed ") + string.Join(", ", request.Fixed.Select(f => $"{f.Key} {f.Value}")) : null,
        }.OfType<string>().DefaultIfEmpty("This"));
}
