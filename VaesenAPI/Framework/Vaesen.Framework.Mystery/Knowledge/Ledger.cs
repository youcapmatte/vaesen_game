using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>One fact the players have been given, and how.</summary>
public sealed class LedgerEntry
{
    [JsonProperty("factId")]
    public string FactId { get; set; } = "";

    /// <summary>The cast member who told it.</summary>
    [JsonProperty("sourceCharacterId")]
    public string SourceCharacterId { get; set; } = "";

    /// <summary>The channel it came through, where the pack named one.</summary>
    [JsonProperty("channelId")]
    public string? ChannelId { get; set; }

    /// <summary>The beat it was seen in, when the players learned it by being there as it happened.</summary>
    [JsonProperty("beatId", NullValueHandling = NullValueHandling.Ignore)]
    public string? BeatId { get; set; }

    [JsonProperty("recordedAtUtc")]
    public DateTime RecordedAtUtc { get; set; }
}

/// <summary>What the players of one case have discovered so far: the discovered-facts ledger (KB-140).</summary>
public sealed class CaseLedger
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    [JsonProperty("entries")]
    public List<LedgerEntry> Entries { get; set; } = [];

    public bool Knows(string factId) => Entries.Exists(e => e.FactId == factId);
}

/// <summary>What a reveal report asks to have recorded: the facts a reply stated, in the state of play it was spoken in.</summary>
public sealed class RevealReport
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    [JsonProperty("trust")]
    public int Trust { get; set; }

    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];

    [JsonProperty("factIds")]
    public List<string> FactIds { get; set; } = [];
}

public sealed class RevealOutcome
{
    /// <summary>Newly in the ledger.</summary>
    [JsonProperty("recorded")]
    public List<string> Recorded { get; set; } = [];

    /// <summary>Already there.</summary>
    [JsonProperty("known")]
    public List<string> Known { get; set; } = [];

    /// <summary>Not theirs to tell in that state of play: a possible leak, logged and not recorded (KB-146).</summary>
    [JsonProperty("rejected")]
    public List<string> Rejected { get; set; } = [];
}

/// <summary>A clue that is not told by a person: a player is at its place and looks for it.</summary>
public sealed class FoundReport
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    [JsonProperty("channelId")]
    public string ChannelId { get; set; } = "";

    /// <summary>The skills a roll has succeeded with at this spot. The server decides a roll; a model never does (KB-012).</summary>
    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];

    /// <summary>The time words that hold now ("night"); filled from the world's clock by the API.</summary>
    [JsonProperty("times")]
    public List<string> Times { get; set; } = [];
}

public sealed class FoundOutcome
{
    /// <summary>The clue can be found in this state of play: every condition of its channel holds.</summary>
    [JsonProperty("found")]
    public bool Found { get; set; }

    /// <summary>What the finder sees, when found.</summary>
    [JsonProperty("reveal")]
    public string? Reveal { get; set; }

    [JsonProperty("factId")]
    public string? FactId { get; set; }

    /// <summary>Its fact was new to the ledger and is now in it.</summary>
    [JsonProperty("recorded")]
    public bool Recorded { get; set; }

    /// <summary>The conditions that do not hold yet, when not found.</summary>
    [JsonProperty("unmet")]
    public List<string> Unmet { get; set; } = [];
}

/// <summary>How a cast member stands with one investigator, as the director reports it after a turn.</summary>
public sealed class StandingReport
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    /// <summary>The investigator's character id (their voice identity).</summary>
    [JsonProperty("investigatorId")]
    public string InvestigatorId { get; set; } = "";

    /// <summary>-2 (hostile) to 2 (devoted), as the director's rules now have it.</summary>
    [JsonProperty("attitude")]
    public int Attitude { get; set; }

    /// <summary>Every skill this investigator has passed a roll with on this character.</summary>
    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];
}

/// <summary>What a cast member is to remember of a talk that has ended.</summary>
public sealed class MemoryReport
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    [JsonProperty("memories")]
    public List<NpcMemory> Memories { get; set; } = [];
}

/// <summary>
/// The knowledge writer (KB-140): the only code that changes what a run holds about knowledge. Built so far:
///
/// - The discovered-facts ledger. A fact is recorded when a cast member told it and it was theirs to tell (Open or
///   Guarded for them in the state of play the reply was spoken in), or when a player found a clue no person tells
///   and its conditions held. Anything else is refused and logged as a possible leak (KB-146).
/// - Where each cast member stands with each investigator: attitude, which rises at most one step an in-world day
///   (KB-054), and the rolls passed.
/// - What each cast member remembers of talks that have ended (KB-123).
///
/// All of it is in the case run (<see cref="CaseRun"/>), in the database. Not yet here: the players' own claims as
/// beliefs (KB-147), world events, and the rest of the change types of KB-142.
/// </summary>
public sealed class KnowledgeWriter(ICasePacketStore cases, CaseRuns runs)
{
    public async Task<CaseLedger> LedgerAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var run = await runs.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return new CaseLedger { SocietyId = societyId, MysteryId = mysteryId, Entries = run.Ledger };
    }

    /// <summary>The state of play a run gives everyone: what the hook told, and what the ledger and the beats add.</summary>
    public static DisclosureState StateOf(CasePacket packet, CaseRun run)
    {
        var state = DisclosureState.AtStart(packet);
        state.KnownFactIds.UnionWith(run.Ledger.Select(e => e.FactId));
        state.FiredBeatIds.UnionWith(run.FiredBeats.Select(b => b.BeatId));
        state.Tension = Tension(packet, run);
        return state;
    }

    /// <summary>
    /// The case's tension in this run, 0 to 1: where it starts, plus the weight of every fact the players have
    /// uncovered. It is worked out from the ledger and never stored, so it cannot drift from it.
    /// </summary>
    public static double Tension(CasePacket packet, CaseRun run) =>
        Math.Clamp(packet.Tension.Start + run.Ledger.Select(e => e.FactId).Distinct(StringComparer.Ordinal)
            .Sum(id => packet.Tension.FactWeights.GetValueOrDefault(id)), 0.0, 1.0);

    public async Task<ResultBase<RevealOutcome>> RecordRevealAsync(string characterId, RevealReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<RevealOutcome>();
        var (packet, failure) = await CaseOf(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return ret.Fail(failure.Message, failure.Code);
        }

        if (packet.FindCast(characterId) is not { } member)
        {
            return ret.Fail("That character is not in the case.", ErrorCodes.NotFound);
        }

        var outcome = new RevealOutcome();
        var changed = await runs.ChangeAsync(report.SocietyId, report.MysteryId, run =>
        {
            outcome = new RevealOutcome();
            // The state the reply was spoken in: what the run held then, and the trust and rolls the speaker's pack
            // was compiled with.
            var state = StateOf(packet, run);
            state.Trust = Math.Clamp(report.Trust, 0, 3);
            state.Rolls.UnionWith(report.Rolls);

            foreach (var factId in report.FactIds.Distinct(StringComparer.Ordinal))
            {
                var known = member.Knows.Find(k => k.FactId == factId);
                var decision = known is null ? null : Disclosure.Decide(packet, member, known, state);
                if (decision is null || !Bands.Shows(decision.Band))
                {
                    outcome.Rejected.Add(factId);
                }
                else if (state.KnownFactIds.Contains(factId))
                {
                    outcome.Known.Add(factId);
                }
                else
                {
                    run.Ledger.Add(new LedgerEntry { FactId = factId, SourceCharacterId = characterId, ChannelId = decision.ChannelId, RecordedAtUtc = DateTime.UtcNow });
                    state.KnownFactIds.Add(factId);
                    outcome.Recorded.Add(factId);
                }
            }

            return outcome.Recorded.Count > 0;
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(outcome) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }

    /// <summary>
    /// A player looks for a clue that no person tells: a trace, a document, something that happens at a place. It is
    /// found when every condition of its channel holds (a time of day, a fact the players must already hold, a roll
    /// the server says succeeded); being at its place is the caller's to have checked. Found, its fact goes into the
    /// ledger with the channel as its source.
    /// </summary>
    public async Task<ResultBase<FoundOutcome>> RecordFoundAsync(FoundReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<FoundOutcome>();
        var (packet, failure) = await CaseOf(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return ret.Fail(failure.Message, failure.Code);
        }

        if (packet.FindChannel(report.ChannelId) is not { } channel || !string.IsNullOrEmpty(channel.SourceCharacterId))
        {
            return ret.Fail("There is no such clue to be found: a channel a person tells is told, not found.", ErrorCodes.NotFound);
        }

        var outcome = new FoundOutcome();
        var changed = await runs.ChangeAsync(report.SocietyId, report.MysteryId, run =>
        {
            outcome = new FoundOutcome { FactId = channel.FactId };
            var state = StateOf(packet, run);
            state.Rolls.UnionWith(report.Rolls);
            state.Times.UnionWith(report.Times);
            state.PlaceId = channel.PlaceId;

            outcome.Unmet = Disclosure.Unmet(channel.Access, state);
            if (outcome.Unmet.Count > 0)
            {
                return false;
            }

            outcome.Found = true;
            outcome.Reveal = channel.Reveal;
            if (state.KnownFactIds.Contains(channel.FactId))
            {
                return false;
            }

            run.Ledger.Add(new LedgerEntry { FactId = channel.FactId, SourceCharacterId = "", ChannelId = channel.Id, RecordedAtUtc = DateTime.UtcNow });
            outcome.Recorded = true;
            return true;
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(outcome) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }

    /// <summary>Where a cast member stands with everyone they have dealt with in this run, and what they remember.</summary>
    public async Task<ResultBase<NpcRunState>> StandingAsync(string characterId, string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<NpcRunState>();
        var (packet, failure) = await CaseOf(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return ret.Fail(failure.Message, failure.Code);
        }

        if (packet.FindCast(characterId) is null)
        {
            return ret.Fail("That character is not in the case.", ErrorCodes.NotFound);
        }

        var run = await runs.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return ret.Ok(run.Npcs.GetValueOrDefault(characterId) ?? new NpcRunState());
    }

    /// <summary>
    /// Records how a cast member now stands with an investigator. A fall is taken as it is. A rise is at most one
    /// step, and only once an in-world day for that pair (KB-054): being pleasant for an hour does not make a friend.
    /// Returns what was kept, which the caller takes as the truth.
    /// </summary>
    public async Task<ResultBase<Standing>> RecordStandingAsync(string characterId, StandingReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Standing>();
        var (packet, failure) = await CaseOf(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return ret.Fail(failure.Message, failure.Code);
        }

        if (packet.FindCast(characterId) is null || string.IsNullOrWhiteSpace(report.InvestigatorId))
        {
            return ret.Fail("That character is not in the case, or no investigator was named.", ErrorCodes.NotFound);
        }

        Standing kept = new();
        var changed = await runs.ChangeAsync(report.SocietyId, report.MysteryId, run =>
        {
            var people = run.Npc(characterId).People;
            var known = people.ContainsKey(report.InvestigatorId);
            var standing = known ? people[report.InvestigatorId] : new Standing();
            var before = (standing.Attitude, standing.RaisedOnDay, Rolls: string.Join(",", standing.Rolls));
            var wanted = Math.Clamp(report.Attitude, -2, 2);
            var today = run.Clock?.Day ?? 0;

            if (!known)
            {
                // The first time they meet, the director's reading stands: it starts from who the character is.
                standing.Attitude = wanted;
            }
            else if (wanted < standing.Attitude)
            {
                standing.Attitude = wanted;
            }
            else if (wanted > standing.Attitude && standing.RaisedOnDay != today)
            {
                standing.Attitude++;
                standing.RaisedOnDay = today;
            }

            standing.Rolls = standing.Rolls.Union(report.Rolls.Where(r => !string.IsNullOrWhiteSpace(r)), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            people[report.InvestigatorId] = standing;
            kept = standing;
            return !known || before != (standing.Attitude, standing.RaisedOnDay, string.Join(",", standing.Rolls));
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(kept) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }

    /// <summary>
    /// Adds what a cast member remembers of a talk that has ended, stamped with the run's in-world time. The oldest
    /// memories go when there are more than <see cref="NpcRunState.MemoriesKept"/>.
    /// </summary>
    public async Task<ResultBase<int>> RecordMemoriesAsync(string characterId, MemoryReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<int>();
        var (packet, failure) = await CaseOf(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return ret.Fail(failure.Message, failure.Code);
        }

        if (packet.FindCast(characterId) is null)
        {
            return ret.Fail("That character is not in the case.", ErrorCodes.NotFound);
        }

        var wanted = report.Memories.Where(m => !string.IsNullOrWhiteSpace(m.Text)).Take(3).ToList();
        var count = 0;
        var changed = await runs.ChangeAsync(report.SocietyId, report.MysteryId, run =>
        {
            var memories = run.Npc(characterId).Memories;
            foreach (var memory in wanted)
            {
                memories.Add(new NpcMemory
                {
                    About = string.IsNullOrWhiteSpace(memory.About) ? null : memory.About,
                    Text = memory.Text.Trim(),
                    Day = run.Clock?.Day ?? 0,
                    Weekday = run.Clock?.Weekday ?? "",
                    Minute = (int)(run.Clock?.Minute ?? 0),
                });
            }

            if (memories.Count > NpcRunState.MemoriesKept)
            {
                memories.RemoveRange(0, memories.Count - NpcRunState.MemoriesKept);
            }

            count = memories.Count;
            return wanted.Count > 0;
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(count) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }

    private async Task<(CasePacket? Packet, (string Message, string Code) Failure)> CaseOf(string societyId, string mysteryId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(societyId) || string.IsNullOrWhiteSpace(mysteryId))
        {
            return (null, ("societyId and mysteryId are required.", ErrorCodes.Invalid));
        }

        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        return stored.Success && stored.Result is not null ? (stored.Result.Packet, ("", "")) : (null, ("There is no such case.", ErrorCodes.NotFound));
    }
}
