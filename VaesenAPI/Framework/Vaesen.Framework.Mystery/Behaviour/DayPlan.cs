using System.Globalization;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>The times of day a case speaks of ("time:night"), as hours on the clock.</summary>
public static class DayTimes
{
    public const int Day = 24 * 60;

    /// <summary>Each time word and when it holds, in minutes from midnight. Night runs over midnight.</summary>
    public static readonly IReadOnlyDictionary<string, (int From, int To)> Windows = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["dawn"] = (6 * 60, 7 * 60 + 30),
        ["morning"] = (7 * 60, 11 * 60),
        ["midday"] = (11 * 60, 13 * 60),
        ["day"] = (8 * 60, 17 * 60),
        ["dusk"] = (17 * 60, 18 * 60 + 30),
        ["evening"] = (17 * 60 + 30, 21 * 60),
        ["night"] = (21 * 60, 5 * 60),
    };

    /// <summary>"07:30" as minutes from midnight; "24:00" is the end of the day. -1 for what cannot be read.</summary>
    public static int Parse(string? text)
    {
        var parts = (text ?? "").Trim().Split(':');
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hour)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minute)
            && hour is >= 0 and <= 24 && minute is >= 0 and < 60 && hour * 60 + minute <= Day
            ? hour * 60 + minute
            : -1;
    }

    public static string Format(int minute) => string.Create(CultureInfo.InvariantCulture, $"{minute / 60:00}:{minute % 60:00}");

    /// <summary>Whether a time word holds at this minute of this weekday. An unknown word never holds.</summary>
    public static bool Holds(string word, string weekday, int minute)
    {
        if (word == "sunday")
        {
            return weekday == Weekdays.Sunday;
        }

        if (word == "weekday")
        {
            return weekday != Weekdays.Sunday;
        }

        return Windows.TryGetValue(word, out var window) && Within(window.From, window.To, minute);
    }

    /// <summary>The time words that hold now, for a channel's "time:" conditions.</summary>
    public static List<string> Now(string weekday, int minute) =>
        Windows.Keys.Append("sunday").Append("weekday").Where(word => Holds(word, weekday, minute)).ToList();

    private static bool Within(int from, int to, int minute) => from <= to ? minute >= from && minute < to : minute >= from || minute < to;
}

/// <summary>One stretch of a person's day once their blocks are laid over each other.</summary>
public sealed record PlanStretch(int From, int To, ScheduleBlock? Block)
{
    public bool Covers(int minute) => minute >= From && minute < To;
}

/// <summary>
/// A person's blocks resolved to one weekday (BH-020): later blocks in the list hold over earlier ones, so what the
/// case depends on, written last, is never pushed aside by the everyday round.
/// </summary>
public static class DayPlan
{
    /// <summary>The grain of a plan. Blocks are laid out to the nearest five minutes.</summary>
    public const int Grain = 5;

    public static bool On(ScheduleBlock block, string weekday) => block.Days.Count == 0 || block.Days.Contains(weekday);

    public static List<PlanStretch> Resolve(CastSchedule schedule, string weekday)
    {
        var slots = new ScheduleBlock?[DayTimes.Day / Grain];
        foreach (var block in schedule.Blocks.Where(b => On(b, weekday)))
        {
            var (from, to) = (DayTimes.Parse(block.From), DayTimes.Parse(block.To));
            if (from < 0 || to <= from)
            {
                continue;
            }

            for (var slot = from / Grain; slot < (to + Grain - 1) / Grain && slot < slots.Length; slot++)
            {
                slots[slot] = block;
            }
        }

        var stretches = new List<PlanStretch>();
        var start = 0;
        for (var slot = 1; slot <= slots.Length; slot++)
        {
            if (slot == slots.Length || !ReferenceEquals(slots[slot], slots[start]))
            {
                stretches.Add(new PlanStretch(start * Grain, slot * Grain, slots[start]));
                start = slot;
            }
        }

        return stretches;
    }

    /// <summary>The block a person is in at this minute of this weekday, or null where their week has a hole.</summary>
    public static ScheduleBlock? At(CastSchedule schedule, string weekday, int minute) =>
        Resolve(schedule, weekday).Find(s => s.Covers(Math.Clamp(minute, 0, DayTimes.Day - 1)))?.Block;
}
