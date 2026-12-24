using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>A personality in ready-made words, from its numbers and presets alone: free, and always there to fall back on.</summary>
public static class PersonalityWords
{
    /// <summary>One facet's exceptions: when it turns down in someone high in it, and up in someone low.</summary>
    private static readonly Dictionary<string, (string[] WhenHigh, string[] WhenLow)> Exceptions = new(StringComparer.Ordinal)
    {
        [Facets.Politeness] = (
            ["You are courteous to everyone but tax collectors and bailiffs, to whom you are openly rude.", "Your good manners end when someone is cruel to an animal."],
            ["You are blunt with everyone, yet oddly gentle in your speech with the very old.", "You have no manners, except at a graveside."]),
        [Facets.Sociability] = (
            ["You love company, but let nobody near you on Sundays.", "You talk to everyone, yet fall silent whenever people sing."],
            ["You avoid people, but will talk for hours with a child.", "You say little, until the talk turns to horses."]),
        [Facets.Assertiveness] = (
            ["You give way to nobody, except to your own mother's opinion, even now.", "You command every room but become meek before a clergyman."],
            ["You give way in everything, but not where bread is wasted.", "You never raise your voice, except to defend someone smaller."]),
        [Facets.Compassion] = (
            ["You pity everyone, but have no mercy for thieves.", "You are kind to all but the idle."],
            ["You are hard on people, but cannot see an animal suffer.", "Little moves you, but a sick child does."]),
        [Facets.Trust] = (
            ["You trust everyone, but never anyone who sells something.", "You think well of people, but not of lawyers."],
            ["You trust nobody, but would lend your last coin to an old soldier.", "You doubt every word you hear, except from someone who works with their hands."]),
        [Facets.Anxiety] = (
            ["You fear most things, but not the dark: there you are quite calm.", "You worry about everything until there is real danger, and then your hands are steady."],
            ["Nothing frightens you but heights.", "You are calm in all things, except when there is thunder."]),
        [Facets.Volatility] = (
            ["Your temper is quick, but never touches children.", "You flare up at trifles, and meet real misfortune without a word."],
            ["You never lose your temper, except over cards.", "You are even-tempered until someone speaks ill of the dead."]),
        [Facets.Orderliness] = (
            ["You keep everything in order but your own accounts.", "You are strict about your things, but always late to church."],
            ["Your house is a muddle, but your tools hang in perfect order.", "You lose everything, but never a letter."]),
        [Facets.Curiosity] = (
            ["You ask about everything, but never about people's families.", "You want to know everything but the day's news from the capital."],
            ["You care nothing for news, but will ask anyone about America.", "You ask nothing, but always want to know where a stranger was born."]),
    };

    /// <summary>
    /// What stands out in them: first everything their presets asked for, then what is most marked. What is unremarkable is
    /// not said.
    /// </summary>
    public static List<string> Nature(PersonalitySheet sheet, int most = 5)
    {
        var asked = sheet.Presets.Select(PersonalityPresets.Find).OfType<PersonalityPreset>().SelectMany(p => p.Facets.Keys).ToHashSet(StringComparer.Ordinal);
        return Facets.All
            .Select((f, i) => (Facet: f, Value: sheet.Facets.GetValueOrDefault(f.Id, 3), Order: i))
            .Where(x => x.Value != 3)
            .OrderByDescending(x => asked.Contains(x.Facet.Id))
            .ThenByDescending(x => Math.Abs(x.Value - 3))
            .ThenBy(x => x.Order)
            .Take(Math.Max(most, asked.Count(id => sheet.Facets.GetValueOrDefault(id, 3) != 3)))
            .OrderBy(x => x.Order)
            .Select(x => x.Facet.Phrase(x.Value)!)
            .ToList();
    }

    /// <summary>Fills in every word of <paramref name="sheet"/>.</summary>
    public static void Write(PersonalitySheet sheet, bool allowException)
    {
        // Its own dice, so that changing the phrases never changes the numbers.
        var dice = new Random(unchecked(sheet.Seed * 31 + 17));
        var f = sheet.Facets;
        var presets = sheet.Presets.Select(PersonalityPresets.Find).OfType<PersonalityPreset>().ToList();
        string Say(Func<PersonalityPreset, string?> own, string otherwise) => presets.Select(own).FirstOrDefault(t => t is not null) ?? otherwise;

        var nature = Nature(sheet);
        sheet.Temperament = nature.Count > 0 ? string.Join(" ", nature) : "You are an ordinary, even sort of person, in most things like your neighbours.";
        sheet.UnderPressure = Say(p => p.UnderPressure,
            f[Facets.Volatility] >= 4 ? "Pressed, you lose your temper before you have thought."
            : f[Facets.Anxiety] >= 4 ? "Pressed, you grow flustered and say more than you meant about small things."
            : f[Facets.Assertiveness] <= 2 ? "Pressed, you shrink back and agree with whatever was said last."
            : f[Facets.Assertiveness] >= 4 ? "Pressed, you push back, and ask what business it is of theirs."
            : f[Facets.Sociability] <= 2 ? "Pressed, you say less and less."
            : "Pressed, you take a moment, and then answer as shortly as you can.");
        sheet.WinsOver = Say(p => p.WinsOver,
            f[Facets.Trust] <= 2 ? "You come round slowly, to someone who keeps a small promise first."
            : f[Facets.Compassion] >= 4 ? "Someone who is honest about being in need wins you over."
            : f[Facets.Curiosity] >= 4 ? "Someone who has something new to tell wins you over."
            : f[Facets.Diligence] >= 4 ? "Someone who lends a hand before asking for anything wins you over."
            : f[Facets.Sociability] >= 4 ? "Someone who sits down and has time for you wins you over."
            : "Common courtesy and plain dealing win you over.");
        sheet.ShutsDown = Say(p => p.ShutsDown,
            f[Facets.Politeness] >= 4 ? "Coarseness makes you stiff and brief."
            : f[Facets.Anxiety] >= 4 ? "Raised voices make you close up."
            : f[Facets.Assertiveness] >= 4 ? "Being ordered about ends your goodwill."
            : f[Facets.Trust] <= 2 ? "Flattery makes you close up."
            : f[Facets.Diligence] >= 4 ? "Having your time wasted ends the talk."
            : "Being talked down to ends your goodwill.");
        sheet.Speech = Say(p => p.Speech, string.Join(" ", new[]
        {
            f[Facets.Sociability] >= 4 ? "You speak freely and at length." : f[Facets.Sociability] <= 2 ? "You speak in few words." : "You speak plainly.",
            f[Facets.Energy] >= 4 ? "The words come fast." : f[Facets.Energy] <= 2 ? "You take your time over it." : "",
            f[Facets.Politeness] <= 2 ? "You do not soften what you say." : f[Facets.Politeness] >= 4 ? "You mind your manners." : "",
            f[Facets.Imagination] >= 4 ? "You often say what a thing is like." : "",
        }.Where(t => t.Length > 0)));
        sheet.Lying = Say(p => p.Lying,
            f[Facets.Reliability] >= 4 ? "You lie stiffly and unwillingly, and would rather say nothing."
            : f[Facets.Anxiety] >= 4 ? "You lie poorly, and are the first to hear it."
            : f[Facets.Compassion] <= 2 && f[Facets.Assertiveness] >= 3 ? "You lie easily, and look people in the eye."
            : f[Facets.Imagination] >= 4 ? "You lie with too many pretty details."
            : "You lie as most do: briefly, and changing the subject.");
        sheet.Habits = presets.Select(p => p.Habit).OfType<string>().ToList();
        sheet.Quirks = [];
        sheet.SampleLines = [];
        sheet.Exception = null;
        sheet.Detail = PersonalityDetails.Basic;

        if (allowException && ExceptionFacet(sheet) is { } facet)
        {
            var lines = f[facet] >= 4 ? Exceptions[facet].WhenHigh : Exceptions[facet].WhenLow;
            sheet.Exception = new PersonalityException { Facet = facet, Text = lines[dice.Next(lines.Length)] };
        }
    }

    /// <summary>
    /// The facet someone may go against, for about one in three; null for the rest. Only one that stands out, and never
    /// one a preset asked for: a manipulator with a soft spot is for whoever writes the story to decide.
    /// </summary>
    public static string? ExceptionFacet(PersonalitySheet sheet)
    {
        var dice = new Random(unchecked(sheet.Seed * 17 + 5));
        if (dice.Next(3) != 0)
        {
            return null;
        }

        var asked = sheet.Presets.Select(PersonalityPresets.Find).OfType<PersonalityPreset>().SelectMany(p => p.Facets.Keys).ToHashSet(StringComparer.Ordinal);
        var open = Facets.All.Where(x => Exceptions.ContainsKey(x.Id) && !asked.Contains(x.Id) && sheet.Facets[x.Id] != 3).ToList();
        return open.Count == 0 ? null : open[dice.Next(open.Count)].Id;
    }
}
