using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Services;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>A change to a world's clock. Every field is optional; what is left out stays as it is.</summary>
public sealed class ClockChange
{
    /// <summary><see cref="WorldClock.Running"/> or <see cref="WorldClock.Paused"/>.</summary>
    [JsonProperty("mode")]
    public string? Mode { get; set; }

    /// <summary>In-world minutes per real second.</summary>
    [JsonProperty("rate")]
    public double? Rate { get; set; }

    /// <summary>Skip forward to the next time the clock shows this, "HH:mm" (BH-102).</summary>
    [JsonProperty("skipTo")]
    public string? SkipTo { get; set; }

    /// <summary>Skip forward by this many in-world minutes.</summary>
    [JsonProperty("skipMinutes")]
    public int? SkipMinutes { get; set; }

    /// <summary>Start the world's time over at the Society's arrival in the case named with the call, running.</summary>
    [JsonProperty("reset")]
    public bool Reset { get; set; }
}

/// <summary>One stretch of one person's day, as the game server walks it.</summary>
public sealed class PlannedStretch
{
    [JsonProperty("from")]
    public int From { get; set; }

    [JsonProperty("to")]
    public int To { get; set; }

    [JsonProperty("activity")]
    public string Activity { get; set; } = "";

    [JsonProperty("placeId")]
    public string PlaceId { get; set; } = "";

    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    [JsonProperty("commitment")]
    public bool Commitment { get; set; }
}

public sealed class PlannedPerson
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("homePlaceId")]
    public string? HomePlaceId { get; set; }

    /// <summary>By weekday: the day in order, with no holes.</summary>
    [JsonProperty("days")]
    public Dictionary<string, List<PlannedStretch>> Days { get; set; } = [];
}

/// <summary>A clue of the case that no person tells, and where it is. What it shows is given only when it is found.</summary>
public sealed class CaseClue
{
    [JsonProperty("channelId")]
    public string ChannelId { get; set; } = "";

    [JsonProperty("placeId")]
    public string PlaceId { get; set; } = "";

    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    /// <summary>The skills it takes a roll with to find, if any ("investigation").</summary>
    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];
}

/// <summary>One thing the players of a case have learned, in words, and how they came by it.</summary>
public sealed class CaseNote
{
    [JsonProperty("factId")]
    public string FactId { get; set; } = "";

    [JsonProperty("text")]
    public string Text { get; set; } = "";

    /// <summary>"Johan August Blom told you", "Found at the Hyttbacken cowshed".</summary>
    [JsonProperty("from")]
    public string From { get; set; } = "";
}

/// <summary>The players' notebook for a case: what the hook told them and what the ledger holds. Theirs to see.</summary>
public sealed class CaseNotes
{
    [JsonProperty("title")]
    public string Title { get; set; } = "";

    [JsonProperty("notes")]
    public List<CaseNote> Notes { get; set; } = [];
}

/// <summary>What the game server needs to walk a case's people: the clock, and everyone's week.</summary>
public sealed class CaseBehaviour
{
    [JsonProperty("clock")]
    public WorldClock Clock { get; set; } = new();

    /// <summary>The time words that hold now ("night", "weekday"), for channels that name a time.</summary>
    [JsonProperty("times")]
    public List<string> Times { get; set; } = [];

    [JsonProperty("people")]
    public List<PlannedPerson> People { get; set; } = [];

    [JsonProperty("clues")]
    public List<CaseClue> Clues { get; set; } = [];
}

/// <summary>
/// The clock of each Society's world and the weeks of the people in its cases, for the game server (BH-100). Clocks
/// are kept in memory and in a file beside the cases, so a restart of the API does not turn the day back.
/// </summary>
public sealed class BehaviourService(ICasePacketStore cases, IContentStore content, IOptions<MysteryOptions> options, Knowledge.KnowledgeWriter? writer = null)
{
    private readonly ConcurrentDictionary<string, WorldClock> clocks = new(StringComparer.Ordinal);
    private readonly object gate = new();

    /// <summary>The clock moved on to this moment. Pure, so it can be tested without waiting.</summary>
    public static WorldClock Advance(WorldClock clock, DateTime nowUtc)
    {
        var moved = new WorldClock { Day = clock.Day, Weekday = clock.Weekday, Minute = clock.Minute, Rate = clock.Rate, Mode = clock.Mode, AsOfUtc = nowUtc, Skips = clock.Skips };
        if (clock.Mode == WorldClock.Running && nowUtc > clock.AsOfUtc)
        {
            moved.Minute += (nowUtc - clock.AsOfUtc).TotalSeconds * Math.Max(0, clock.Rate);
        }

        return Roll(moved);
    }

    /// <summary>Carries minutes past midnight into days.</summary>
    public static WorldClock Roll(WorldClock clock)
    {
        while (clock.Minute >= DayTimes.Day)
        {
            clock.Minute -= DayTimes.Day;
            clock.Day++;
            clock.Weekday = Weekdays.All[(Weekdays.IndexOf(clock.Weekday) + 1) % 7];
        }

        return clock;
    }

    /// <summary>The clock after a change. A skip only moves the clock: trust and the like are untouched by it.</summary>
    public static WorldClock Apply(WorldClock clock, ClockChange change, DateTime nowUtc)
    {
        var next = Advance(clock, nowUtc);
        if (change.Mode is WorldClock.Running or WorldClock.Paused)
        {
            next.Mode = change.Mode;
        }

        if (change.Rate is { } rate && rate >= 0)
        {
            next.Rate = rate;
        }

        var skip = change.SkipMinutes ?? 0;
        if (DayTimes.Parse(change.SkipTo) is var target and >= 0 and < DayTimes.Day)
        {
            skip += (int)Math.Ceiling(((target - next.Minute) % DayTimes.Day + DayTimes.Day) % DayTimes.Day);
        }

        if (skip > 0)
        {
            next.Minute += skip;
            next.Skips++;
        }

        return Roll(next);
    }

    public async Task<ResultBase<WorldClock>> ClockAsync(string societyId, string? mysteryId, ClockChange? change, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<WorldClock>();
        if (string.IsNullOrWhiteSpace(societyId) || societyId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return ret.Fail("A societyId is required.", ErrorCodes.Invalid);
        }

        CaseSchedules? schedules = null;
        if (change?.Reset == true)
        {
            lock (gate)
            {
                clocks.TryRemove(societyId, out _);
                try
                {
                    File.Delete(Path.Combine(Folder, societyId + ".json"));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // The clock in memory is new all the same.
                }
            }
        }

        if (!clocks.ContainsKey(societyId) && Load(societyId) is null && !string.IsNullOrWhiteSpace(mysteryId))
        {
            var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
            schedules = stored.Success ? stored.Result?.Packet.Schedules : null;
        }

        lock (gate)
        {
            var now = DateTime.UtcNow;
            var clock = clocks.GetOrAdd(societyId, id => Load(id) ?? new WorldClock
            {
                // A new world starts when the Society arrives.
                Weekday = schedules?.ArrivalWeekday ?? Weekdays.Tuesday,
                Minute = Math.Max(0, DayTimes.Parse(schedules?.ArrivalTime ?? "10:00")),
                AsOfUtc = now,
            });
            var before = clock.Skips;
            clock = change is null ? Advance(clock, now) : Apply(clock, change, now);
            if (change?.Reset == true)
            {
                // Readers place people anew after a reset, as after a skip.
                clock.Skips = Math.Max(clock.Skips, before) + 1 + (int)(now.Ticks % 1000);
            }

            clocks[societyId] = clock;
            if (change is not null || clock.Day != (Load(societyId)?.Day ?? -1))
            {
                Save(societyId, clock);
            }

            return ret.Ok(clock);
        }
    }

    public async Task<ResultBase<CaseBehaviour>> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CaseBehaviour>();
        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        var schedules = packet.Schedules;
        if (schedules is null)
        {
            // A case from before schedules existed still gets the everyday rounds and what its channels ask for.
            var pack = await content.GetPackAsync(options.Value.SettingId, cancellationToken).ConfigureAwait(false);
            if (pack.Result?.FindLevel(packet.Level.LevelId) is not { } level)
            {
                return ret.Fail("The case's level is not in the content.", ErrorCodes.NotFound);
            }

            schedules = ScheduleBuilder.Build(packet, level);
        }

        var clock = await ClockAsync(societyId, mysteryId, null, cancellationToken).ConfigureAwait(false);
        if (!clock.Success || clock.Result is null)
        {
            return ret.Fail(clock.ErrorMessage, clock.ErrorCode);
        }

        return ret.Ok(new CaseBehaviour
        {
            Clock = clock.Result,
            Times = DayTimes.Now(clock.Result.Weekday, (int)clock.Result.Minute),
            Clues = packet.Channels.Where(c => string.IsNullOrEmpty(c.SourceCharacterId) && !string.IsNullOrEmpty(c.PlaceId)).Select(c => new CaseClue
            {
                ChannelId = c.Id,
                PlaceId = c.PlaceId!,
                AffordanceId = string.IsNullOrEmpty(c.AffordanceId) ? null : c.AffordanceId,
                Rolls = c.Access.Requires.Select(Knowledge.AccessRequirementReader.RollOf).Where(r => r is not null).Select(r => r!).ToList(),
            }).ToList(),
            People = schedules.People.Select(person => new PlannedPerson
            {
                CharacterId = person.CharacterId,
                Name = packet.FindCast(person.CharacterId)?.Name ?? "",
                HomePlaceId = packet.FindCast(person.CharacterId)?.HomePlaceId,
                Days = Weekdays.All.ToDictionary(day => day, day => DayPlan.Resolve(person, day).Where(s => s.Block is not null).Select(s => new PlannedStretch
                {
                    From = s.From,
                    To = s.To,
                    Activity = s.Block!.Activity,
                    PlaceId = s.Block.PlaceId,
                    AffordanceId = s.Block.AffordanceId,
                    Commitment = s.Block.Commitment,
                }).ToList()),
            }).ToList(),
        });
    }

    /// <summary>
    /// What the players have learned in a case so far, in the order they learned it: what they were told when the
    /// case was brought to them, then everything in the ledger. Only what they already hold, so it may be shown to them.
    /// </summary>
    public async Task<ResultBase<CaseNotes>> NotesAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CaseNotes>();
        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        // Headed by the place, never by the case's title: a title can give the answer away.
        var level = (await content.GetPackAsync(options.Value.SettingId, cancellationToken).ConfigureAwait(false)).Result?.FindLevel(packet.Level.LevelId);
        var notes = new CaseNotes { Title = level is null ? "Case notes" : $"Notes: {level.Name}" };
        var giver = packet.FindCast(packet.Hook.HookGiverId)?.Name;
        foreach (var factId in Knowledge.Disclosure.OpeningFacts(packet))
        {
            if (packet.FindFact(factId) is { } fact)
            {
                notes.Notes.Add(new CaseNote { FactId = fact.Id, Text = fact.Statement, From = giver is null ? "Known from the start" : $"{giver} told you" });
            }
        }

        if (writer is not null)
        {
            var ledger = await writer.LedgerAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
            foreach (var entry in ledger.Entries.Where(e => !notes.Notes.Exists(n => n.FactId == e.FactId)))
            {
                if (packet.FindFact(entry.FactId) is not { } fact)
                {
                    continue;
                }

                var teller = packet.FindCast(entry.SourceCharacterId)?.Name;
                var channel = packet.FindChannel(entry.ChannelId);
                var place = level?.Places.Find(p => p.Id == channel?.PlaceId)?.Name;
                notes.Notes.Add(new CaseNote
                {
                    FactId = fact.Id,
                    // What they saw or heard, where the ledger says how it reached them: the fact's own statement is
                    // the gamemaster's, and can say more than one clue showed.
                    Text = channel?.Reveal is { Length: > 0 } reveal ? reveal : fact.Statement,
                    From = teller is not null ? $"{teller} told you" : place is not null ? $"Found at {place}" : "Found",
                });
            }
        }

        return ret.Ok(notes);
    }

    /// <summary>A player at a clue's place looks for it, at the time the world's clock shows.</summary>
    public async Task<ResultBase<Knowledge.FoundOutcome>> FoundAsync(string societyId, string mysteryId, string channelId, List<string>? rolls, CancellationToken cancellationToken = default)
    {
        if (writer is null)
        {
            return new ResultBase<Knowledge.FoundOutcome>().Fail("The ledger is not set up.", ErrorCodes.Invalid);
        }

        var clock = await ClockAsync(societyId, mysteryId, null, cancellationToken).ConfigureAwait(false);
        return await writer.RecordFoundAsync(new Knowledge.FoundReport
        {
            SocietyId = societyId,
            MysteryId = mysteryId,
            ChannelId = channelId,
            Rolls = rolls ?? [],
            Times = clock.Result is { } now ? DayTimes.Now(now.Weekday, (int)now.Minute) : [],
        }, cancellationToken).ConfigureAwait(false);
    }

    private string Folder => Path.Combine(
        string.IsNullOrWhiteSpace(options.Value.CasePacketPath) ? Path.Combine(Directory.GetCurrentDirectory(), ".data", "cases") : options.Value.CasePacketPath,
        "..", "clocks");

    private WorldClock? Load(string societyId)
    {
        try
        {
            var path = Path.Combine(Folder, societyId + ".json");
            return File.Exists(path) ? JsonConvert.DeserializeObject<WorldClock>(File.ReadAllText(path)) : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Save(string societyId, WorldClock clock)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, societyId + ".json"), JsonConvert.SerializeObject(clock, Formatting.Indented));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The clock still runs from memory; it only forgets the day if the API restarts.
        }
    }
}
