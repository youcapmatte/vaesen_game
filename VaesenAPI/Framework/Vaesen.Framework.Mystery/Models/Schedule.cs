using Newtonsoft.Json;

namespace Vaesen.Framework.Mystery.Models;

/// <summary>
/// Where the people of a case are through the in-world week (Docs/NPC-Behaviour-Requirements.md, sections 4 and 5).
/// Written with the case and kept in the packet; the game server walks people by it. Null in a case from before
/// schedules existed.
/// </summary>
public sealed class CaseSchedules
{
    /// <summary>The weekday the Society arrives on: one of <see cref="Weekdays.All"/>.</summary>
    [JsonProperty("arrivalWeekday")]
    public string ArrivalWeekday { get; set; } = Weekdays.Tuesday;

    /// <summary>The time of day they arrive, "HH:mm".</summary>
    [JsonProperty("arrivalTime")]
    public string ArrivalTime { get; set; } = "10:00";

    /// <summary>What the variation in times was seeded with, so the same case gives the same days (BH-015).</summary>
    [JsonProperty("seed")]
    public int Seed { get; set; }

    [JsonProperty("people")]
    public List<CastSchedule> People { get; set; } = [];

    public CastSchedule? Find(string? characterId) => People.Find(p => p.CharacterId == characterId);
}

public sealed class CastSchedule
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    /// <summary>
    /// In order of weight: where two blocks cover the same time on the same day, the later one in the list holds.
    /// The everyday round comes first, the person's own habits after it, what the case depends on last.
    /// </summary>
    [JsonProperty("blocks")]
    public List<ScheduleBlock> Blocks { get; set; } = [];
}

public sealed class ScheduleBlock
{
    /// <summary>The weekdays it holds on; empty for every day.</summary>
    [JsonProperty("days")]
    public List<string> Days { get; set; } = [];

    /// <summary>"HH:mm", from 00:00.</summary>
    [JsonProperty("from")]
    public string From { get; set; } = "00:00";

    /// <summary>"HH:mm", up to 24:00. A block never crosses midnight: a night is two blocks.</summary>
    [JsonProperty("to")]
    public string To { get; set; } = "24:00";

    /// <summary>One of <see cref="Activities.All"/>.</summary>
    [JsonProperty("activity")]
    public string Activity { get; set; } = Activities.Work;

    [JsonProperty("placeId")]
    public string PlaceId { get; set; } = "";

    /// <summary>The spot at the place, where the level has one; otherwise anywhere at the place.</summary>
    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    /// <summary>The case depends on it (BH-030): an alibi, a channel that needs them there, a secret errand.</summary>
    [JsonProperty("commitment")]
    public bool Commitment { get; set; }

    /// <summary>
    /// Which layer wrote it: <see cref="Sources.Round"/>, <see cref="Sources.Own"/> or <see cref="Sources.Channel"/>.
    /// A schedule is built anew from its own blocks alone, so building twice gives the same week.
    /// </summary>
    [JsonProperty("source")]
    public string Source { get; set; } = Sources.Own;

    /// <summary>Why, for the gamemaster and the debug view. Never shown to a player and never put in a prompt.</summary>
    [JsonProperty("reason")]
    public string Reason { get; set; } = "";
}

public static class Sources
{
    /// <summary>The everyday round of their trade.</summary>
    public const string Round = "round";

    /// <summary>Their own habit or the case's commitment, as drafted from the finished case.</summary>
    public const string Own = "own";

    /// <summary>Added so a channel's source is at its place when it can be told.</summary>
    public const string Channel = "channel";
}

public static class Activities
{
    public const string Sleep = "sleep";
    public const string Work = "work";
    public const string Household = "household";
    public const string Meal = "meal";
    public const string Worship = "worship";
    public const string Errand = "errand";
    public const string Leisure = "leisure";
    public const string Watch = "watch";
    public const string Meeting = "meeting";

    public static readonly IReadOnlyList<string> All = [Sleep, Work, Household, Meal, Worship, Errand, Leisure, Watch, Meeting];
}

public static class Weekdays
{
    public const string Monday = "monday";
    public const string Tuesday = "tuesday";
    public const string Wednesday = "wednesday";
    public const string Thursday = "thursday";
    public const string Friday = "friday";
    public const string Saturday = "saturday";
    public const string Sunday = "sunday";

    public static readonly IReadOnlyList<string> All = [Monday, Tuesday, Wednesday, Thursday, Friday, Saturday, Sunday];

    public static int IndexOf(string? weekday) => Math.Max(0, All.ToList().IndexOf((weekday ?? "").Trim().ToLowerInvariant()));
}

/// <summary>
/// The in-world clock of one world instance (BH-100). The engine owns it; the game server reads it and never runs its
/// own. How long an in-world hour lasts in real time is not fixed and may change during play.
/// </summary>
public sealed class WorldClock
{
    public const string Running = "running";
    public const string Paused = "paused";

    /// <summary>Days since the Society arrived; 0 is the day of arrival.</summary>
    [JsonProperty("day")]
    public int Day { get; set; }

    [JsonProperty("weekday")]
    public string Weekday { get; set; } = Weekdays.Tuesday;

    /// <summary>Minutes since midnight, at <see cref="AsOfUtc"/>.</summary>
    [JsonProperty("minute")]
    public double Minute { get; set; } = 600;

    /// <summary>In-world minutes per real second while running.</summary>
    [JsonProperty("rate")]
    public double Rate { get; set; } = 0.5;

    [JsonProperty("mode")]
    public string Mode { get; set; } = Running;

    [JsonProperty("asOfUtc")]
    public DateTime AsOfUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Counts up on every skip, so a reader knows to place people anew and not walk them there (BH-102).</summary>
    [JsonProperty("skips")]
    public int Skips { get; set; }
}
