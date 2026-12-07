using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>What the compiler needs to build one NPC's pack.</summary>
public sealed class CompileRequest
{
    public required ContentPack Pack { get; init; }

    public required CasePacket Packet { get; init; }

    /// <summary>The Society's world, for persistent characters, a level's own people and what past cases changed.</summary>
    public SocietyWorld? World { get; init; }

    public required string CharacterId { get; init; }

    /// <summary>The state of play; the state on arrival when left out.</summary>
    public DisclosureState? State { get; init; }
}

/// <summary>A fact whose content is in the pack, with its id: what the reveal check compares a spoken reply with (KB-121).</summary>
public sealed record PackFact(string FactId, string Band, string? ChannelId, string Text);

/// <summary>
/// The bounded input for one NPC's prompt (KB-110): everything this character is entitled to know and say right now,
/// and nothing else. Compiled by code from the case, the level and the world; the model that plays the NPC never sees
/// the case itself.
/// </summary>
public sealed class ContextPack
{
    public string CharacterId { get; init; } = "";

    public string Name { get; init; } = "";

    /// <summary>
    /// Who they are and what they know of the world. It does not depend on the state of play, so it is the same text
    /// at every compile for this character in this case, and can be cached (KB-106).
    /// </summary>
    public string Prefix { get; init; } = "";

    /// <summary>What depends on the state of play: knowledge by band, beliefs, wants, ties.</summary>
    public string Dynamic { get; init; } = "";

    /// <summary>The Open and Guarded facts, with ids.</summary>
    public List<PackFact> Facts { get; init; } = [];

    /// <summary>Every band decision and why (KB-096), for the reasoning log.</summary>
    public List<BandDecision> Decisions { get; init; } = [];

    /// <summary>What the case should have given this character and did not, and what was held back to be safe.</summary>
    public List<string> Warnings { get; init; } = [];

    /// <summary>Names speech-to-text should expect around this NPC.</summary>
    public List<string> SttKeywords { get; init; } = [];

    public EpistemicProfile Profile { get; init; } = new();

    public string Text => Prefix + "\n" + Dynamic;

    /// <summary>A rough size, at four characters a token. Not a count from the API.</summary>
    public int ApproxTokens => Text.Length / 4;
}
