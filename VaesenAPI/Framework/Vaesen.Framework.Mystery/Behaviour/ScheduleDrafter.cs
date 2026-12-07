using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Ai;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Services;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>What the drafting of one case's schedules came to.</summary>
public sealed class ScheduleDraftResult
{
    public CaseSchedules Schedules { get; set; } = new();

    public List<ScheduleIssue> Issues { get; set; } = [];

    public long InputTokens { get; set; }

    public long OutputTokens { get; set; }
}

/// <summary>
/// Has a model read a finished case and write down each person's own habits and what the case commits them to
/// (BH-021, BH-030): the Tuesday meeting, the walk at night, where they were when it happened. The draft is cleaned
/// and laid over the everyday rounds by <see cref="ScheduleBuilder"/>, and checked by <see cref="ScheduleValidator"/>.
/// One call per case. A case can also be scheduled without it, from the rounds and its channels alone.
/// </summary>
public sealed class ScheduleDrafter(IMysteryModel model, IOptions<MysteryOptions> options)
{
    public const string System = """
        You plan where the people of a finished mystery case are through the week, for a game in Sweden in the 1870s
        in which they walk about their village while the players investigate. You are given the whole case, hidden
        truth included: you write for the game's engine, never for a player. Be exact and sparing. Answer only with
        the structure asked for.
        """;

    public async Task<ResultBase<ScheduleDraftResult>> DraftAsync(CasePacket packet, LevelDefinition level, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<ScheduleDraftResult>();
        var onLevel = packet.Cast.Where(m => level.Places.Exists(p => p.Id == m.HomePlaceId)).ToList();
        var context = JsonConvert.SerializeObject(new
        {
            title = packet.Title,
            truth = packet.Truth,
            hook = packet.Hook.Text,
            places = level.Places.Select(p => new { p.Id, p.Name, affordances = ScheduleBuilder.AffordancesOf(packet, p) }),
            people = onLevel.Select(m => new
            {
                m.CharacterId,
                m.Name,
                m.Identity.Occupation,
                m.PlotRole,
                m.HomePlaceId,
                m.HomeAffordanceId,
                m.Routine,
                m.Secrets,
                round = Rounds.Kind(m.Identity.Occupation),
                tells = packet.Channels.Where(c => c.SourceCharacterId == m.CharacterId)
                    .Select(c => new { c.Id, c.PlaceId, c.AffordanceId, times = ScheduleBuilder.TimeWords(c) }),
            }),
            beats = packet.Beats,
            climax = packet.Climax,
        }, Formatting.None);

        var instruction = $"""
            # Write the schedules

            Code already gives every person the ordinary day of their trade (the "round" named for each: up early, work,
            meals at home, bed by half past nine, church on Sunday morning). Write only what that leaves out.

            - arrivalWeekday and arrivalTime: the weekday and time of day the Society arrives, so that the days the case
              names ("the hunt is on Thursday night") fall where the case puts them.
            - people: for each person listed, the blocks that are theirs and not everyone's.
              - Their own habits, from their routine: a meeting on Tuesday evenings, a morning at the mine office, an
                afternoon walk to a neighbour. commitment false.
              - What the case depends on: where the truth, a beat or the climax says they are at a named time; a secret
                errand at night; where they must be for something they tell to be told there at the time it names
                (see "tells": the times are words like night or sunday). commitment true, with a short reason.
            - A block: days (lowercase weekday names; empty for every day), from and to as HH:mm on the 24-hour clock,
              activity (one of {string.Join(", ", Activities.All)}), placeId and affordanceId.
            - placeId is one of the places given, and affordanceId one of that place's own affordances, or null.
            - A block never crosses midnight. Write a night out as two blocks: up to 24:00, and from 00:00.
            - Mark as a commitment only what would break the case if they were elsewhere. Most blocks are not.
            - At most eight blocks a person. Someone with nothing of their own gets an empty list.
            - reason is for the gamemaster: plain, one line, and it may name the truth.
            - Leave source as "own".
            """;

        var o = options.Value;
        var reply = await model.GenerateAsync<CaseSchedules>(new ModelRequest
        {
            Step = "schedule",
            Model = o.CreativeModel,
            MaxTokens = 16000,
            System = System,
            Context = context,
            Instruction = instruction,
        }, cancellationToken).ConfigureAwait(false);
        if (!reply.Success || reply.Result is null)
        {
            return ret.Fail(reply.ErrorMessage, reply.ErrorCode);
        }

        // Whatever the model wrote as the source of a block, what it drafts is the people's own: the rounds and the
        // channels' blocks are code's to add.
        foreach (var block in reply.Result.Value.People.SelectMany(p => p.Blocks))
        {
            block.Source = Sources.Own;
        }

        var built = ScheduleBuilder.Build(packet, level, reply.Result.Value);
        var previous = packet.Schedules;
        packet.Schedules = built;
        var issues = ScheduleValidator.Check(packet, level);
        packet.Schedules = previous;
        return ret.Ok(new ScheduleDraftResult
        {
            Schedules = built,
            Issues = issues,
            InputTokens = reply.Result.InputTokens,
            OutputTokens = reply.Result.OutputTokens,
        });
    }
}
