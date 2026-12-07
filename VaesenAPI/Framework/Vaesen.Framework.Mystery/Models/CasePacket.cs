using Newtonsoft.Json;

namespace Vaesen.Framework.Mystery.Models;

/// <summary>
/// The hidden GM file of one mystery (spec section 8): the output of generation. Facts and channels are the backbone:
/// the fact graph is built from them, NPC knowledge points at them, the ledger records them as discovered and logs cite
/// them. Players must never be able to read this; the runtime only ever shows them channel reveals.
/// </summary>
public sealed class CasePacket
{
    public const int CurrentSchemaVersion = 1;

    [JsonProperty("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("seasonId")]
    public string? SeasonId { get; set; }

    /// <summary>The plot in a few values, to tell a later case from this one (fixes 7, section 4); null in older cases.</summary>
    [JsonProperty("plotSignature", NullValueHandling = NullValueHandling.Ignore)]
    public PlotSignature? PlotSignature { get; set; }

    [JsonProperty("title")]
    public string Title { get; set; } = "";

    [JsonProperty("generatedAt")]
    public DateTime GeneratedAt { get; set; }

    [JsonProperty("models")]
    public CaseModels Models { get; set; } = new();

    [JsonProperty("brief")]
    public CaseBrief Brief { get; set; } = new();

    [JsonProperty("truth")]
    public CaseTruth Truth { get; set; } = new();

    [JsonProperty("hook")]
    public CaseHook Hook { get; set; } = new();

    [JsonProperty("level")]
    public CaseLevel Level { get; set; } = new();

    [JsonProperty("facts")]
    public List<CaseFact> Facts { get; set; } = [];

    [JsonProperty("channels")]
    public List<CaseChannel> Channels { get; set; } = [];

    [JsonProperty("cast")]
    public List<CastMember> Cast { get; set; } = [];

    [JsonProperty("decoys")]
    public List<DecoyThread> Decoys { get; set; } = [];

    /// <summary>Named people who never appear (relatives, the dead, the far away), so everyone refers to them alike.</summary>
    [JsonProperty("offstagePeople")]
    public List<OffstagePerson> OffstagePeople { get; set; } = [];

    /// <summary>
    /// The level's public facts this case explains or changes (fixes 4, section 12.2): once played, the explanation joins
    /// the Society's overlay, and later cases there must keep to it.
    /// </summary>
    [JsonProperty("publicFactsExplained")]
    public List<PublicFactExplanation> PublicFactsExplained { get; set; } = [];

    [JsonProperty("beats")]
    public List<CaseBeat> Beats { get; set; } = [];

    [JsonProperty("climax")]
    public CaseClimax Climax { get; set; } = new();

    [JsonProperty("resolutionLevers")]
    public List<ResolutionLever> ResolutionLevers { get; set; } = [];

    /// <summary>
    /// The mind of each creature the players can speak or bargain with (fixes 3, section 10): what the runtime plays it
    /// from, like a cast member's bounded context.
    /// </summary>
    [JsonProperty("creatureMinds")]
    public List<CreatureMind> CreatureMinds { get; set; } = [];

    [JsonProperty("seasonThreads")]
    public List<SeasonThreadLink> SeasonThreads { get; set; } = [];

    [JsonProperty("tension")]
    public CaseTension Tension { get; set; } = new();

    [JsonProperty("validation")]
    public CaseValidation Validation { get; set; } = new();

    /// <summary>Where the people of the case are through the week. Null in a case from before schedules existed.</summary>
    [JsonProperty("schedules", NullValueHandling = NullValueHandling.Ignore)]
    public CaseSchedules? Schedules { get; set; }

    /// <summary>
    /// The sights of the case that take a Fear check of those who see them. Null in a case that has none. Written by
    /// hand: the generator does not make them.
    /// </summary>
    [JsonProperty("fearMoments", NullValueHandling = NullValueHandling.Ignore)]
    public List<FearMoment>? FearMoments { get; set; }

    public CaseFact? FindFact(string? id) => Facts.Find(f => f.Id == id);

    public CaseChannel? FindChannel(string? id) => Channels.Find(c => c.Id == id);

    public CastMember? FindCast(string? characterId) => Cast.Find(c => c.CharacterId == characterId);
}

public sealed class CaseModels
{
    [JsonProperty("creative")]
    public string Creative { get; set; } = "";

    [JsonProperty("critic")]
    public string Critic { get; set; } = "";
}

/// <summary>What the assignment stage chose: the level, the creature(s), the month and the shape of the case.</summary>
public sealed class CaseBrief
{
    [JsonProperty("levelId")]
    public string LevelId { get; set; } = "";

    [JsonProperty("vaesenIds")]
    public List<string> VaesenIds { get; set; } = [];

    [JsonProperty("month")]
    public int Month { get; set; }

    /// <summary>The in-world year (fixes 4, section 11); 0 in cases from before the calendar.</summary>
    [JsonProperty("year")]
    public int Year { get; set; }

    /// <summary>A deliberate return to a level the Society has been to, with its earlier mysteries there.</summary>
    [JsonProperty("returnVisit")]
    public bool ReturnVisit { get; set; }

    [JsonProperty("previousMysteryIds")]
    public List<string> PreviousMysteryIds { get; set; } = [];

    [JsonProperty("conflictArchetypeId")]
    public string ConflictArchetypeId { get; set; } = "";

    [JsonProperty("hookChannelId")]
    public string HookChannelId { get; set; } = "";

    [JsonProperty("hookGiverType")]
    public string HookGiverType { get; set; } = "";

    /// <summary>The seed the deterministic stages used, so a case can be reproduced up to the model's own choices.</summary>
    [JsonProperty("seed")]
    public int Seed { get; set; }
}

/// <summary>The whole hidden truth. Only generation, the validator and the orchestrator ever read it.</summary>
public sealed class CaseTruth
{
    [JsonProperty("summary")]
    public string Summary { get; set; } = "";

    [OneOf(typeof(ReasonKinds))]
    [JsonProperty("reasonKind")]
    public string ReasonKind { get; set; } = "";

    /// <summary>For afflictions: the chosen <see cref="VaesenOrigin"/> id.</summary>
    [JsonProperty("origin")]
    public string? Origin { get; set; }

    [JsonProperty("plotCentre")]
    public PlotCentre PlotCentre { get; set; } = new();

    /// <summary>One of <see cref="CaseFocus"/>.</summary>
    [OneOf(typeof(CaseFocus))]
    [JsonProperty("focus")]
    public string Focus { get; set; } = CaseFocus.What;

    /// <summary>What provoked the trouble, in prose.</summary>
    [JsonProperty("provocation")]
    public string Provocation { get; set; } = "";

    /// <summary>Where the provocation physically is.</summary>
    [JsonProperty("provocationPlaceId")]
    public string ProvocationPlaceId { get; set; } = "";

    /// <summary>The affordance tag the provocation depends on (logging needs "forest").</summary>
    [JsonProperty("provocationAffordanceTag")]
    public string ProvocationAffordanceTag { get; set; } = "";

    /// <summary>For a hidden hand: their motive, fixed in the conflict step.</summary>
    [JsonProperty("hiddenHandMotive")]
    public string? HiddenHandMotive { get; set; }

    /// <summary>The obvious folklore reading of why it turned, if used as a decoy.</summary>
    [JsonProperty("decoyReading")]
    public string? DecoyReading { get; set; }

    /// <summary>What the creature (or the hand) has concretely done: the symptoms players meet.</summary>
    [JsonProperty("escalation")]
    public List<EscalationEvent> Escalation { get; set; } = [];
}

public static class CaseFocus
{
    /// <summary>Identifying the creature is the puzzle.</summary>
    public const string What = "what";

    /// <summary>The creature is obvious; who is involved and why is hidden.</summary>
    public const string WhoWhy = "whoWhy";

    /// <summary>Everything is understood; the resolution is the dilemma.</summary>
    public const string How = "how";

    public static readonly IReadOnlyList<string> All = [What, WhoWhy, How];
}

public sealed class PlotCentre
{
    /// <summary>One of <see cref="PlotCentreKinds"/>.</summary>
    [OneOf(typeof(PlotCentreKinds))]
    [JsonProperty("kind")]
    public string Kind { get; set; } = PlotCentreKinds.Provocation;

    /// <summary>For a hidden hand: the cast member behind it.</summary>
    [JsonProperty("characterId")]
    public string? CharacterId { get; set; }
}

public static class PlotCentreKinds
{
    public const string HiddenHand = "hiddenHand";
    public const string Provocation = "provocation";
    public const string Nature = "nature";

    public static readonly IReadOnlyList<string> All = [HiddenHand, Provocation, Nature];
}

/// <summary>One concrete thing that has happened, described in the plainest terms its mundane reading allows.</summary>
public sealed class EscalationEvent
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>When it happened, relative to the Society's arrival ("three weeks ago", "the night before").</summary>
    [JsonProperty("when")]
    public string When { get; set; } = "";

    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    /// <summary>The register it is noticed in (<see cref="SignRegisters"/>), to spread openings across registers.</summary>
    [OneOf(typeof(SignRegisters))]
    [JsonProperty("register")]
    public string Register { get; set; } = SignRegisters.Physical;

    /// <summary>The fact this event is, once the players learn of it.</summary>
    [JsonProperty("factIds")]
    public List<string> FactIds { get; set; } = [];

    /// <summary>Part of the opening convergence (known before or on arrival).</summary>
    [JsonProperty("opening")]
    public bool Opening { get; set; }
}

public sealed class CaseHook
{
    [JsonProperty("channel")]
    public string Channel { get; set; } = "";

    [JsonProperty("hookGiverId")]
    public string HookGiverId { get; set; } = "";

    /// <summary>The hook as the Society receives it (the letter, the article, the plea).</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";

    /// <summary>Facts the hook states. They are the players' opening knowledge.</summary>
    [JsonProperty("assertedFactIds")]
    public List<string> AssertedFactIds { get; set; } = [];

    /// <summary>The <see cref="EscalationEvent"/>s the hook mentions.</summary>
    [JsonProperty("openingEventIds")]
    public List<string> OpeningEventIds { get; set; } = [];
}

public sealed class CaseLevel
{
    [JsonProperty("levelId")]
    public string LevelId { get; set; } = "";

    [JsonProperty("placesUsed")]
    public List<string> PlacesUsed { get; set; } = [];

    /// <summary>Scene text per place id, written for this case (the level's own description is the fallback).</summary>
    [JsonProperty("sceneDescriptions")]
    public Dictionary<string, string> SceneDescriptions { get; set; } = [];

    /// <summary>Homes the case added to the level for people it had none for (fixes 3, section 6); the runtime adds them too.</summary>
    [JsonProperty("addedAffordances")]
    public List<AddedAffordance> AddedAffordances { get; set; } = [];
}

public sealed class AddedAffordance
{
    [JsonProperty("placeId")]
    public string PlaceId { get; set; } = "";

    [JsonProperty("affordance")]
    public LevelAffordance Affordance { get; set; } = new();
}

/// <summary>One fact of the case. Load-bearing facts are the ones the case cannot be solved without.</summary>
public sealed class CaseFact
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("statement")]
    public string Statement { get; set; } = "";

    [JsonProperty("loadBearing")]
    public bool LoadBearing { get; set; }

    /// <summary>One of <see cref="FactKinds"/>.</summary>
    [OneOf(typeof(FactKinds))]
    [JsonProperty("kind")]
    public string Kind { get; set; } = FactKinds.Symptom;

    /// <summary>"trueAnswer", "neutral" or "decoy:{threadId}". See <see cref="FactPointsTo"/>.</summary>
    [JsonProperty("pointsTo")]
    public string PointsTo { get; set; } = FactPointsTo.Neutral;

    /// <summary>A giveaway tell: identifies the creature on sight.</summary>
    [JsonProperty("giveaway")]
    public bool Giveaway { get; set; }

    /// <summary>Built from the creature's deep lore (the solution trail), not from common knowledge.</summary>
    [JsonProperty("deepLore")]
    public bool DeepLore { get; set; }

    /// <summary>The <see cref="LoreItem"/> ids of the creature this fact rests on, if any.</summary>
    [JsonProperty("loreIds")]
    public List<string> LoreIds { get; set; } = [];
}

public static class FactKinds
{
    public const string Symptom = "symptom";
    public const string Cause = "cause";
    public const string Identity = "identity";
    public const string Alibi = "alibi";
    public const string Motive = "motive";
    public const string Resolution = "resolution";
    public const string Season = "season";
    public const string Colour = "colour";

    public static readonly IReadOnlyList<string> All = [Symptom, Cause, Identity, Alibi, Motive, Resolution, Season, Colour];
}

public static class FactPointsTo
{
    public const string TrueAnswer = "trueAnswer";
    public const string Neutral = "neutral";
    public const string DecoyPrefix = "decoy:";

    public static string Decoy(string threadId) => DecoyPrefix + threadId;

    public static bool IsDecoy(string? pointsTo) => pointsTo?.StartsWith(DecoyPrefix, StringComparison.Ordinal) == true;

    public static string? DecoyThreadId(string? pointsTo) => IsDecoy(pointsTo) ? pointsTo![DecoyPrefix.Length..] : null;
}

/// <summary>One way into a fact: a character who will tell, a trace at a place, a document, an overheard remark.</summary>
public sealed class CaseChannel
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [IdsOf(IdKinds.Fact)]
    [JsonProperty("factId")]
    public string FactId { get; set; } = "";

    /// <summary>One of <see cref="ChannelKinds"/>.</summary>
    [OneOf(typeof(ChannelKinds))]
    [JsonProperty("kind")]
    public string Kind { get; set; } = ChannelKinds.Testimony;

    [IdsOf(IdKinds.Cast)]
    [JsonProperty("sourceCharacterId")]
    public string? SourceCharacterId { get; set; }

    [IdsOf(IdKinds.Place)]
    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    [IdsOf(IdKinds.Affordance)]
    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    [JsonProperty("access")]
    public ChannelAccess Access { get; set; } = new();

    /// <summary>What the players perceive through this channel. This, not the fact statement, is what they are told.</summary>
    [JsonProperty("reveal")]
    public string Reveal { get; set; } = "";
}

public static class ChannelKinds
{
    public const string Testimony = "testimony";
    public const string Trace = "trace";
    public const string Document = "document";
    public const string Overheard = "overheard";
    public const string KnowledgeGated = "knowledgeGated";
    public const string Event = "event";

    public static readonly IReadOnlyList<string> All = [Testimony, Trace, Document, Overheard, KnowledgeGated, Event];
}

/// <summary>
/// What it takes to open a channel, as short strings: "trust&gt;=2", "knowsFact:f7", "roll:investigation",
/// "time:night", "place:mill". Parsed by <see cref="AccessRequirement.Parse"/>.
/// </summary>
public sealed class ChannelAccess
{
    [IdsOf(IdKinds.Requirement)]
    [JsonProperty("requires")]
    public List<string> Requires { get; set; } = [];

    /// <summary>
    /// Something the players must have in hand to open it ("the clerk's key"), if anything. Kept apart from
    /// <see cref="Requires"/>, which is a closed list per case; "item:..." in Requires is still read in older packets.
    /// </summary>
    [JsonProperty("item")]
    public string? Item { get; set; }
}

public sealed class CastMember
{
    /// <summary>A canonical character id for persistent characters, otherwise "npc-{slug}".</summary>
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>A short handle players can use instead of the name, heard by voice ("the widow"); null for residents.</summary>
    [JsonProperty("handle")]
    public string? Handle { get; set; }

    /// <summary>One of <see cref="InstanceRefs"/>.</summary>
    [JsonProperty("instanceRef")]
    public string InstanceRef { get; set; } = InstanceRefs.New;

    /// <summary>Their part in this case ("hook-giver", "hidden hand", "afflicted", "suspect", "witness", "resident").</summary>
    [JsonProperty("plotRole")]
    public string PlotRole { get; set; } = "";

    /// <summary>
    /// One of <see cref="CastImportance"/>: how much they matter in this case. Not their tier in the Society's world
    /// (<see cref="WorldTiers"/>), which is a different thing.
    /// </summary>
    [OneOf(typeof(CastImportance))]
    [JsonProperty("importance")]
    public string Importance { get; set; } = CastImportance.Significant;

    /// <summary>Reads packets stored before "tier" was renamed "importance".</summary>
    [JsonProperty("tier")]
    private string? LegacyTier
    {
        set => Importance = value ?? Importance;
    }

    /// <summary>The <see cref="RoleSlot"/> of the conflict archetype they fill, if any.</summary>
    [JsonProperty("roleSlotId")]
    public string? RoleSlotId { get; set; }

    /// <summary>For new characters: who they are. Persistent ones take this from their definition.</summary>
    [JsonProperty("identity")]
    public CharacterIdentity? Identity { get; set; }

    [JsonProperty("homePlaceId")]
    public string? HomePlaceId { get; set; }

    /// <summary>The house or room in their home place where they live, if the level has one for them.</summary>
    [JsonProperty("homeAffordanceId")]
    public string? HomeAffordanceId { get; set; }

    /// <summary>The place of the level they keep or own as its head, if any; checked against the Society's roster.</summary>
    [JsonProperty("keeps")]
    public string? Keeps { get; set; }

    [JsonProperty("knows")]
    public List<CastKnowledge> Knows { get; set; } = [];

    [JsonProperty("thinks")]
    public List<CastBelief> Thinks { get; set; } = [];

    [JsonProperty("wants")]
    public CastWants Wants { get; set; } = new();

    [JsonProperty("secrets")]
    public List<string> Secrets { get; set; } = [];

    [JsonProperty("lies")]
    public List<CastLie> Lies { get; set; } = [];

    /// <summary>
    /// Which of this person's own prose (a secret, a fear, a drive, their guilt, a belief, their routine, something they might do) gives a fact
    /// away, written by the minds step once the facts exist. An NPC's prompt leaves such prose out while the fact is
    /// withheld. Null in cases from before this was written: then nothing says which prose is safe.
    /// </summary>
    [JsonProperty("givesAway", NullValueHandling = NullValueHandling.Ignore)]
    public List<ProseLink>? GivesAway { get; set; }

    /// <summary>
    /// What this person says when the talk comes to a fact they keep back and have no cover story for (KB-092b), written
    /// by the minds step. Null in cases from before this was written: then they have nothing to say and may invent.
    /// </summary>
    [JsonProperty("deflections", NullValueHandling = NullValueHandling.Ignore)]
    public List<CastDeflection>? Deflections { get; set; }

    /// <summary>Everything written about this person as prose that their own prompt may carry.</summary>
    public IEnumerable<string> Prose() =>
        Secrets.Concat(Wants.Drives).Concat(Wants.Fears).Concat(Thinks.Select(t => t.Belief)).Concat(Wants.PermittedActions.Select(a => a.Description))
            .Append(Wants.Guilt ?? "").Append(Routine).Where(t => t.Length > 0);

    [JsonProperty("routine")]
    public string Routine { get; set; } = "";

    [JsonProperty("voiceNotes")]
    public string VoiceNotes { get; set; } = "";

    /// <summary>Ties to other cast members ("her brother", "owes him money").</summary>
    [JsonProperty("relationships")]
    public List<CastRelationship> Relationships { get; set; } = [];
}

public static class InstanceRefs
{
    /// <summary>A canonical or Society character already in the persistent cast.</summary>
    public const string Persistent = "persistent";

    /// <summary>Created for this case.</summary>
    public const string New = "new";

    /// <summary>A background character raised into the story by this case.</summary>
    public const string Promoted = "promoted";

    public static readonly IReadOnlyList<string> All = [Persistent, New, Promoted];
}

/// <summary>How much a cast member matters in one case.</summary>
public static class CastImportance
{
    public const string Significant = "significant";
    public const string Resident = "resident";

    public static readonly IReadOnlyList<string> All = [Significant, Resident];
}

/// <summary>A named person in the story who is not in the cast: a wife far away, the drowned man, a son in America.</summary>
/// <summary>A level's public fact ("three men drowned in the 1871 flood") and what this case says lay behind it.</summary>
public sealed class PublicFactExplanation
{
    /// <summary>pf1, pf2... in the order of the level's public facts.</summary>
    [IdsOf(IdKinds.PublicFact)]
    [JsonProperty("publicFactId")]
    public string PublicFactId { get; set; } = "";

    /// <summary>The fact's text, copied from the level by the engine.</summary>
    [JsonProperty("fact")]
    public string Fact { get; set; } = "";

    /// <summary>What really lay behind it, or how it changed, in one or two sentences.</summary>
    [JsonProperty("explanation")]
    public string Explanation { get; set; } = "";
}

public sealed class OffstagePerson
{
    /// <summary>A short id for knowledge sources: told:offstage:&lt;id&gt;.</summary>
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>Who they are to the cast ("Bengt's wife", "the drowned sawyer").</summary>
    [JsonProperty("relation")]
    public string Relation { get; set; } = "";

    [JsonProperty("note")]
    public string Note { get; set; } = "";
}

/// <summary>A fact a character knows and how they came to know it.</summary>
public sealed class CastKnowledge
{
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("factId")]
    public string FactId { get; set; } = "";

    /// <summary>
    /// "witnessed", "self" (they did it), "lore" (old knowledge), "told:{characterId}", "told:bystander:{role}" (gossip
    /// from someone outside the cast: hearsay) or "found:{channelId}".
    /// </summary>
    [JsonProperty("source")]
    public string Source { get; set; } = KnowledgeSources.Witnessed;

    [JsonProperty("when")]
    public string When { get; set; } = "";
}

public static class KnowledgeSources
{
    public const string Witnessed = "witnessed";
    public const string Self = "self";
    public const string Lore = "lore";
    public const string ToldPrefix = "told:";

    /// <summary>Gossip from someone outside the cast ("told:bystander:carter"): hearsay, never a fact's own way in.</summary>
    public const string BystanderPrefix = "told:bystander:";

    /// <summary>Told by a named person who never appears ("told:offstage:greta"): hearsay too, by the same rules.</summary>
    public const string OffstagePrefix = "told:offstage:";

    /// <summary>
    /// Read in a newspaper ("told:press:upsala", fixes 7, section 9): what a forwarded cutting asserts, which its reader
    /// knows only from print. Hearsay too: never a fact's own way in.
    /// </summary>
    public const string PressPrefix = "told:press:";

    public static string Press(string paper) => PressPrefix + paper;

    public static bool IsHearsay(string? source) =>
        source?.StartsWith(BystanderPrefix, StringComparison.Ordinal) == true || source?.StartsWith(OffstagePrefix, StringComparison.Ordinal) == true
        || source?.StartsWith(PressPrefix, StringComparison.Ordinal) == true;

    /// <summary>Every form a source may take, for an error that says what to write.</summary>
    public const string Forms = "witnessed, self, lore, told:<characterId>, told:offstage:<id>, told:bystander:<role>, told:press:<paper>, found:<channelId>";

    /// <summary>Why a source does not read in this case (a teller not in the cast, a channel it does not have), or null.</summary>
    public static string? Problem(CasePacket packet, string source)
    {
        if (source is Witnessed or Self or Lore)
        {
            return null;
        }

        foreach (var prefix in new[] { OffstagePrefix, BystanderPrefix, PressPrefix })
        {
            if (source.StartsWith(prefix, StringComparison.Ordinal))
            {
                var who = source[prefix.Length..];
                return who.Length == 0 ? $"'{source}' names no one. Allowed: {Forms}."
                    : prefix == OffstagePrefix && !packet.OffstagePeople.Exists(o => o.Id == who) ? $"'{who}' is not among the offstage people."
                    : null;
            }
        }

        if (source.StartsWith(FoundPrefix, StringComparison.Ordinal))
        {
            return packet.FindChannel(source[FoundPrefix.Length..]) is null ? $"There is no channel {source[FoundPrefix.Length..]}." : null;
        }

        if (source.StartsWith(ToldPrefix, StringComparison.Ordinal))
        {
            return packet.FindCast(source[ToldPrefix.Length..]) is null ? $"'{source[ToldPrefix.Length..]}' is not in the cast." : null;
        }

        return $"'{source}' is not a source. Allowed: {Forms}.";
    }
    public const string FoundPrefix = "found:";

    public static string Told(string characterId) => ToldPrefix + characterId;

    public static string Found(string channelId) => FoundPrefix + channelId;
}

/// <summary>What a character thinks, possibly wrong.</summary>
public sealed class CastBelief
{
    [JsonProperty("belief")]
    public string Belief { get; set; } = "";

    [JsonProperty("true")]
    public bool True { get; set; }
}

public sealed class CastWants
{
    [JsonProperty("drives")]
    public List<string> Drives { get; set; } = [];

    [JsonProperty("fears")]
    public List<string> Fears { get; set; } = [];

    [JsonProperty("guilt")]
    public string? Guilt { get; set; }

    /// <summary>How exposed they believe they are, 0 (safe) to 1 (found out).</summary>
    [JsonProperty("exposureBelief")]
    public double ExposureBelief { get; set; }

    /// <summary>The actions their drives permit when desperation rises (see <see cref="DesperationTiers"/>).</summary>
    [JsonProperty("permittedActions")]
    public List<CharacterAction> PermittedActions { get; set; } = [];
}

/// <summary>A drive-permitted action, unlocked at a desperation tier.</summary>
public sealed class CharacterAction
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>One of <see cref="DesperationTiers"/>: how desperate they must be before they do it.</summary>
    [OneOf(typeof(DesperationTiers))]
    [JsonProperty("desperation")]
    public string Desperation { get; set; } = DesperationTiers.Low;

    /// <summary>Reads packets stored before "tier" was renamed "desperation".</summary>
    [JsonProperty("tier")]
    private string? LegacyTier
    {
        set => Desperation = value ?? Desperation;
    }

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>What it does to the world: channels it closes or opens, facts it emits.</summary>
    [JsonProperty("effects")]
    public List<string> Effects { get; set; } = [];
}

public static class DesperationTiers
{
    /// <summary>Lie, deflect.</summary>
    public const string Low = "low";

    /// <summary>Hide or destroy evidence, intimidate, plead.</summary>
    public const string Medium = "medium";

    /// <summary>Flee, confess, help the group, or at the extreme silence someone.</summary>
    public const string High = "high";

    public static readonly IReadOnlyList<string> All = [Low, Medium, High];

    /// <summary>Tension at which medium and high desperation are reached: the pressure the case has built by then.</summary>
    public const double MediumFrom = 0.35;

    public const double HighFrom = 0.65;

    /// <summary>The tiers of action open to a desperate person once tension reaches <paramref name="threshold"/>.</summary>
    public static IReadOnlyList<string> UnlockedAt(double threshold) =>
        threshold >= HighFrom ? All : threshold >= MediumFrom ? [Low, Medium] : [Low];
}

public sealed class CastLie
{
    /// <summary>The fact they lie about.</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("about")]
    public string About { get; set; } = "";

    [JsonProperty("story")]
    public string Story { get; set; } = "";
}

/// <summary>
/// How a person turns the talk aside from a fact they keep back. Unlike a lie it is something they could truthfully
/// say, and it neither states nor denies the fact: both parts are in their prompt while the fact is not.
/// </summary>
public sealed class CastDeflection
{
    /// <summary>The fact they keep back.</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("about")]
    public string About { get; set; } = "";

    /// <summary>What a question about it would be about, in words that do not give the fact away ("the dam", "this year's offering").</summary>
    [JsonProperty("topic")]
    public string Topic { get; set; } = "";

    /// <summary>What they answer.</summary>
    [JsonProperty("says")]
    public string Says { get; set; } = "";
}

/// <summary>One piece of a person's prose and the facts someone hearing it would learn or guess.</summary>
public sealed class ProseLink
{
    /// <summary>The prose, word for word as it stands in the person's record.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";

    [IdsOf(IdKinds.Fact)]
    [JsonProperty("factIds")]
    public List<string> FactIds { get; set; } = [];
}

public sealed class CastRelationship
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    /// <summary>What the other person is to this one, from this one's side: "his wife", "her brother", "owes him money".</summary>
    [JsonProperty("nature")]
    public string Nature { get; set; } = "";

    /// <summary>-3 (hatred) to +3 (love).</summary>
    [JsonProperty("sentiment")]
    public int Sentiment { get; set; }
}

/// <summary>A false trail that can be followed to its own honest end (spec 7.7).</summary>
public sealed class DecoyThread
{
    [JsonProperty("threadId")]
    public string ThreadId { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>A decoy creature with its own arc, if any.</summary>
    [JsonProperty("vaesenId")]
    public string? VaesenId { get; set; }

    /// <summary>The facts that point down this trail.</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("factIds")]
    public List<string> FactIds { get; set; } = [];

    /// <summary>True facts that clear the trail from every angle.</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("clearedByFactIds")]
    public List<string> ClearedByFactIds { get; set; } = [];

    [JsonProperty("resolution")]
    public string Resolution { get; set; } = "";
}

/// <summary>
/// Something in the case that frightens whoever sees it: each investigator who does rolls against their Willpower,
/// once (<see cref="Behaviour.FearRules"/>). It can be met in more than one way (a beat seen as it happens, or what
/// it left behind found later); whichever comes first for a character is the one they roll for.
/// </summary>
public sealed class FearMoment
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>What it is, in a few words for the player ("the body in the stable").</summary>
    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>How frightening: 1 (unnerving) to 3 (a horror).</summary>
    [JsonProperty("value")]
    public int Value { get; set; } = 1;

    /// <summary>Beats that show it to those at their place when they happen.</summary>
    [JsonProperty("beatIds")]
    public List<string> BeatIds { get; set; } = [];

    /// <summary>Clues (channels no person tells) that show it to whoever finds them.</summary>
    [JsonProperty("channelIds")]
    public List<string> ChannelIds { get; set; } = [];

    /// <summary>Other moments that take the edge off this one: one step less for a character who has faced any of them.</summary>
    [JsonProperty("easedByMomentIds")]
    public List<string> EasedByMomentIds { get; set; } = [];

    public const int MinValue = 1;
    public const int MaxValue = 3;
}

/// <summary>An authored beat that fires when tension crosses its threshold, where and when it may.</summary>
public sealed class CaseBeat
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>0 to 1 on the tension dial.</summary>
    [JsonProperty("threshold")]
    public double Threshold { get; set; }

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    [JsonProperty("requires")]
    public BeatRequirements Requires { get; set; } = new();

    /// <summary>Facts the beat puts into the world (and usually in front of the players).</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("emitsFactIds")]
    public List<string> EmitsFactIds { get; set; } = [];

    /// <summary>The cast member who acts, if any.</summary>
    [IdsOf(IdKinds.Cast)]
    [JsonProperty("actorId")]
    public string? ActorId { get; set; }

    /// <summary>Which of the actor's permitted actions this is (fixes 3, section 4).</summary>
    [JsonProperty("actionId")]
    public string? ActionId { get; set; }
}

public sealed class BeatRequirements
{
    [IdsOf(IdKinds.Place)]
    [JsonProperty("place")]
    public string? Place { get; set; }

    [JsonProperty("time")]
    public string? Time { get; set; }
}

public sealed class CaseClimax
{
    [JsonProperty("threshold")]
    public double Threshold { get; set; } = 0.85;

    [JsonProperty("conditions")]
    public BeatRequirements Conditions { get; set; } = new();

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>The cast member who acts in the climax, if any.</summary>
    [IdsOf(IdKinds.Cast)]
    [JsonProperty("actorId")]
    public string? ActorId { get; set; }

    /// <summary>Which of the actor's permitted actions it is.</summary>
    [JsonProperty("actionId")]
    public string? ActionId { get; set; }
}

/// <summary>A way to end the case once the truth is understood, and what it does to the world.</summary>
public sealed class ResolutionLever
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>One of <see cref="SolveDepths"/>.</summary>
    [OneOf(typeof(SolveDepths))]
    [JsonProperty("solveDepth")]
    public string SolveDepth { get; set; } = SolveDepths.Crude;

    /// <summary>Facts the players must have to see this lever at all.</summary>
    [IdsOf(IdKinds.Fact)]
    [JsonProperty("requiresFactIds")]
    public List<string> RequiresFactIds { get; set; } = [];

    [JsonProperty("consequences")]
    public LeverConsequences Consequences { get; set; } = new();

    /// <summary>
    /// What the players must do for the lever to take effect, besides knowing its facts (fixes 3, section 9): where,
    /// when and before whom. The runtime marks each done as it happens.
    /// </summary>
    [JsonProperty("requiredDeeds")]
    public List<LeverDeed> RequiredDeeds { get; set; } = [];

    /// <summary>One of <see cref="DeedOrders"/>: whether the deeds must be done in the order listed.</summary>
    [OneOf(typeof(DeedOrders))]
    [JsonProperty("deedOrder")]
    public string DeedOrder { get; set; } = DeedOrders.Any;
}

/// <summary>What a creature wants, will accept and will not forgive, and how it answers what the players try.</summary>
public sealed class CreatureMind
{
    [JsonProperty("vaesenId")]
    public string VaesenId { get; set; } = "";

    [JsonProperty("wants")]
    public List<string> Wants { get; set; } = [];

    /// <summary>What it would accept to be appeased.</summary>
    [JsonProperty("terms")]
    public List<string> Terms { get; set; } = [];

    /// <summary>The deep lever's deeds its terms ask for: how the runtime knows the terms are met.</summary>
    [IdsOf(IdKinds.Deed)]
    [JsonProperty("termDeedIds")]
    public List<string> TermDeedIds { get; set; } = [];

    /// <summary>What insults it beyond appeasing.</summary>
    [JsonProperty("redLines")]
    public List<string> RedLines { get; set; } = [];

    [JsonProperty("knows")]
    public List<CastKnowledge> Knows { get; set; } = [];

    [JsonProperty("thinks")]
    public List<CastBelief> Thinks { get; set; } = [];

    /// <summary>Whom it holds responsible, and why (fixes 4, section 8): a reason, not a mistaken belief.</summary>
    [JsonProperty("blames")]
    public List<CreatureBlame> Blames { get; set; } = [];

    /// <summary>How it speaks, if at all.</summary>
    [JsonProperty("voice")]
    public string Voice { get; set; } = "";

    [JsonProperty("reactions")]
    public CreatureReactions Reactions { get; set; } = new();
}

public sealed class CreatureBlame
{
    [IdsOf(IdKinds.Cast)]
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("why")]
    public string Why { get; set; } = "";
}

/// <summary>How the creature answers each approach the players may take.</summary>
public sealed class CreatureReactions
{
    [JsonProperty("offering")]
    public string Offering { get; set; } = "";

    [JsonProperty("threat")]
    public string Threat { get; set; } = "";

    [JsonProperty("steel")]
    public string Steel { get; set; } = "";

    [JsonProperty("prayer")]
    public string Prayer { get; set; } = "";

    [JsonProperty("bargain")]
    public string Bargain { get; set; } = "";

    [JsonProperty("apology")]
    public string Apology { get; set; } = "";

    [JsonProperty("lie")]
    public string Lie { get; set; } = "";
}

/// <summary>One thing the players must do for a lever: dig up the strap, burn it, expose the hand before witnesses.</summary>
public sealed class LeverDeed
{
    /// <summary>"r3-d1": the lever's id and the deed's number.</summary>
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>Where it must happen; null for anywhere.</summary>
    [IdsOf(IdKinds.Place)]
    [JsonProperty("place")]
    public string? Place { get; set; }

    /// <summary>The spot in that place, if it matters.</summary>
    [IdsOf(IdKinds.Affordance)]
    [JsonProperty("affordanceId")]
    public string? AffordanceId { get; set; }

    /// <summary>When it must happen (the channels' times: night, dusk, sunday...); null for any time.</summary>
    [JsonProperty("time")]
    public string? Time { get; set; }

    /// <summary>Who must do it (fixes 4, section 6): cast ids, or "players"; the deed is done only when they do it.</summary>
    [JsonProperty("performedBy")]
    public DeedPerformers PerformedBy { get; set; } = new();

    /// <summary>Cast members who must be present, besides the performers.</summary>
    [IdsOf(IdKinds.Cast)]
    [JsonProperty("witnesses")]
    public List<string> Witnesses { get; set; } = [];

    /// <summary>One of <see cref="WitnessRules"/>: whether any or all of the witnesses must be there.</summary>
    [OneOf(typeof(WitnessRules))]
    [JsonProperty("witnessRule")]
    public string WitnessRule { get; set; } = WitnessRules.Any;
}

public sealed class DeedPerformers
{
    public const string Players = "players";

    [IdsOf(IdKinds.Performer)]
    [JsonProperty("who")]
    public List<string> Who { get; set; } = [];

    /// <summary>One of <see cref="WitnessRules"/>: whether any or all of them must act.</summary>
    [OneOf(typeof(WitnessRules))]
    [JsonProperty("rule")]
    public string Rule { get; set; } = WitnessRules.All_;
}

public static class DeedOrders
{
    public const string Any = "any";
    public const string Listed = "listed";

    public static readonly IReadOnlyList<string> All = [Any, Listed];
}

public static class WitnessRules
{
    public const string Any = "any";
    public const string All_ = "all";

    public static readonly IReadOnlyList<string> All = [Any, All_];
}

public static class SolveDepths
{
    /// <summary>Simply defeats or destroys.</summary>
    public const string Crude = "crude";

    /// <summary>Eases the grievance or drives the creature off without answering the cause.</summary>
    public const string Partial = "partial";

    /// <summary>Answers the grievance at its root.</summary>
    public const string Deep = "deep";

    public static readonly IReadOnlyList<string> All = [Crude, Partial, Deep];
}

public sealed class LeverConsequences
{
    [JsonProperty("world")]
    public List<string> World { get; set; } = [];

    [JsonProperty("attitudes")]
    public List<AttitudeChange> Attitudes { get; set; } = [];

    /// <summary>Who dies or leaves if the Society ends it this way; written back to the world.</summary>
    [JsonProperty("fates")]
    public List<CharacterFate> Fates { get; set; } = [];
}

public sealed class CharacterFate
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    /// <summary>"dead" or "departed" (<see cref="CharacterStatuses"/>).</summary>
    [JsonProperty("status")]
    public string Status { get; set; } = CharacterStatuses.Departed;

    [JsonProperty("reason")]
    public string Reason { get; set; } = "";
}

public sealed class AttitudeChange
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("change")]
    public string Change { get; set; } = "";

    /// <summary>How their attitude toward the Society moves, -3 to +3.</summary>
    [JsonProperty("delta")]
    public int Delta { get; set; }
}

public sealed class SeasonThreadLink
{
    [JsonProperty("threadId")]
    public string ThreadId { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    [JsonProperty("factIds")]
    public List<string> FactIds { get; set; } = [];
}

public sealed class CaseTension
{
    [JsonProperty("start")]
    public double Start { get; set; } = 0.1;

    /// <summary>How much uncovering each fact raises the dial.</summary>
    [JsonProperty("factWeights")]
    public Dictionary<string, double> FactWeights { get; set; } = [];

    /// <summary>The dial when the Society arrives: the start, since what the hook tells weighs nothing.</summary>
    [JsonProperty("arrival")]
    public double Arrival { get; set; }

    /// <summary>The facts on the way to the deep solve: its lever's facts and those needed to reach them.</summary>
    [JsonProperty("deepPath")]
    public List<string> DeepPath { get; set; } = [];

    /// <summary>Where the dial ends along the deep path: about 1.15 times the climax threshold.</summary>
    [JsonProperty("deepPathTotal")]
    public double DeepPathTotal { get; set; }
}

public sealed class CaseValidation
{
    [JsonProperty("passed")]
    public bool Passed { get; set; }

    [JsonProperty("issues")]
    public List<CoherenceIssue> Issues { get; set; } = [];

    /// <summary>How many validator runs it took, over all steps.</summary>
    [JsonProperty("runs")]
    public int Runs { get; set; }

    /// <summary>
    /// The case passed, but a blocking critic issue was not fixed (review 3, item 3): someone should read it, or fix
    /// those points by hand, before it is played.
    /// </summary>
    [JsonProperty("needsReview", DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool NeedsReview { get; set; }
}
