using Vaesen.Framework.Mystery.Behaviour;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Tests;

/// <summary>
/// NPC behaviour (Docs/NPC-Behaviour-Requirements.md): the week of everyone in a case, what the case commits them to,
/// and the world's clock. The rule under test throughout: the case is law, and nobody is ever without something to do.
/// </summary>
public sealed class BehaviourTests
{
    private static readonly ContentPack Pack = ContentTests.LoadPack();

    private static (CasePacket Packet, LevelDefinition Level) Sample()
    {
        var packet = ValidatorTests.SampleCase();
        return (packet, Pack.FindLevel(packet.Level.LevelId)!);
    }

    [Fact]
    public void Everyone_on_the_level_has_a_week_with_no_hole_in_it()
    {
        var (packet, level) = Sample();
        packet.Schedules = ScheduleBuilder.Build(packet, level);

        Assert.NotEmpty(packet.Schedules.People);
        Assert.DoesNotContain(ScheduleValidator.Check(packet, level), i => i.IsError);
        foreach (var person in packet.Schedules.People)
        {
            foreach (var weekday in Weekdays.All)
            {
                var plan = DayPlan.Resolve(person, weekday);
                Assert.Equal(0, plan[0].From);
                Assert.Equal(DayTimes.Day, plan[^1].To);
                Assert.All(plan, stretch => Assert.NotNull(stretch.Block));
                // Never idle: at every five minutes of the week there is somewhere to be.
                for (var minute = 0; minute < DayTimes.Day; minute += DayPlan.Grain)
                {
                    Assert.NotNull(DayPlan.At(person, weekday, minute));
                }
            }
        }
    }

    [Fact]
    public void Every_channel_has_its_source_awake_at_its_place_when_it_can_be_told()
    {
        var (packet, level) = Sample();
        packet.Schedules = ScheduleBuilder.Build(packet, level);

        foreach (var channel in packet.Channels.Where(c => c.SourceCharacterId is not null && level.Places.Exists(p => p.Id == c.PlaceId)))
        {
            if (packet.Schedules.Find(channel.SourceCharacterId) is { } person)
            {
                Assert.True(ScheduleBuilder.Reachable(channel, person), $"{channel.Id} cannot be told");
            }
        }
    }

    [Fact]
    public void A_channel_told_only_at_night_puts_its_source_there_at_night()
    {
        var (packet, level) = Sample();
        var channel = packet.Channels.First(c => c.SourceCharacterId is not null && level.Places.Exists(p => p.Id == c.PlaceId));
        // Somewhere that is not their home, and only at night: no round would have them there.
        var member = packet.FindCast(channel.SourceCharacterId)!;
        channel.PlaceId = level.Places.First(p => p.Id != member.HomePlaceId && p.TemplateId != Rounds.Workplace(member.Identity.Occupation)).Id;
        channel.AffordanceId = null;
        channel.Access.Requires = ["time:night"];

        packet.Schedules = ScheduleBuilder.Build(packet, level);
        var person = packet.Schedules.Find(member.CharacterId)!;

        var added = Assert.Single(person.Blocks, b => b.Source == Sources.Channel && b.PlaceId == channel.PlaceId);
        Assert.True(added.Commitment);
        Assert.True(DayTimes.Holds("night", Weekdays.Monday, DayTimes.Parse(added.From)));
        Assert.True(ScheduleBuilder.Reachable(channel, person));
        Assert.DoesNotContain(ScheduleValidator.Check(packet, level), i => i.IsError);
    }

    [Fact]
    public void What_the_case_commits_someone_to_holds_over_their_everyday_round()
    {
        var (packet, level) = Sample();
        var member = packet.Cast.First(m => level.Places.Exists(p => p.Id == m.HomePlaceId));
        var elsewhere = level.Places.First(p => p.Id != member.HomePlaceId);
        var draft = new CaseSchedules
        {
            ArrivalWeekday = Weekdays.Wednesday,
            ArrivalTime = "15:00",
            People =
            [
                new CastSchedule
                {
                    CharacterId = member.CharacterId,
                    Blocks =
                    [
                        // Over midnight, as a model writes it: it becomes two blocks.
                        new ScheduleBlock { Days = ["Thursday"], From = "22:00", To = "01:00", Activity = Activities.Errand, PlaceId = elsewhere.Id, Commitment = true, Reason = "the walk" },
                        // A place that is not on the level, and a spot that is not at the place: dropped, and mended.
                        new ScheduleBlock { From = "10:00", To = "11:00", PlaceId = "the-moon" },
                        new ScheduleBlock { From = "14:00", To = "15:00", PlaceId = elsewhere.Id, AffordanceId = "no-such-spot" },
                    ],
                },
            ],
        };

        packet.Schedules = ScheduleBuilder.Build(packet, level, draft);
        var person = packet.Schedules.Find(member.CharacterId)!;

        Assert.Equal((Weekdays.Wednesday, "15:00"), (packet.Schedules.ArrivalWeekday, packet.Schedules.ArrivalTime));
        Assert.Equal(elsewhere.Id, DayPlan.At(person, Weekdays.Thursday, 23 * 60)!.PlaceId);
        Assert.True(DayPlan.At(person, Weekdays.Thursday, 23 * 60)!.Commitment);
        Assert.Equal(elsewhere.Id, DayPlan.At(person, Weekdays.Thursday, 30)!.PlaceId);
        // On another night they are asleep at home.
        Assert.Equal((Activities.Sleep, member.HomePlaceId), (DayPlan.At(person, Weekdays.Monday, 23 * 60)!.Activity, DayPlan.At(person, Weekdays.Monday, 23 * 60)!.PlaceId));
        Assert.DoesNotContain(person.Blocks, b => b.PlaceId == "the-moon");
        Assert.Null(person.Blocks.Single(b => b.From == "14:00" && b.Source == Sources.Own).AffordanceId);
        Assert.DoesNotContain(ScheduleValidator.Check(packet, level), i => i.IsError);
    }

    private sealed class OneDraft(CaseSchedules draft) : Ai.IMysteryModel
    {
        public Task<Vaesen.Framework.Core.Models.ResultBase<Ai.ModelReply<T>>> GenerateAsync<T>(Ai.ModelRequest request, CancellationToken cancellationToken = default) where T : class =>
            Task.FromResult(new Vaesen.Framework.Core.Models.ResultBase<Ai.ModelReply<T>>().Ok(new Ai.ModelReply<T> { Value = (T)(object)draft }));
    }

    [Fact]
    public async Task What_a_model_drafts_is_the_peoples_own_whatever_it_calls_the_source()
    {
        var (packet, level) = Sample();
        var member = packet.Cast.First(m => level.Places.Exists(p => p.Id == m.HomePlaceId));
        var elsewhere = level.Places.First(p => p.Id != member.HomePlaceId);
        // A model that fills in the source field itself, with a word of its own.
        var draft = new CaseSchedules
        {
            People = [new CastSchedule { CharacterId = member.CharacterId, Blocks = [new ScheduleBlock { From = "15:00", To = "16:00", PlaceId = elsewhere.Id, Commitment = true, Reason = "the meeting", Source = "routine" }] }],
        };
        var drafter = new ScheduleDrafter(new OneDraft(draft), Microsoft.Extensions.Options.Options.Create(new MysteryOptions()));

        var result = await drafter.DraftAsync(packet, level);

        Assert.True(result.Success, result.ErrorMessage);
        var kept = Assert.Single(result.Result!.Schedules.Find(member.CharacterId)!.Blocks, b => b.Reason == "the meeting");
        Assert.Equal((Sources.Own, true, elsewhere.Id), (kept.Source, kept.Commitment, kept.PlaceId));
    }

    [Fact]
    public void The_same_case_gives_the_same_week_and_building_twice_changes_nothing()
    {
        var (packet, level) = Sample();
        var first = ScheduleBuilder.Build(packet, level);
        var second = ScheduleBuilder.Build(ValidatorTests.SampleCase(), level);
        var again = ScheduleBuilder.Build(packet, level, first);

        static string Text(CaseSchedules s) => Newtonsoft.Json.JsonConvert.SerializeObject(s);
        Assert.Equal(Text(first), Text(second));
        Assert.Equal(Text(first), Text(again));
    }

    [Fact]
    public void A_schedule_that_breaks_the_case_is_reported()
    {
        var (packet, level) = Sample();
        packet.Schedules = ScheduleBuilder.Build(packet, level);
        var person = packet.Schedules.People[0];
        var name = packet.FindCast(person.CharacterId)!.Name;

        // A commitment, and then something laid over it.
        person.Blocks.Add(new ScheduleBlock { From = "09:00", To = "11:00", PlaceId = person.Blocks[0].PlaceId, Commitment = true, Reason = "the alibi" });
        person.Blocks.Add(new ScheduleBlock { From = "10:00", To = "10:30", PlaceId = person.Blocks[0].PlaceId });
        Assert.Contains(ScheduleValidator.Check(packet, level), i => i.IsError && i.Explanation.Contains("the alibi", StringComparison.Ordinal));

        // A hole in the day.
        person.Blocks.RemoveAll(b => b.From == "00:00");
        Assert.Contains(ScheduleValidator.Check(packet, level), i => i.IsError && i.Explanation.Contains($"{name} has nothing to do", StringComparison.Ordinal));

        // A place that is not there.
        person.Blocks.Add(new ScheduleBlock { From = "00:00", To = "05:00", PlaceId = "the-moon" });
        Assert.Contains(ScheduleValidator.Check(packet, level), i => i.IsError && i.Explanation.Contains("the-moon", StringComparison.Ordinal));
    }

    [Fact]
    public void The_clock_runs_pauses_and_skips_and_never_depends_on_a_fixed_rate()
    {
        var start = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
        var clock = new WorldClock { Weekday = Weekdays.Wednesday, Minute = 15 * 60, Rate = 2, AsOfUtc = start };

        // Ten real minutes at two in-world minutes a second: twenty hours on, into Thursday.
        var later = BehaviourService.Advance(clock, start.AddMinutes(10));
        Assert.Equal((1, Weekdays.Thursday, 11 * 60), (later.Day, later.Weekday, (int)later.Minute));

        // Paused: time stands still however long the players take.
        var paused = BehaviourService.Apply(later, new ClockChange { Mode = WorldClock.Paused }, start.AddMinutes(10));
        Assert.Equal((int)later.Minute, (int)BehaviourService.Advance(paused, start.AddHours(5)).Minute);

        // A skip to the next 08:00 is the next morning, counts as a skip, and can be made while paused.
        var skipped = BehaviourService.Apply(paused, new ClockChange { SkipTo = "08:00" }, start.AddHours(5));
        Assert.Equal((2, Weekdays.Friday, 8 * 60, 1), (skipped.Day, skipped.Weekday, (int)skipped.Minute, skipped.Skips));

        // The rate can change in play; what has passed stays passed.
        var faster = BehaviourService.Apply(skipped, new ClockChange { Mode = WorldClock.Running, Rate = 10 }, start.AddHours(5));
        Assert.Equal(9 * 60, (int)BehaviourService.Advance(faster, start.AddHours(5).AddSeconds(6)).Minute);
    }

    [Fact]
    public void The_words_a_case_uses_for_times_hold_at_the_hours_they_mean()
    {
        Assert.True(DayTimes.Holds("night", Weekdays.Thursday, 23 * 60));
        Assert.True(DayTimes.Holds("night", Weekdays.Friday, 2 * 60));
        Assert.False(DayTimes.Holds("night", Weekdays.Friday, 12 * 60));
        Assert.True(DayTimes.Holds("sunday", Weekdays.Sunday, 10 * 60));
        Assert.False(DayTimes.Holds("weekday", Weekdays.Sunday, 10 * 60));
        Assert.False(DayTimes.Holds("no such word", Weekdays.Monday, 0));
        Assert.Contains("evening", DayTimes.Now(Weekdays.Monday, 19 * 60));
        Assert.Equal(-1, DayTimes.Parse("25:00"));
        Assert.Equal(DayTimes.Day, DayTimes.Parse("24:00"));
    }
}
