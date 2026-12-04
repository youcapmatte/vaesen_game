using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Behaviour;

public sealed record ScheduleIssue(string Location, string Explanation, bool IsError = true)
{
    public override string ToString() => $"{(IsError ? "error" : "warning")} at {Location}: {Explanation}";
}

/// <summary>
/// Checks a case's schedules against the case (BH-034): nobody is ever without a block, every block is at a place of
/// the level, nothing pushes a commitment aside, every channel has its source awake at its place when it can be told,
/// and everyone sleeps at home unless the case keeps them out.
/// </summary>
public static class ScheduleValidator
{
    public static List<ScheduleIssue> Check(CasePacket packet, LevelDefinition level)
    {
        var issues = new List<ScheduleIssue>();
        if (packet.Schedules is not { } schedules)
        {
            issues.Add(new ScheduleIssue("schedules", "The case has no schedules.", IsError: false));
            return issues;
        }

        foreach (var member in packet.Cast.Where(m => level.Places.Exists(p => p.Id == m.HomePlaceId)))
        {
            var at = $"schedule:{member.CharacterId}";
            if (schedules.Find(member.CharacterId) is not { } person)
            {
                issues.Add(new ScheduleIssue(at, $"{member.Name} lives on the level and has no schedule."));
                continue;
            }

            foreach (var block in person.Blocks)
            {
                var place = level.Places.Find(p => p.Id == block.PlaceId);
                var (from, to) = (DayTimes.Parse(block.From), DayTimes.Parse(block.To));
                if (place is null)
                {
                    issues.Add(new ScheduleIssue(at, $"A block is at '{block.PlaceId}', which is no place of the level."));
                }
                else if (block.AffordanceId is { Length: > 0 } spot && !ScheduleBuilder.AffordancesOf(packet, place).Contains(spot))
                {
                    issues.Add(new ScheduleIssue(at, $"A block is at '{spot}', which is not at {place.Id}."));
                }

                if (from < 0 || to <= from)
                {
                    issues.Add(new ScheduleIssue(at, $"A block runs from '{block.From}' to '{block.To}', which is no stretch of one day."));
                }
            }

            foreach (var weekday in Weekdays.All)
            {
                var plan = DayPlan.Resolve(person, weekday);
                foreach (var hole in plan.Where(s => s.Block is null))
                {
                    issues.Add(new ScheduleIssue(at, $"{member.Name} has nothing to do on {weekday} from {DayTimes.Format(hole.From)} to {DayTimes.Format(hole.To)}."));
                }

                // A commitment that is pushed aside by a later block is one the case can no longer count on.
                // A block added for a channel may give way to the case's own commitments: the channel only has to be reachable
                // on some day, and that is checked below.
                foreach (var block in person.Blocks.Where(b => b.Commitment && b.Source != Sources.Channel && DayPlan.On(b, weekday)))
                {
                    var (from, to) = (DayTimes.Parse(block.From), DayTimes.Parse(block.To));
                    if (from >= 0 && to > from && plan.Exists(s => s.From < to && s.To > from && !ReferenceEquals(s.Block, block)))
                    {
                        issues.Add(new ScheduleIssue(at, $"{member.Name}'s commitment on {weekday} from {block.From} to {block.To} ({block.Reason}) is cut short by another block."));
                    }
                }

                if (!plan.Exists(s => s.Block is { Activity: Activities.Sleep } block && block.PlaceId == member.HomePlaceId)
                    && !plan.Exists(s => s.Block is { Commitment: true }))
                {
                    issues.Add(new ScheduleIssue(at, $"{member.Name} does not sleep at home on {weekday}.", IsError: false));
                }
            }

            foreach (var channel in packet.Channels.Where(c => c.SourceCharacterId == member.CharacterId && !string.IsNullOrEmpty(c.PlaceId)))
            {
                if (level.Places.Exists(p => p.Id == channel.PlaceId) && !ScheduleBuilder.Reachable(channel, person))
                {
                    issues.Add(new ScheduleIssue($"channel:{channel.Id}", $"{member.Name} is never awake at {channel.PlaceId} when channel {channel.Id} can be told."));
                }
            }
        }

        return issues;
    }
}
