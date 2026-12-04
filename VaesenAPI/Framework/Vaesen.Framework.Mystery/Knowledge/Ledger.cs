using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Services;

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

/// <summary>
/// The first part of the knowledge writer (KB-140): the only code that writes the discovered-facts ledger. It records
/// a fact as discovered when a cast member has told it and it was theirs to tell: Open or Guarded for them in the
/// state of play the reply was spoken in. Anything else is refused and logged as a possible leak (KB-146); the
/// players may have heard it, but the case does not count on it.
///
/// Ledgers are JSON files beside the cases: {cases}/../ledgers/{societyId}/{mysteryId}.json. Not yet here: world
/// events, beliefs, memories, trust and the rest of the writer's change types (KB-142).
/// </summary>
public sealed class KnowledgeWriter(ICasePacketStore cases, IOptions<MysteryOptions> options)
{
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.Ordinal);

    public async Task<CaseLedger> LedgerAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Load(societyId, mysteryId);
    }

    public async Task<ResultBase<RevealOutcome>> RecordRevealAsync(string characterId, RevealReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<RevealOutcome>();
        if (!Safe(report.SocietyId) || !Safe(report.MysteryId))
        {
            return ret.Fail("societyId and mysteryId are required.", ErrorCodes.Invalid);
        }

        var stored = await cases.GetAsync(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        if (packet.FindCast(characterId) is not { } member)
        {
            return ret.Fail("That character is not in the case.", ErrorCodes.NotFound);
        }

        var outcome = new RevealOutcome();
        lock (Gates.GetOrAdd($"{report.SocietyId}/{report.MysteryId}", _ => new object()))
        {
            var ledger = Load(report.SocietyId, report.MysteryId);
            // The state the reply was spoken in: what the hook told, what the ledger held then, and the trust and
            // rolls the speaker's pack was compiled with.
            var state = DisclosureState.AtStart(packet);
            state.KnownFactIds.UnionWith(ledger.Entries.Select(e => e.FactId));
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
                    ledger.Entries.Add(new LedgerEntry { FactId = factId, SourceCharacterId = characterId, ChannelId = decision.ChannelId, RecordedAtUtc = DateTime.UtcNow });
                    outcome.Recorded.Add(factId);
                }
            }

            if (outcome.Recorded.Count > 0)
            {
                Save(ledger);
            }
        }

        return ret.Ok(outcome);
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
        if (!Safe(report.SocietyId) || !Safe(report.MysteryId))
        {
            return ret.Fail("societyId and mysteryId are required.", ErrorCodes.Invalid);
        }

        var stored = await cases.GetAsync(report.SocietyId, report.MysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        if (packet.FindChannel(report.ChannelId) is not { } channel || !string.IsNullOrEmpty(channel.SourceCharacterId))
        {
            return ret.Fail("There is no such clue to be found: a channel a person tells is told, not found.", ErrorCodes.NotFound);
        }

        var outcome = new FoundOutcome { FactId = channel.FactId };
        lock (Gates.GetOrAdd($"{report.SocietyId}/{report.MysteryId}", _ => new object()))
        {
            var ledger = Load(report.SocietyId, report.MysteryId);
            var state = DisclosureState.AtStart(packet);
            state.KnownFactIds.UnionWith(ledger.Entries.Select(e => e.FactId));
            state.Rolls.UnionWith(report.Rolls);
            state.Times.UnionWith(report.Times);
            state.PlaceId = channel.PlaceId;

            outcome.Unmet = Disclosure.Unmet(channel.Access, state);
            if (outcome.Unmet.Count == 0)
            {
                outcome.Found = true;
                outcome.Reveal = channel.Reveal;
                if (!state.KnownFactIds.Contains(channel.FactId))
                {
                    ledger.Entries.Add(new LedgerEntry { FactId = channel.FactId, SourceCharacterId = "", ChannelId = channel.Id, RecordedAtUtc = DateTime.UtcNow });
                    Save(ledger);
                    outcome.Recorded = true;
                }
            }
        }

        return ret.Ok(outcome);
    }

    private static bool Safe(string id) => !string.IsNullOrWhiteSpace(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private string Folder => Path.Combine(
        string.IsNullOrWhiteSpace(options.Value.CasePacketPath) ? Path.Combine(Directory.GetCurrentDirectory(), ".data", "cases") : options.Value.CasePacketPath,
        "..", "ledgers");

    private CaseLedger Load(string societyId, string mysteryId)
    {
        var empty = new CaseLedger { SocietyId = societyId, MysteryId = mysteryId };
        if (!Safe(societyId) || !Safe(mysteryId))
        {
            return empty;
        }

        try
        {
            var path = Path.Combine(Folder, societyId, mysteryId + ".json");
            return File.Exists(path) ? JsonConvert.DeserializeObject<CaseLedger>(File.ReadAllText(path)) ?? empty : empty;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return empty;
        }
    }

    private void Save(CaseLedger ledger)
    {
        Directory.CreateDirectory(Path.Combine(Folder, ledger.SocietyId));
        File.WriteAllText(Path.Combine(Folder, ledger.SocietyId, ledger.MysteryId + ".json"), JsonConvert.SerializeObject(ledger, Formatting.Indented));
    }
}
