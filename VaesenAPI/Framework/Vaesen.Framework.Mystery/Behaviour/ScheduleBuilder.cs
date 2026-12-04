using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>
/// Writes the week of everyone in a case who lives on its level (BH-020 to BH-025, BH-030). Three layers, each
/// holding over the one before: the everyday round of their occupation, their own habits where a draft gives them
/// (written by a model from their routine, and cleaned here), and what the case depends on. All of it is code but
/// the draft, and the same case and seed give the same week (BH-015).
/// </summary>
public static class ScheduleBuilder
{
    public static CaseSchedules Build(CasePacket packet, LevelDefinition level, CaseSchedules? draft = null)
    {
        var seed = packet.Brief.Seed != 0 ? packet.Brief.Seed : StableHash(packet.MysteryId);
        var schedules = new CaseSchedules
        {
            ArrivalWeekday = Weekdays.All.Contains(draft?.ArrivalWeekday ?? "") ? draft!.ArrivalWeekday : Weekdays.Tuesday,
            ArrivalTime = DayTimes.Parse(draft?.ArrivalTime) is >= 0 and < DayTimes.Day ? draft!.ArrivalTime : "10:00",
            Seed = seed,
        };

        foreach (var member in packet.Cast.Where(m => level.Places.Exists(p => p.Id == m.HomePlaceId)))
        {
            var person = new CastSchedule { CharacterId = member.CharacterId };
            person.Blocks.AddRange(Rounds.For(member, level, seed));

            var own = Clean((draft?.Find(member.CharacterId)?.Blocks ?? []).Where(b => b.Source == Sources.Own), packet, level);
            person.Blocks.AddRange(own.Where(b => !b.Commitment));
            // What a channel asks for goes under the case's own commitments: it never cuts one short.
            var committed = own.Where(b => b.Commitment).ToList();
            person.Blocks.AddRange(ForChannels(packet, member, person.Blocks, committed));
            person.Blocks.AddRange(committed);
            schedules.People.Add(person);
        }

        return schedules;
    }

    /// <summary>The affordances of a place: the level's, and those the case added to it.</summary>
    public static List<string> AffordancesOf(CasePacket packet, LevelPlace place) =>
        place.AllAffordances().Select(a => a.Id)
            .Concat(packet.Level.AddedAffordances.Where(a => a.PlaceId == place.Id).Select(a => a.Affordance.Id))
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A draft's blocks made safe: a place of the level, a spot that is at that place, times that read, no block over
    /// midnight. What cannot be mended is left out; the round underneath then shows through.
    /// </summary>
    public static List<ScheduleBlock> Clean(IEnumerable<ScheduleBlock> blocks, CasePacket packet, LevelDefinition level)
    {
        var cleaned = new List<ScheduleBlock>();
        foreach (var block in blocks)
        {
            var place = level.Places.Find(p => p.Id == block.PlaceId);
            var (from, to) = (DayTimes.Parse(block.From), DayTimes.Parse(block.To));
            if (place is null || from < 0 || to < 0 || from == to)
            {
                continue;
            }

            ScheduleBlock Part(int start, int end) => new()
            {
                Days = block.Days.Select(d => d.Trim().ToLowerInvariant()).Where(Weekdays.All.Contains).Distinct().ToList(),
                From = DayTimes.Format(start),
                To = DayTimes.Format(end),
                Activity = Activities.All.Contains(block.Activity) ? block.Activity : Activities.Work,
                PlaceId = place.Id,
                AffordanceId = AffordancesOf(packet, place).Contains(block.AffordanceId ?? "") ? block.AffordanceId : null,
                Commitment = block.Commitment,
                Reason = block.Reason.Trim(),
            };

            if (to > from)
            {
                cleaned.Add(Part(from, to));
            }
            else
            {
                // Over midnight: the evening of the days named, and the small hours of the same days. A draft that
                // means "Thursday night" gets Thursday's evening and Thursday's small hours; close enough for a round.
                cleaned.Add(Part(from, DayTimes.Day));
                if (to > 0)
                {
                    cleaned.Add(Part(0, to));
                }
            }
        }

        return cleaned;
    }

    /// <summary>
    /// The blocks a person's channels ask for (BH-012): a channel told at a place, and at a time of day where it names
    /// one, needs its source awake at that place then. Where the week so far already has them there, nothing is added.
    /// </summary>
    private static List<ScheduleBlock> ForChannels(CasePacket packet, CastMember member, List<ScheduleBlock> under, List<ScheduleBlock> over)
    {
        var added = new List<ScheduleBlock>();
        var working = new CastSchedule { CharacterId = member.CharacterId, Blocks = [.. under, .. over] };
        foreach (var channel in packet.Channels.Where(c => c.SourceCharacterId == member.CharacterId && !string.IsNullOrEmpty(c.PlaceId)))
        {
            if (Reachable(channel, working))
            {
                continue;
            }

            var words = TimeWords(channel);
            var window = words.Select(w => DayTimes.Windows.TryGetValue(w, out var found) ? found : ((int From, int To)?)null).FirstOrDefault(w => w is not null);
            var from = window?.From ?? 14 * 60;
            // An hour and a half inside the window, from its start; a night window starts late in the evening.
            var to = Math.Min(from + 90, DayTimes.Day);
            var block = new ScheduleBlock
            {
                Days = words.Contains("sunday") ? [Weekdays.Sunday] : [],
                From = DayTimes.Format(from),
                To = DayTimes.Format(to),
                Activity = Activities.Errand,
                PlaceId = channel.PlaceId!,
                AffordanceId = string.IsNullOrEmpty(channel.AffordanceId) ? null : channel.AffordanceId,
                Commitment = true,
                Reason = $"channel {channel.Id} is told here",
                Source = Sources.Channel,
            };
            added.Add(block);
            working.Blocks = [.. under, .. added, .. over];
        }

        return added;
    }

    public static List<string> TimeWords(CaseChannel channel) =>
        channel.Access.Requires.Select(AccessRequirement.Parse).Where(r => r?.Kind == AccessRequirement.Time).Select(r => r!.Value).ToList();

    /// <summary>
    /// Whether some day of the week has the channel's source awake at its place while every time word it names holds.
    /// </summary>
    public static bool Reachable(CaseChannel channel, CastSchedule schedule)
    {
        var words = TimeWords(channel);
        foreach (var weekday in Weekdays.All)
        {
            foreach (var stretch in DayPlan.Resolve(schedule, weekday))
            {
                if (stretch.Block is not { } block || block.PlaceId != channel.PlaceId || block.Activity == Activities.Sleep)
                {
                    continue;
                }

                for (var minute = stretch.From; minute < stretch.To; minute += DayPlan.Grain)
                {
                    if (words.TrueForAll(word => DayTimes.Holds(word, weekday, minute)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static int StableHash(string text)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in text)
            {
                hash = hash * 31 + c;
            }

            return hash & 0x7fffffff;
        }
    }
}

/// <summary>The everyday round of an occupation (BH-022): where a person of that trade is through an ordinary day.</summary>
public static class Rounds
{
    public const string Household = "household";
    public const string Farm = "farm";
    public const string Mine = "mine";
    public const string Watchman = "watchman";
    public const string Trade = "trade";

    /// <summary>Which round an occupation follows, from the words in it.</summary>
    public static string Kind(string occupation)
    {
        var text = occupation.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);
        return Has("watchman", "night watch") ? Watchman
            : Has("overseer", "miner", "mine labourer", "foreman") ? Mine
            : Has("wife", "maid", "housekeeper", "widow", "servant", "mistress") ? Household
            : Has("bergsman", "farmer", "farmhand", "freeholder", "crofter", "charcoal", "labourer") ? Farm
            : Trade;
    }

    /// <summary>The template of the place a trade is plied at, or null for one plied at home.</summary>
    public static string? Workplace(string occupation)
    {
        var text = occupation.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);
        return Has("overseer", "miner", "mine", "watchman") ? "mine"
            : Has("smith") ? "smithy"
            : Has("priest", "vicar", "sexton", "parish", "organist") ? "church"
            : Has("innkeeper", "serving", "taproom", "ostler") ? "inn"
            : Has("station", "railway", "telegraph") ? "railway-station"
            : Has("librarian", "reading society", "apothecary", "schoolmaster") ? "library"
            : null;
    }

    public static List<ScheduleBlock> For(CastMember member, LevelDefinition level, int seed)
    {
        var home = level.Places.Find(p => p.Id == member.HomePlaceId);
        if (home is null)
        {
            return [];
        }

        var occupation = member.Identity.Occupation;
        var kind = Kind(occupation);
        var work = level.Places.Find(p => p.TemplateId == Workplace(occupation) && p.Id != home.Id) ?? home;
        var inn = level.Places.Find(p => p.TemplateId == "inn");
        var church = level.Places.Find(p => p.TemplateId == "church");
        var servant = occupation.ToLowerInvariant() is var o && (o.Contains("maid") || o.Contains("farmhand") || o.Contains("servant"));
        var bed = servant ? Spot(home, "servants-quarters", "kitchen")
            : (member.HomeAffordanceId ?? "").Contains("guest-room", StringComparison.Ordinal) ? member.HomeAffordanceId
            : Spot(home, "parlour", "kitchen") ?? member.HomeAffordanceId;

        // Some evenings at the inn, by who they are: the same person, the same evenings (BH-015, BH-024).
        var dice = new Random(seed ^ ScheduleBuilder.StableHash(member.CharacterId));
        var innEvenings = inn is null || inn.Id == home.Id ? [] : Weekdays.All.Where(d => d != Weekdays.Sunday && dice.NextDouble() < 0.4).ToList();

        var blocks = new List<ScheduleBlock>();
        void Add(string from, string to, string activity, LevelPlace place, string? spot, List<string>? days = null) =>
            blocks.Add(new ScheduleBlock { From = from, To = to, Activity = activity, PlaceId = place.Id, AffordanceId = spot, Days = days ?? [], Source = Sources.Round });

        switch (kind)
        {
            case Watchman:
                Add("00:00", "06:00", Activities.Watch, work, Spot(work, "tool-shed", "spoil-heap", "counting-house"));
                Add("06:00", "07:00", Activities.Meal, home, Spot(home, "taproom", "kitchen"));
                Add("07:00", "13:00", Activities.Sleep, home, bed);
                Add("13:00", "17:00", Activities.Leisure, home, Spot(home, "taproom", "kitchen", "parlour"));
                Add("17:00", "18:00", Activities.Meal, home, Spot(home, "taproom", "kitchen"));
                Add("18:00", "24:00", Activities.Watch, work, Spot(work, "spoil-heap", "tool-shed", "counting-house"));
                break;
            case Mine:
                Add("00:00", "05:00", Activities.Sleep, home, bed);
                Add("05:00", "06:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("06:00", "12:00", Activities.Work, work, Spot(work, "counting-house", "workshop", "mine-shaft-1"));
                Add("12:00", "13:00", Activities.Meal, work, Spot(work, "counting-house", "bunkhouse"));
                Add("13:00", "17:30", Activities.Work, work, Spot(work, "mine-shaft-1", "workshop", "counting-house"));
                Add("17:30", "19:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("19:00", "21:30", Activities.Leisure, home, Spot(home, "parlour", "kitchen"));
                Add("21:30", "24:00", Activities.Sleep, home, bed);
                break;
            case Household:
                Add("00:00", "05:00", Activities.Sleep, home, bed);
                Add("05:00", "07:00", Activities.Work, home, Spot(home, "cowshed", "kitchen"));
                Add("07:00", "08:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("08:00", "12:00", Activities.Household, home, Spot(home, "kitchen", "cellar", "sacristy"));
                Add("12:00", "13:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("13:00", "16:30", Activities.Household, home, Spot(home, "yard", "garden", "well", "kitchen"));
                Add("16:30", "18:00", Activities.Work, home, Spot(home, "cowshed", "kitchen"));
                Add("18:00", "19:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("19:00", "21:30", Activities.Leisure, home, Spot(home, "parlour", "kitchen"));
                Add("21:30", "24:00", Activities.Sleep, home, bed);
                break;
            case Farm:
                Add("00:00", "05:30", Activities.Sleep, home, bed);
                Add("05:30", "07:00", Activities.Work, home, Spot(home, "stable", "cowshed", "yard"));
                Add("07:00", "08:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("08:00", "12:00", Activities.Work, home, Spot(home, "yard", "barn", "garden"));
                Add("12:00", "13:00", Activities.Meal, home, Spot(home, "kitchen"));
                Add("13:00", "17:00", Activities.Work, home, Spot(home, "barn", "drying-shed", "yard"));
                Add("17:00", "18:30", Activities.Work, home, Spot(home, "stable", "cowshed", "yard"));
                Add("18:30", "19:30", Activities.Meal, home, Spot(home, "kitchen"));
                Add("19:30", "21:30", Activities.Leisure, home, Spot(home, "parlour", "kitchen"));
                Add("21:30", "24:00", Activities.Sleep, home, bed);
                break;
            default:
                Add("00:00", "06:00", Activities.Sleep, home, bed);
                Add("06:00", "07:00", Activities.Meal, home, Spot(home, "kitchen", "taproom"));
                Add("07:00", "12:00", Activities.Work, work, Spot(work, "workshop", "forge", "office", "desk", "sacristy", "herb-store", "taproom", "kitchen"));
                Add("12:00", "13:00", Activities.Meal, home, Spot(home, "kitchen", "taproom"));
                Add("13:00", "18:00", Activities.Work, work, Spot(work, "forge", "workshop", "office", "reading-room", "garden", "taproom", "kitchen"));
                Add("18:00", "19:00", Activities.Meal, home, Spot(home, "kitchen", "taproom"));
                Add("19:00", "21:30", Activities.Leisure, home, Spot(home, "parlour", "kitchen", "taproom"));
                Add("21:30", "24:00", Activities.Sleep, home, bed);
                break;
        }

        if (kind != Watchman)
        {
            if (innEvenings.Count > 0 && kind != Household)
            {
                Add("19:30", "21:30", Activities.Leisure, inn!, Spot(inn!, "taproom"), innEvenings);
            }

            if (church is not null && church.Id != home.Id)
            {
                Add("10:00", "12:00", Activities.Worship, church, null, [Weekdays.Sunday]);
            }
        }

        return blocks;
    }

    /// <summary>The first spot at the place whose id ends with one of the names, or null for anywhere at the place.</summary>
    public static string? Spot(LevelPlace place, params string[] names)
    {
        var all = place.AllAffordances().Select(a => a.Id).ToList();
        foreach (var name in names)
        {
            if (all.Find(id => id.EndsWith("-" + name, StringComparison.Ordinal) || id == name) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
