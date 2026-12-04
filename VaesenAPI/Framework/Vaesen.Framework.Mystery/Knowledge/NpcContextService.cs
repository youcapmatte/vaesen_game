using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Services;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>What a dialogue front end sends to get an NPC's context pack (requirements section 8.2).</summary>
public sealed class NpcContextRequest
{
    [JsonProperty("societyId")]
    public string SocietyId { get; set; } = "";

    [JsonProperty("mysteryId")]
    public string MysteryId { get; set; } = "";

    /// <summary>The NPC's trust in the investigator it is speaking with, 0 to 3.</summary>
    [JsonProperty("trust")]
    public int Trust { get; set; }

    [JsonProperty("tension")]
    public double Tension { get; set; }

    [JsonProperty("placeId")]
    public string? PlaceId { get; set; }

    /// <summary>Facts the players hold besides what the hook told them. (The ledger will supply these; until then the caller does.)</summary>
    [JsonProperty("knownFactIds")]
    public List<string> KnownFactIds { get; set; } = [];

    /// <summary>The skills a roll has succeeded with in this conversation.</summary>
    [JsonProperty("rolls")]
    public List<string> Rolls { get; set; } = [];

    [JsonProperty("times")]
    public List<string> Times { get; set; } = [];

    [JsonProperty("items")]
    public List<string> Items { get; set; } = [];

    [JsonProperty("firedBeatIds")]
    public List<string> FiredBeatIds { get; set; } = [];
}

/// <summary>An NPC's context pack as a dialogue front end gets it: what to put in the prompt, and nothing of why.</summary>
public sealed class NpcContext
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    /// <summary>The same text at every call for this character in this case: the part to cache.</summary>
    [JsonProperty("prefix")]
    public string Prefix { get; set; } = "";

    /// <summary>What follows the state of play.</summary>
    [JsonProperty("dynamic")]
    public string Dynamic { get; set; } = "";

    /// <summary>The facts whose content is in the pack, with ids, for the reveal check.</summary>
    [JsonProperty("facts")]
    public List<PackFact> Facts { get; set; } = [];

    [JsonProperty("sttKeywords")]
    public List<string> SttKeywords { get; set; } = [];
}

/// <summary>Compiles an NPC's pack from the stored case, the content and the Society's world.</summary>
public sealed class NpcContextService(ICasePacketStore cases, IContentStore content, IWorldStore worlds, IOptions<MysteryOptions> options, Behaviour.BehaviourService? behaviour = null, KnowledgeWriter? writer = null)
{
    public async Task<ResultBase<NpcContext>> GetAsync(string characterId, NpcContextRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<NpcContext>();
        if (string.IsNullOrWhiteSpace(request.SocietyId) || string.IsNullOrWhiteSpace(request.MysteryId))
        {
            return ret.Fail("societyId and mysteryId are required.", ErrorCodes.Invalid);
        }

        var stored = await cases.GetAsync(request.SocietyId, request.MysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        if (packet.FindCast(characterId) is null)
        {
            return ret.Fail("That character is not in the case.", ErrorCodes.NotFound);
        }

        var pack = await content.GetPackAsync(options.Value.SettingId, cancellationToken).ConfigureAwait(false);
        if (!pack.Success || pack.Result is null)
        {
            return ret.Fail(pack.ErrorMessage, pack.ErrorCode);
        }

        // A Society that has not been seeded has no world yet; the pack is then compiled from the case alone.
        var world = await worlds.GetAsync(request.SocietyId, cancellationToken).ConfigureAwait(false);

        var state = DisclosureState.AtStart(packet);
        state.Trust = Math.Clamp(request.Trust, 0, 3);
        state.Tension = Math.Clamp(request.Tension, 0, 1);
        state.PlaceId = request.PlaceId;
        state.KnownFactIds.UnionWith(request.KnownFactIds);
        if (writer is not null)
        {
            // What the players have been told so far in this case, from the ledger: it opens what asks for a known fact,
            // and tells someone who lied about it that the players know (KB-092c).
            var ledger = await writer.LedgerAsync(request.SocietyId, request.MysteryId, cancellationToken).ConfigureAwait(false);
            state.KnownFactIds.UnionWith(ledger.Entries.Select(e => e.FactId));
        }

        state.Rolls.UnionWith(request.Rolls);
        state.Times.UnionWith(request.Times);
        if (request.Times.Count == 0 && behaviour is not null)
        {
            // The caller did not say what time it is: the world's clock does, so what is only told at night is told at
            // night (BH-100). A world with no clock yet starts one at the Society's arrival.
            var clock = await behaviour.ClockAsync(request.SocietyId, request.MysteryId, null, cancellationToken).ConfigureAwait(false);
            if (clock.Success && clock.Result is not null)
            {
                state.Times.UnionWith(Behaviour.DayTimes.Now(clock.Result.Weekday, (int)clock.Result.Minute));
            }
        }
        state.Items.UnionWith(request.Items);
        state.FiredBeatIds.UnionWith(request.FiredBeatIds);

        var compiled = ContextCompiler.Compile(new CompileRequest
        {
            // Approval gates what a new case may be made from. A case that exists is played from the content it was made from.
            Pack = pack.Result,
            Packet = packet,
            World = world.Success ? world.Result : null,
            CharacterId = characterId,
            State = state,
        });

        return ret.Ok(new NpcContext
        {
            CharacterId = compiled.CharacterId,
            Name = compiled.Name,
            Prefix = compiled.Prefix,
            Dynamic = compiled.Dynamic,
            Facts = compiled.Facts,
            SttKeywords = compiled.SttKeywords,
        });
    }
}
