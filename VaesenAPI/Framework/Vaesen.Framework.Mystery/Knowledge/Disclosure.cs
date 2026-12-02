using System.Globalization;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>
/// What is true right now in a conversation with one NPC, as far as disclosure goes. The server fills it in: the
/// model never decides a roll, a trust level or what the players know (KB-012).
/// </summary>
public sealed class DisclosureState
{
    /// <summary>The NPC's trust in the investigator it is speaking with, 0 to 3.</summary>
    public int Trust { get; set; }

    /// <summary>The facts in the players' ledger.</summary>
    public HashSet<string> KnownFactIds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The skills a roll has succeeded with in this conversation (KB-094).</summary>
    public HashSet<string> Rolls { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The times that hold now ("night", "sunday"): <see cref="AccessRequirement.Times"/>.</summary>
    public HashSet<string> Times { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The place of the level the conversation is in.</summary>
    public string? PlaceId { get; set; }

    /// <summary>What the players have in hand, as channels name it ("the clerk's key").</summary>
    public HashSet<string> Items { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> FiredBeatIds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The case's tension, 0 to 1.</summary>
    public double Tension { get; set; }

    /// <summary>The state when the Society arrives: the players know what the hook told them, and nothing else.</summary>
    public static DisclosureState AtStart(CasePacket packet) => new() { KnownFactIds = new HashSet<string>(packet.Hook.AssertedFactIds, StringComparer.Ordinal) };
}

/// <summary>How a character holds one thing they know, at this moment (KB-091).</summary>
public static class Bands
{
    /// <summary>Shares it if it comes up. The fact is in the prompt.</summary>
    public const string Open = "open";

    /// <summary>Shares it only if pressed, trusted or cornered. The fact and the stance are in the prompt.</summary>
    public const string Guarded = "guarded";

    /// <summary>Has a cover story. The story is in the prompt; the truth is not.</summary>
    public const string Lie = "lie";

    /// <summary>Must not come out yet. Nothing of it is in the prompt.</summary>
    public const string Sealed = "sealed";

    public static readonly IReadOnlyList<string> All = [Open, Guarded, Lie, Sealed];

    /// <summary>Whether the fact itself is in the prompt.</summary>
    public static bool Shows(string band) => band is Open or Guarded;
}

/// <summary>The band one knowledge entry is in, and the condition that put it there (KB-096).</summary>
public sealed record BandDecision(string FactId, string Band, string Reason, string? ChannelId = null);

/// <summary>
/// Decides the band of each thing a cast member knows, from the channels they hold and the state of play (KB-090 to
/// KB-095). Bands are worked out at every compile and never stored (KB-093).
/// </summary>
public static class Disclosure
{
    public const string TensionPrefix = "tension>=";

    /// <summary>Whether one requirement ("trust&gt;=2", "knowsFact:f7", "roll:investigation", "tension&gt;=0.5") holds.</summary>
    public static bool Met(string requirement, DisclosureState state)
    {
        var text = requirement.Trim();
        if (text.StartsWith(TensionPrefix, StringComparison.Ordinal))
        {
            return double.TryParse(text[TensionPrefix.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var level) && state.Tension >= level;
        }

        return AccessRequirement.Parse(text) switch
        {
            { Kind: AccessRequirement.Trust, Threshold: { } level } => state.Trust >= level,
            { Kind: AccessRequirement.KnowsFact } r => state.KnownFactIds.Contains(r.Value),
            { Kind: AccessRequirement.Roll } r => state.Rolls.Contains(r.Value),
            { Kind: AccessRequirement.Time } r => state.Times.Contains(r.Value),
            { Kind: AccessRequirement.Place } r => state.PlaceId == r.Value,
            { Kind: AccessRequirement.Item } r => state.Items.Contains(r.Value),
            { Kind: AccessRequirement.AfterBeat } r => state.FiredBeatIds.Contains(r.Value),
            // What cannot be read is not met: an unknown condition never opens anything.
            _ => false,
        };
    }

    /// <summary>The requirements of a channel that do not hold yet.</summary>
    public static List<string> Unmet(ChannelAccess access, DisclosureState state)
    {
        var unmet = access.Requires.Where(r => !Met(r, state)).ToList();
        if (access.Item is { Length: > 0 } item && !state.Items.Contains(item))
        {
            unmet.Add($"item:{item}");
        }

        return unmet;
    }

    /// <summary>The channels through which this person tells this fact.</summary>
    public static List<CaseChannel> Held(CasePacket packet, CastMember member, string factId) =>
        packet.Channels.Where(c => c.SourceCharacterId == member.CharacterId && c.FactId == factId).ToList();

    public static BandDecision Decide(CasePacket packet, CastMember member, CastKnowledge known, DisclosureState state)
    {
        if (packet.FindFact(known.FactId) is not { } fact)
        {
            return new BandDecision(known.FactId, Bands.Sealed, "the case has no such fact");
        }

        var held = Held(packet, member, fact.Id);
        var open = held.Find(c => Unmet(c.Access, state).Count == 0);
        var playersKnow = state.KnownFactIds.Contains(fact.Id);
        if (member.Lies.Exists(l => l.About == fact.Id))
        {
            return playersKnow ? new BandDecision(fact.Id, Bands.Guarded, "lied about it, but the players already know it (KB-092c)")
                : open is not null ? new BandDecision(fact.Id, Bands.Open, $"lies about it until {Conditions(open)}, which now holds", open.Id)
                : new BandDecision(fact.Id, Bands.Lie, "has a cover story; the truth stays out of the prompt");
        }

        if (open is not null)
        {
            return new BandDecision(fact.Id, Bands.Open, $"channel {open.Id} is open: {Conditions(open)}", open.Id);
        }

        if (playersKnow)
        {
            return new BandDecision(fact.Id, Bands.Open, "the players already know it");
        }

        if (held.Count > 0)
        {
            return new BandDecision(fact.Id, Bands.Sealed, "closed: " + string.Join("; ", held.Select(c => $"{c.Id} needs {string.Join(", ", Unmet(c.Access, state))}")), held[0].Id);
        }

        // Known, but the case gives no way in through this person. Telling it would be a way in the validator never saw.
        return Matters(fact)
            ? new BandDecision(fact.Id, Bands.Sealed, "holds no channel for it, and it bears on the answer")
            : new BandDecision(fact.Id, Bands.Guarded, "holds no channel for it; it does not bear on the answer");
    }

    /// <summary>Whether a fact is part of the trail: telling it early would change what the players can work out.</summary>
    public static bool Matters(CaseFact fact) => fact.LoadBearing || fact.Giveaway || fact.DeepLore || fact.PointsTo != FactPointsTo.Neutral;

    /// <summary>A channel a load-bearing fact opens through on trust alone (KB-092a).</summary>
    public static bool TrustAlone(CaseChannel channel) =>
        channel.Access.Item is not { Length: > 0 } && channel.Access.Requires.Count > 0
        && channel.Access.Requires.TrueForAll(r => AccessRequirement.Parse(r)?.Kind == AccessRequirement.Trust);

    private static string Conditions(CaseChannel channel)
    {
        var all = channel.Access.Requires.Concat(channel.Access.Item is { Length: > 0 } item ? [$"item:{item}"] : []).ToList();
        return all.Count == 0 ? "no conditions" : string.Join(", ", all);
    }
}
