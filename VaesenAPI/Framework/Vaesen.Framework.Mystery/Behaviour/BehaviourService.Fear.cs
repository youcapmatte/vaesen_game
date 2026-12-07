using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Behaviour;

/// <summary>
/// The Fear check. An investigator who sees something frightening rolls one twenty-sided die against their Willpower:
///
///   the roll must be at most  Willpower + 5 - 3 x Fear + 1 for each companion who is there (three at most).
///
/// A 1 always holds and a 20 always breaks. With a Willpower of 10 and nobody near, Fear 1 is held 12 times in 20,
/// Fear 2 nine times, Fear 3 six times. Who breaks runs from what they saw, and the game takes their feet for
/// <see cref="FleeSeconds"/>. The API rolls; the game server only says who was there.
/// </summary>
public static class FearRules
{
    public const int DefaultWillpower = 10;
    public const int MinWillpower = 1;
    public const int MaxWillpower = 20;
    public const int DieSides = 20;
    public const int MaxCompanions = 3;

    /// <summary>The highest roll that holds: never below 1 (a 1 always holds) nor above 19 (a 20 always breaks).</summary>
    public static int Target(int willpower, int fear, int companions) =>
        Math.Clamp(Math.Clamp(willpower, MinWillpower, MaxWillpower) + 5 - 3 * fear + Math.Clamp(companions, 0, MaxCompanions), 1, DieSides - 1);

    public static bool Holds(int roll, int target) => roll <= target;

    /// <summary>How long someone who broke runs before their feet are their own again (real seconds).</summary>
    public static int FleeSeconds(int fear) => 4 + 2 * fear;
}

/// <summary>Who has just seen a beat happen or found a clue, as the game server reports it.</summary>
public sealed class FearReport
{
    /// <summary>What they saw: the beat's id ("b2", or "climax") or the clue's channel id ("c48").</summary>
    [JsonProperty("triggerId")]
    public string TriggerId { get; set; } = "";

    [JsonProperty("characters")]
    public List<FearWitness> Characters { get; set; } = [];
}

public sealed class FearWitness
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    /// <summary>The character's Willpower, as the game server has it from their record; the default when left out.</summary>
    [JsonProperty("willpower")]
    public int? Willpower { get; set; }

    /// <summary>How many other investigators are with them.</summary>
    [JsonProperty("companions")]
    public int Companions { get; set; }
}

/// <summary>How one investigator's Fear check went.</summary>
public sealed class FearOutcome
{
    [JsonProperty("characterId")]
    public string CharacterId { get; set; } = "";

    [JsonProperty("momentId")]
    public string MomentId { get; set; } = "";

    [JsonProperty("value")]
    public int Value { get; set; }

    [JsonProperty("roll")]
    public int Roll { get; set; }

    [JsonProperty("target")]
    public int Target { get; set; }

    [JsonProperty("passed")]
    public bool Passed { get; set; }

    /// <summary>How long the game is to make them run (real seconds); 0 for one who held.</summary>
    [JsonProperty("fleeSeconds")]
    public int FleeSeconds { get; set; }

    /// <summary>The line for that player.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}

public sealed partial class BehaviourService
{
    /// <summary>The die: 1 to 20. Replaced in tests.</summary>
    public Func<int> FearDie { get; set; } = () => Random.Shared.Next(1, FearRules.DieSides + 1);

    /// <summary>
    /// The Fear checks of those who have just seen a beat or found a clue. Only for what has in fact happened in the
    /// run (the beat has fired, the clue's fact is known), and once for each character at each moment: asked again,
    /// nothing is rolled and nothing comes back.
    /// </summary>
    public async Task<ResultBase<List<FearOutcome>>> FearAsync(string societyId, string mysteryId, FearReport report, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<List<FearOutcome>>();
        var stored = await cases.GetAsync(societyId, mysteryId, cancellationToken).ConfigureAwait(false);
        if (!stored.Success || stored.Result is null)
        {
            return ret.Fail("There is no such case.", ErrorCodes.NotFound);
        }

        var packet = stored.Result.Packet;
        var moments = (packet.FearMoments ?? []).Where(m => m.BeatIds.Contains(report.TriggerId) || m.ChannelIds.Contains(report.TriggerId)).ToList();
        var witnesses = report.Characters.Where(c => !string.IsNullOrWhiteSpace(c.CharacterId)).DistinctBy(c => c.CharacterId).ToList();
        if (moments.Count == 0 || witnesses.Count == 0)
        {
            return ret.Ok([]);
        }

        // Rolled here, once: the change below may run again if someone else saved the run in between.
        var rolls = moments.SelectMany(m => witnesses.Select(w => (Key: (m.Id, w.CharacterId), Roll: Math.Clamp(FearDie(), 1, FearRules.DieSides)))).ToDictionary(r => r.Key, r => r.Roll);
        var now = DateTime.UtcNow;
        var outcomes = new List<FearOutcome>();
        var changed = await runs.ChangeAsync(societyId, mysteryId, run =>
        {
            outcomes = [];
            var seen = packet.FindChannel(report.TriggerId) is { } channel ? run.Knows(channel.FactId) : run.HasFired(report.TriggerId);
            if (!seen || run.Ending is not null)
            {
                return false;
            }

            var clock = run.Clock is null ? null : Advance(run.Clock, now);
            foreach (var moment in moments)
            {
                foreach (var witness in witnesses.Where(w => run.FearCheckOf(moment.Id, w.CharacterId) is null))
                {
                    var eased = moment.EasedByMomentIds.Exists(id => run.FearCheckOf(id, witness.CharacterId) is not null);
                    var value = Math.Clamp(moment.Value - (eased ? 1 : 0), FearMoment.MinValue, FearMoment.MaxValue);
                    var target = FearRules.Target(witness.Willpower ?? FearRules.DefaultWillpower, value, witness.Companions);
                    var roll = rolls[(moment.Id, witness.CharacterId)];
                    var passed = FearRules.Holds(roll, target);
                    run.FearChecks.Add(new FearCheck { MomentId = moment.Id, CharacterId = witness.CharacterId, Value = value, Roll = roll, Target = target, Passed = passed, Day = clock?.Day ?? 0, Minute = (int)(clock?.Minute ?? 0) });
                    outcomes.Add(new FearOutcome
                    {
                        CharacterId = witness.CharacterId,
                        MomentId = moment.Id,
                        Value = value,
                        Roll = roll,
                        Target = target,
                        Passed = passed,
                        FleeSeconds = passed ? 0 : FearRules.FleeSeconds(value),
                        Text = $"Fear {value}{(string.IsNullOrWhiteSpace(moment.Name) ? "" : $", {moment.Name}")}: you rolled {roll} and needed {target} or less. "
                            + (passed ? "You hold your nerve." : "Your nerve breaks, and you run."),
                    });
                }
            }

            return outcomes.Count > 0;
        }, cancellationToken).ConfigureAwait(false);

        return changed.Success ? ret.Ok(outcomes) : ret.Fail(changed.ErrorMessage, changed.ErrorCode);
    }
}
