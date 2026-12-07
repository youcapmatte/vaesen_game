using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>One thing the players can do towards ending the case, as far as they are allowed to see it.</summary>
public sealed class DeedView
{
    [JsonProperty("deedId")]
    public string DeedId { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>Where it must be done; null for anywhere.</summary>
    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    [JsonProperty("placeName")]
    public string? PlaceName { get; set; }

    /// <summary>The time word it must be done at ("day", "night"); null for any time.</summary>
    [JsonProperty("time")]
    public string? Time { get; set; }

    [JsonProperty("done")]
    public bool Done { get; set; }

    /// <summary>Whether it is the turn of this deed: not done, and nothing has to be done before it.</summary>
    [JsonProperty("open")]
    public bool Open { get; set; }
}

/// <summary>A way the case can be ended, shown once the players know what it takes to see it.</summary>
public sealed class EndingWay
{
    [JsonProperty("leverId")]
    public string LeverId { get; set; } = "";

    [JsonProperty("deeds")]
    public List<DeedView> Deeds { get; set; } = [];
}

public sealed class OutcomeFate
{
    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>"dead" or "departed".</summary>
    [JsonProperty("status")]
    public string Status { get; set; } = "";

    [JsonProperty("reason")]
    public string Reason { get; set; } = "";
}

/// <summary>How the case ended and what it did to the place. Shown to the players only once it has ended.</summary>
public sealed class CaseOutcome
{
    [JsonProperty("leverId")]
    public string LeverId { get; set; } = "";

    /// <summary>One of <see cref="SolveDepths"/>.</summary>
    [JsonProperty("solveDepth")]
    public string SolveDepth { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    [JsonProperty("world")]
    public List<string> World { get; set; } = [];

    [JsonProperty("fates")]
    public List<OutcomeFate> Fates { get; set; } = [];

    [JsonProperty("weekday")]
    public string Weekday { get; set; } = "";

    [JsonProperty("minute")]
    public int Minute { get; set; }
}

/// <summary>Where a run stands with its ending: the ways the players can see, or how it ended.</summary>
public sealed class CaseEndingView
{
    [JsonProperty("ended")]
    public bool Ended { get; set; }

    [JsonProperty("outcome", NullValueHandling = NullValueHandling.Ignore)]
    public CaseOutcome? Outcome { get; set; }

    [JsonProperty("ways")]
    public List<EndingWay> Ways { get; set; } = [];
}

/// <summary>A player carries out a deed: which, where they stand, and who they are.</summary>
public sealed class DeedReport
{
    [JsonProperty("deedId")]
    public string DeedId { get; set; } = "";

    /// <summary>The place of the level the player is at, as the game server sees it.</summary>
    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    [JsonProperty("characterId")]
    public string? CharacterId { get; set; }
}

public sealed class DeedOutcome
{
    [JsonProperty("done")]
    public bool Done { get; set; }

    /// <summary>Why not, in words a player may read.</summary>
    [JsonProperty("why", NullValueHandling = NullValueHandling.Ignore)]
    public string? Why { get; set; }

    [JsonProperty("deedId")]
    public string DeedId { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    /// <summary>The spot at that place, if the deed names one.</summary>
    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    /// <summary>The cast members the deed is done by or before: the game server has them there for it.</summary>
    [JsonProperty("bring")]
    public List<string> Bring { get; set; } = [];

    /// <summary>Set when this deed was the last of its lever: the case has ended.</summary>
    [JsonProperty("outcome", NullValueHandling = NullValueHandling.Ignore)]
    public CaseOutcome? Outcome { get; set; }
}

/// <summary>
/// How a case ends. A case packet names its resolution levers: the ways the trouble can be ended, the facts the
/// players must hold to see each, and the deeds each takes (where, when, before whom). The players carry out deeds one
/// at a time; when every deed of one lever is done the run has ended that way, its clock stops, and the people of the
/// case think of the investigators as that ending leaves them.
/// </summary>
public sealed partial class BehaviourService
{
    private static bool Knows(CasePacket packet, CaseRun run, string factId) =>
        run.Knows(factId) || Knowledge.Disclosure.OpeningFacts(packet).Contains(factId);

    /// <summary>A lever shows once the players hold every fact it asks for.</summary>
    private static bool Shows(CasePacket packet, CaseRun run, ResolutionLever lever) =>
        lever.RequiresFactIds.TrueForAll(id => Knows(packet, run, id));

    /// <summary>With the deeds in the order listed, a deed's turn comes when all before it are done.</summary>
    private static bool IsOpen(CaseRun run, ResolutionLever lever, LeverDeed deed) =>
        !run.HasDone(deed.Id)
        && (lever.DeedOrder != DeedOrders.Listed || lever.RequiredDeeds.TakeWhile(d => d.Id != deed.Id).All(d => run.HasDone(d.Id)));

    private static CaseOutcome OutcomeOf(CasePacket packet, ResolutionLever lever, CaseEnding ending) => new()
    {
        LeverId = lever.Id,
        SolveDepth = lever.SolveDepth,
        Description = lever.Description,
        World = [.. lever.Consequences.World],
        Fates = lever.Consequences.Fates.Select(f => new OutcomeFate
        {
            Name = packet.FindCast(f.CharacterId)?.Name ?? f.CharacterId,
            Status = f.Status,
            Reason = f.Reason,
        }).ToList(),
        Weekday = ending.Weekday,
        Minute = ending.Minute,
    };

    /// <summary>
    /// Where the run stands with its ending. Before the end: the deeds of every lever the players know enough to see,
    /// and never what a lever leads to. After: how it ended.
    /// </summary>
    public async Task<ResultBase<CaseEndingView>> EndingAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CaseEndingView>();
        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        var run = await runs.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (run.Ending is { } ending)
        {
            var pulled = packet.ResolutionLevers.Find(l => l.Id == ending.LeverId);
            return ret.Ok(new CaseEndingView { Ended = true, Outcome = pulled is null ? null : OutcomeOf(packet, pulled, ending) });
        }

        var level = (await content.GetPackAsync(options.Value.SettingId, cancellationToken).ConfigureAwait(false)).Result?.FindLevel(packet.Level.LevelId);
        return ret.Ok(new CaseEndingView
        {
            Ways = packet.ResolutionLevers.Where(lever => Shows(packet, run, lever)).Select(lever => new EndingWay
            {
                LeverId = lever.Id,
                Deeds = lever.RequiredDeeds.Select(deed => new DeedView
                {
                    DeedId = deed.Id,
                    Description = deed.Description,
                    PlaceId = string.IsNullOrWhiteSpace(deed.Place) ? null : deed.Place,
                    PlaceName = level?.FindPlace(deed.Place)?.Name,
                    Time = string.IsNullOrWhiteSpace(deed.Time) ? null : deed.Time,
                    Done = run.HasDone(deed.Id),
                    Open = IsOpen(run, lever, deed),
                }).ToList(),
            }).ToList(),
        });
    }

    /// <summary>
    /// A player carries out a deed. It is done if the players can see its lever, its turn has come, and they are at
    /// its place at its time of day. The people it is done by or before are not asked for here: the answer names
    /// them, and the game server has them there. The last deed of a lever ends the case.
    /// </summary>
    public async Task<ResultBase<DeedOutcome>> DeedAsync(string societyId, string mysteryId, DeedReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<DeedOutcome>();
        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        var lever = packet.ResolutionLevers.Find(l => l.RequiredDeeds.Exists(d => d.Id == report.DeedId));
        var deed = lever?.RequiredDeeds.Find(d => d.Id == report.DeedId);
        if (lever is null || deed is null)
        {
            return ret.Fail("There is no such deed in this case.", ErrorCodes.NotFound);
        }

        var now = DateTime.UtcNow;
        var outcome = new DeedOutcome();
        var changed = await runs.ChangeAsync(societyId, mysteryId, run =>
        {
            outcome = new DeedOutcome
            {
                DeedId = deed.Id,
                Description = deed.Description,
                PlaceId = string.IsNullOrWhiteSpace(deed.Place) ? null : deed.Place,
                AffordanceId = string.IsNullOrWhiteSpace(deed.AffordanceId) ? null : deed.AffordanceId,
            };
            if (run.Ending is not null)
            {
                outcome.Why = "The case is closed.";
                return false;
            }

            if (run.Clock is null)
            {
                outcome.Why = "The case has not begun.";
                return false;
            }

            if (!Shows(packet, run, lever))
            {
                // Said as for a deed that does not exist: nothing here may tell a player there is more to find.
                outcome.Why = "You do not know enough to do that.";
                return false;
            }

            if (run.HasDone(deed.Id))
            {
                outcome.Why = "That is already done.";
                return false;
            }

            if (!IsOpen(run, lever, deed))
            {
                outcome.Why = "Something else must be done first.";
                return false;
            }

            if (outcome.PlaceId is not null && !string.Equals(outcome.PlaceId, report.PlaceId, StringComparison.Ordinal))
            {
                outcome.Why = "This is not the place for it.";
                return false;
            }

            var clock = Advance(run.Clock, now);
            if (!string.IsNullOrWhiteSpace(deed.Time) && !DayTimes.Holds(deed.Time!, clock.Weekday, (int)clock.Minute))
            {
                outcome.Why = $"This is not the time for it: it must be done by {deed.Time}.";
                return false;
            }

            run.DoneDeeds.Add(new DoneDeed { DeedId = deed.Id, By = report.CharacterId ?? "", Day = clock.Day, Minute = (int)clock.Minute });
            outcome.Done = true;
            outcome.Bring = deed.PerformedBy.Who.Where(who => who != DeedPerformers.Players).Concat(deed.Witnesses).Distinct(StringComparer.Ordinal).ToList();
            if (lever.RequiredDeeds.TrueForAll(d => run.HasDone(d.Id)))
            {
                run.Ending = new CaseEnding { LeverId = lever.Id, SolveDepth = lever.SolveDepth, Day = clock.Day, Weekday = clock.Weekday, Minute = (int)clock.Minute, EndedAtUtc = now };
                // Time stops where it ended, and the people of the case think of the investigators as it leaves them.
                run.Clock = Apply(run.Clock, new ClockChange { Mode = WorldClock.Paused }, now);
                foreach (var shift in lever.Consequences.Attitudes)
                {
                    foreach (var standing in run.Npc(shift.CharacterId).People.Values)
                    {
                        standing.Attitude = Math.Clamp(standing.Attitude + shift.Delta, -2, 2);
                    }
                }

                outcome.Outcome = OutcomeOf(packet, lever, run.Ending);
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(outcome) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }
}
