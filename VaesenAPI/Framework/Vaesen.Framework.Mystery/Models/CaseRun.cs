using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Knowledge;

namespace Vaesen.Framework.Mystery.Models;

/// <summary>
/// One Society's play of one case: everything that changes while it is played, and nothing else. The case packet is
/// what the case is; the run is what has happened in it so far. Saved in the database, so a group that stops tonight
/// finds the village tomorrow as they left it: the day and hour, what they have learned, what each person there
/// thinks of each of them and remembers of their talks, the rolls they have passed, and what the case has let happen.
///
/// The Society is the group's own (a guild's id, once guilds start their own cases), so each group has its own run.
/// </summary>
public sealed class CaseRun : BaseCore
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    /// <summary>The in-world clock of this run's world. Null until the run is first played.</summary>
    [JsonProperty("clock")]
    public WorldClock? Clock { get; set; }

    /// <summary>What the players have discovered: the discovered-facts ledger (KB-140).</summary>
    [JsonProperty("ledger")]
    public List<LedgerEntry> Ledger { get; set; } = [];

    /// <summary>The beats of the case that have happened, in order.</summary>
    [JsonProperty("firedBeats")]
    public List<FiredBeat> FiredBeats { get; set; } = [];

    /// <summary>By cast member: where they stand with each investigator, and what they remember.</summary>
    [JsonProperty("npcs")]
    public Dictionary<string, NpcRunState> Npcs { get; set; } = [];

    public static string IdFor(string societyId, string mysteryId) => $"caserun-{societyId}-{mysteryId}";

    public bool Knows(string factId) => Ledger.Exists(e => e.FactId == factId);

    public bool HasFired(string beatId) => FiredBeats.Exists(b => b.BeatId == beatId);

    public NpcRunState Npc(string characterId)
    {
        if (!Npcs.TryGetValue(characterId, out var state))
        {
            Npcs[characterId] = state = new NpcRunState();
        }

        return state;
    }
}

/// <summary>A beat that has happened in a run.</summary>
public sealed class FiredBeat
{
    /// <summary>The beat's id, or <see cref="Climax"/> for the case's climax.</summary>
    [JsonProperty("beatId")]
    public string BeatId { get; set; } = "";

    /// <summary>The in-world day and minute it happened.</summary>
    [JsonProperty("day")]
    public int Day { get; set; }

    [JsonProperty("minute")]
    public int Minute { get; set; }

    /// <summary>Whether an investigator was at its place to see it.</summary>
    [JsonProperty("witnessed")]
    public bool Witnessed { get; set; }

    public const string Climax = "climax";
}

/// <summary>What one cast member carries from this run.</summary>
public sealed class NpcRunState
{
    /// <summary>By investigator (the character's id, which is also their voice identity).</summary>
    [JsonProperty("people")]
    public Dictionary<string, Standing> People { get; set; } = [];

    /// <summary>What they remember of earlier talks, oldest first. A few sentences each, never a transcript.</summary>
    [JsonProperty("memories")]
    public List<NpcMemory> Memories { get; set; } = [];

    /// <summary>How many memories are kept; the oldest go first.</summary>
    public const int MemoriesKept = 20;
}

/// <summary>Where a cast member stands with one investigator.</summary>
public sealed class Standing
{
    /// <summary>How they feel about them, -2 (hostile) to 2 (devoted); trust is this, with dislike as none.</summary>
    [JsonProperty("attitude")]
    public int Attitude { get; set; }

    /// <summary>The in-world day their attitude last rose: it rises at most one step a day (KB-054).</summary>
    [JsonProperty("raisedOnDay")]
    public int? RaisedOnDay { get; set; }

    /// <summary>The skills this investigator has passed a roll with on them ("manipulation").</summary>
    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];
}

public sealed class NpcMemory
{
    /// <summary>The investigator it is mostly about, if one.</summary>
    [JsonProperty("about")]
    public string? About { get; set; }

    /// <summary>One or two sentences, as the character would recall it, naming who.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";

    [JsonProperty("day")]
    public int Day { get; set; }

    [JsonProperty("weekday")]
    public string Weekday { get; set; } = "";

    [JsonProperty("minute")]
    public int Minute { get; set; }
}
