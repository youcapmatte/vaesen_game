using Microsoft.Extensions.Options;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Behaviour;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Tests;

/// <summary>
/// A Society's run of a case: what is saved between sessions. The rule under test: what happened yesterday is still
/// so today, for this Society and no other.
/// </summary>
public sealed class CaseRunTests : IDisposable
{
    private const string Society = "society-test";
    private const string Miller = "npc-case-miller";
    private const string Ylva = "character-ylva";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "vaesen-run-" + Guid.NewGuid().ToString("N"));
    private readonly CasePacket packet = ValidatorTests.SampleCase();

    private sealed class OneCase(CasePacket packet) : ICasePacketStore
    {
        public Task<ResultBase<StoredCase>> SaveAsync(StoredCase stored, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ResultBase<StoredCase>> GetAsync(string societyId, string mysteryId, CancellationToken cancellationToken = default) =>
            Task.FromResult(mysteryId == packet.MysteryId ? new ResultBase<StoredCase>().Ok(new StoredCase { Packet = packet }) : new ResultBase<StoredCase>().Fail("none", ErrorCodes.NotFound));

        public Task<ResultBase<List<CaseSummary>>> ListAsync(string societyId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class OnePack : IContentStore
    {
        public Task<ResultBase<ContentPack>> GetPackAsync(string settingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResultBase<ContentPack>().Ok(ContentTests.LoadPack()));
    }

    private IOptions<MysteryOptions> Settings => Options.Create(new MysteryOptions { CasePacketPath = Path.Combine(folder, "cases") });

    // A new store, runs and writer each time: nothing is carried in memory from one "session" to the next.
    private CaseRuns Runs() => new(new FileCaseRunStore(Settings));

    private KnowledgeWriter Writer() => new(new OneCase(packet), Runs());

    private BehaviourService Behaviour() => new(new OneCase(packet), new OnePack(), Settings, Runs(), Writer());

    private StandingReport Report(int attitude, params string[] rolls) =>
        new() { SocietyId = Society, MysteryId = packet.MysteryId, InvestigatorId = Ylva, Attitude = attitude, Rolls = [.. rolls] };

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task What_someone_thinks_of_an_investigator_is_there_the_next_session()
    {
        await Behaviour().ClockAsync(Society, packet.MysteryId, null);
        var met = await Writer().RecordStandingAsync(Miller, Report(1, "manipulation"));
        Assert.Equal(1, met.Result!.Attitude);

        // Another session: new objects, the same store.
        var standing = (await Writer().StandingAsync(Miller, Society, packet.MysteryId)).Result!;
        Assert.Equal(1, standing.People[Ylva].Attitude);
        Assert.Equal(["manipulation"], standing.People[Ylva].Rolls);

        // Another Society playing the same case has met nobody.
        Assert.Empty((await Writer().StandingAsync(Miller, "another-society", packet.MysteryId)).Result!.People);
        Assert.Equal(ErrorCodes.NotFound, (await Writer().StandingAsync("npc-nobody", Society, packet.MysteryId)).ErrorCode);
    }

    [Fact]
    public async Task Trust_rises_one_step_an_in_world_day_and_falls_at_once()
    {
        var behaviour = Behaviour();
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { Mode = WorldClock.Paused });
        var writer = Writer();
        await writer.RecordStandingAsync(Miller, Report(0));

        // Two good turns on the same day: one step, not two, and not straight to devoted.
        Assert.Equal(1, (await writer.RecordStandingAsync(Miller, Report(2))).Result!.Attitude);
        Assert.Equal(1, (await writer.RecordStandingAsync(Miller, Report(2))).Result!.Attitude);

        // The next day it can rise again. A skip moves the clock and nothing else: trust is as it was after it.
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipMinutes = 24 * 60 });
        Assert.Equal(1, (await writer.StandingAsync(Miller, Society, packet.MysteryId)).Result!.People[Ylva].Attitude);
        Assert.Equal(2, (await writer.RecordStandingAsync(Miller, Report(2))).Result!.Attitude);

        // An insult undoes it at once, however many steps.
        Assert.Equal(-1, (await writer.RecordStandingAsync(Miller, Report(-1))).Result!.Attitude);
    }

    [Fact]
    public async Task What_someone_remembers_of_a_talk_is_in_their_pack_the_next_session()
    {
        await Behaviour().ClockAsync(Society, packet.MysteryId, null);
        var recorded = await Writer().RecordMemoriesAsync(Miller, new MemoryReport
        {
            SocietyId = Society,
            MysteryId = packet.MysteryId,
            Memories = [new NpcMemory { About = Ylva, Text = "Ylva Falk of the Society asked about the wheel, and you told her the dam is sound." }, new NpcMemory { Text = "  " }],
        });
        Assert.Equal(1, recorded.Result);

        var contexts = new NpcContextService(new OneCase(packet), new OnePack(), new FileWorldStore(Options.Create(new MysteryOptions { WorldPath = Path.Combine(folder, "worlds") })), Settings, Behaviour(), Runs());
        var pack = (await contexts.GetAsync(Miller, new NpcContextRequest { SocietyId = Society, MysteryId = packet.MysteryId })).Result!;
        Assert.Contains("# What you remember of them", pack.Dynamic, StringComparison.Ordinal);
        Assert.Contains("asked about the wheel", pack.Dynamic, StringComparison.Ordinal);
        // What does not change with the state of play stays as it was, so it stays cached.
        Assert.DoesNotContain("asked about the wheel", pack.Prefix, StringComparison.Ordinal);

        // Someone who has met nobody has no such section, and neither has the miller in another Society's run.
        var maid = (await contexts.GetAsync("npc-case-maid", new NpcContextRequest { SocietyId = Society, MysteryId = packet.MysteryId })).Result!;
        Assert.DoesNotContain("What you remember", maid.Dynamic, StringComparison.Ordinal);
        var elsewhere = (await contexts.GetAsync(Miller, new NpcContextRequest { SocietyId = "another-society", MysteryId = packet.MysteryId })).Result!;
        Assert.DoesNotContain("What you remember", elsewhere.Dynamic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_latest_memories_are_kept()
    {
        var writer = Writer();
        for (var i = 0; i < NpcRunState.MemoriesKept + 5; i++)
        {
            await writer.RecordMemoriesAsync(Miller, new MemoryReport { SocietyId = Society, MysteryId = packet.MysteryId, Memories = [new NpcMemory { Text = $"Talk {i}." }] });
        }

        var memories = (await writer.StandingAsync(Miller, Society, packet.MysteryId)).Result!.Memories;
        Assert.Equal(NpcRunState.MemoriesKept, memories.Count);
        Assert.Equal("Talk 5.", memories[0].Text);
    }

    [Fact]
    public async Task Tension_follows_what_the_players_have_uncovered_and_beats_happen_once_when_it_is_their_time()
    {
        var behaviour = Behaviour();
        var beat = packet.Beats.OrderBy(b => b.Threshold).First();
        beat.Requires.Time = "night";
        beat.Requires.Place = packet.Channels.First(c => !string.IsNullOrEmpty(c.PlaceId)).PlaceId;
        beat.EmitsFactIds = ["f14"];
        // Everything the players can uncover weighs enough to pass the first beat and no other.
        foreach (var other in packet.Beats.Where(b => b != beat))
        {
            other.Threshold = 0.99;
        }

        packet.Climax.Threshold = 1.0;
        packet.Tension.Start = 0.1;
        packet.Tension.FactWeights = new Dictionary<string, double> { ["f5"] = beat.Threshold };

        // Time runs, at night, with a player at the place: but the tension is not there yet.
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipTo = "22:00", Mode = WorldClock.Running, Rate = 0 });
        var tick = new BeatTick { PlacesWithPlayers = [beat.Requires.Place!] };
        Assert.Empty((await behaviour.BeatsAsync(Society, packet.MysteryId, tick)).Result!);
        Assert.Equal(0.1, (await behaviour.GetAsync(Society, packet.MysteryId)).Result!.Tension, 3);

        // The miller tells f5: the tension rises past the beat.
        await Writer().RecordRevealAsync(Miller, new RevealReport { SocietyId = Society, MysteryId = packet.MysteryId, FactIds = ["f5"] });
        Assert.True((await behaviour.GetAsync(Society, packet.MysteryId)).Result!.Tension >= beat.Threshold);

        // By day it still waits; at night it happens, in front of the player, and what it shows is in the ledger.
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipTo = "12:00" });
        Assert.Empty((await behaviour.BeatsAsync(Society, packet.MysteryId, tick)).Result!);
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipTo = "22:00" });
        var happened = Assert.Single((await behaviour.BeatsAsync(Society, packet.MysteryId, tick)).Result!);
        Assert.Equal((beat.Id, true, beat.Description), (happened.BeatId, happened.Witnessed, happened.Description));
        Assert.True((await Writer().LedgerAsync(Society, packet.MysteryId)).Knows("f14"));
        Assert.Contains((await behaviour.NotesAsync(Society, packet.MysteryId)).Result!.Notes, n => n.FactId == "f14" && n.From.StartsWith("You saw it happen", StringComparison.Ordinal));

        // Once only, and it is known to every pack from then on.
        Assert.Empty((await Behaviour().BeatsAsync(Society, packet.MysteryId, tick)).Result!);
        Assert.Contains(beat.Id, (await Behaviour().GetAsync(Society, packet.MysteryId)).Result!.FiredBeatIds);
        Assert.Contains(beat.Id, KnowledgeWriter.StateOf(packet, await Runs().GetAsync(Society, packet.MysteryId)).FiredBeatIds);
    }

    [Fact]
    public async Task A_beat_nobody_is_there_for_still_happens_but_shows_nothing()
    {
        var behaviour = Behaviour();
        var beat = packet.Beats.OrderBy(b => b.Threshold).First();
        beat.Requires.Time = null;
        beat.EmitsFactIds = ["f14"];
        packet.Tension.Start = beat.Threshold;
        foreach (var other in packet.Beats.Where(b => b != beat))
        {
            other.Threshold = 0.99;
        }

        packet.Climax.Threshold = 1.0;

        // Paused: nothing happens while time stands still.
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { Mode = WorldClock.Paused });
        Assert.Empty((await behaviour.BeatsAsync(Society, packet.MysteryId, new BeatTick())).Result!);

        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { Mode = WorldClock.Running });
        var happened = Assert.Single((await behaviour.BeatsAsync(Society, packet.MysteryId, new BeatTick())).Result!);
        Assert.False(happened.Witnessed);
        Assert.Equal("", happened.Description);
        Assert.False((await Writer().LedgerAsync(Society, packet.MysteryId)).Knows("f14"));
    }

    [Theory]
    [InlineData(10, 1, 0, 12)]
    [InlineData(10, 2, 0, 9)]
    [InlineData(10, 3, 0, 6)]
    [InlineData(10, 2, 2, 11)]
    [InlineData(10, 1, 9, 15)] // three companions at most
    [InlineData(20, 1, 3, 19)] // a 20 always breaks
    [InlineData(1, 3, 0, 1)] // a 1 always holds
    public void A_fear_check_is_a_d20_against_willpower_harder_with_fear_and_easier_in_company(int willpower, int fear, int companions, int target)
    {
        Assert.Equal(target, FearRules.Target(willpower, fear, companions));
        Assert.True(FearRules.Holds(target, target));
        Assert.False(FearRules.Holds(target + 1, target));
    }

    [Fact]
    public async Task What_frightens_is_rolled_for_once_by_each_who_sees_it_and_only_once_it_has_happened()
    {
        var clue = packet.Channels.First(c => string.IsNullOrEmpty(c.SourceCharacterId) && !string.IsNullOrEmpty(c.PlaceId));
        var beat = packet.Beats.OrderBy(b => b.Threshold).First();
        packet.FearMoments =
        [
            new FearMoment { Id = "sight", Name = "the sight", Value = 2, BeatIds = [beat.Id], ChannelIds = [clue.Id] },
            new FearMoment { Id = "after", Name = "what came after", Value = 2, ChannelIds = [clue.Id], EasedByMomentIds = ["sight"] },
        ];
        const string Other = "character-other";
        var behaviour = Behaviour();
        var die = 0;
        behaviour.FearDie = () => die;
        FearReport Seen(string trigger, params string[] who) => new() { TriggerId = trigger, Characters = who.Select(id => new FearWitness { CharacterId = id, Willpower = 10, Companions = who.Length - 1 }).ToList() };

        // Nothing has happened yet, so nothing is rolled; and what is no Fear moment frightens nobody.
        Assert.Empty((await behaviour.FearAsync(Society, packet.MysteryId, Seen(beat.Id, Ylva))).Result!);
        Assert.Empty((await behaviour.FearAsync(Society, packet.MysteryId, Seen("b-none", Ylva))).Result!);

        // The beat happens. Fear 2 alone: 9 or less holds, so Ylva's 10 breaks her and she runs for eight seconds.
        // The other comes with her at his side (10 or less) and rolls 9: he holds. Ylva does not roll again.
        await Runs().ChangeAsync(Society, packet.MysteryId, run =>
        {
            run.FiredBeats.Add(new FiredBeat { BeatId = beat.Id, Witnessed = true });
            return true;
        });
        die = 10;
        var broke = Assert.Single((await behaviour.FearAsync(Society, packet.MysteryId, Seen(beat.Id, Ylva))).Result!);
        Assert.Equal(("sight", 2, 10, 9, false, 8), (broke.MomentId, broke.Value, broke.Roll, broke.Target, broke.Passed, broke.FleeSeconds));
        Assert.Contains("you run", broke.Text, StringComparison.Ordinal);
        die = 9;
        var both = (await behaviour.FearAsync(Society, packet.MysteryId, Seen(beat.Id, Ylva, Other))).Result!;
        var held = Assert.Single(both);
        Assert.Equal((Other, 10, true, 0), (held.CharacterId, held.Target, held.Passed, held.FleeSeconds));
        Assert.Contains("You hold your nerve", held.Text, StringComparison.Ordinal);

        // The clue shows the same sight (no second roll for it) and something more, eased for those who faced the first.
        await Runs().ChangeAsync(Society, packet.MysteryId, run =>
        {
            run.Ledger.Add(new LedgerEntry { FactId = clue.FactId, ChannelId = clue.Id });
            return true;
        });
        var after = Assert.Single((await behaviour.FearAsync(Society, packet.MysteryId, Seen(clue.Id, Ylva))).Result!);
        Assert.Equal(("after", 1, 12), (after.MomentId, after.Value, after.Target));
        Assert.Empty((await Behaviour().FearAsync(Society, packet.MysteryId, Seen(clue.Id, Ylva))).Result!);
        Assert.Equal(3, (await Runs().GetAsync(Society, packet.MysteryId)).FearChecks.Count);
    }

    [Fact]
    public async Task The_clock_is_the_runs_and_starting_over_forgets_everything()
    {
        var behaviour = Behaviour();
        var first = (await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { Mode = WorldClock.Paused, SkipMinutes = 90 })).Result!;
        await Writer().RecordRevealAsync(Miller, new RevealReport { SocietyId = Society, MysteryId = packet.MysteryId, FactIds = ["f5"] });
        await Writer().RecordStandingAsync(Miller, Report(1));

        // The next session reads the same hour, and reading it writes nothing.
        var again = (await Behaviour().ClockAsync(Society, packet.MysteryId, null)).Result!;
        Assert.Equal(((int)first.Minute, first.Day, WorldClock.Paused), ((int)again.Minute, again.Day, again.Mode));
        var version = (await Runs().GetAsync(Society, packet.MysteryId)).Version;
        await Behaviour().ClockAsync(Society, packet.MysteryId, null);
        Assert.Equal(version, (await Runs().GetAsync(Society, packet.MysteryId)).Version);

        // A clock belongs to a run of a case.
        Assert.Equal(ErrorCodes.Invalid, (await behaviour.ClockAsync(Society, null, null)).ErrorCode);

        Assert.True(await behaviour.RestartAsync(Society, packet.MysteryId));
        var fresh = await Runs().GetAsync(Society, packet.MysteryId);
        Assert.Empty(fresh.Ledger);
        Assert.Empty(fresh.Npcs);
        Assert.Null(fresh.Clock);
        Assert.False(await behaviour.RestartAsync(Society, packet.MysteryId));
    }

    [Fact]
    public async Task Two_writers_of_one_run_do_not_lose_each_others_changes()
    {
        var store = new FileCaseRunStore(Settings);
        var mine = new CaseRun { SocietyId = Society, MysteryId = packet.MysteryId };
        Assert.True((await store.SaveAsync(mine)).Success);
        var theirs = (await store.GetAsync(Society, packet.MysteryId))!;
        theirs.Ledger.Add(new LedgerEntry { FactId = "f5" });
        Assert.True((await store.SaveAsync(theirs)).Success);

        // Mine is from before theirs was saved: it is refused, not written over theirs.
        mine.Ledger.Add(new LedgerEntry { FactId = "f14" });
        Assert.Equal(ErrorCodes.Conflict, (await store.SaveAsync(mine)).ErrorCode);

        // Through CaseRuns the change is made again on what is there, and both are kept.
        await new CaseRuns(store).ChangeAsync(Society, packet.MysteryId, run =>
        {
            run.Ledger.Add(new LedgerEntry { FactId = "f14" });
            return true;
        });
        Assert.Equal(["f5", "f14"], (await store.GetAsync(Society, packet.MysteryId))!.Ledger.Select(e => e.FactId));
    }

    /// <summary>A lever of two deeds in order, seen once one fact is known: by day at the mill, then by night anywhere.</summary>
    private string GiveTheCaseAWayToEnd()
    {
        var needed = packet.Facts.First(f => !Disclosure.OpeningFacts(packet).Contains(f.Id)).Id;
        packet.ResolutionLevers =
        [
            new ResolutionLever
            {
                Id = "r9",
                Description = "The wheel is mended and the miller forgiven.",
                SolveDepth = SolveDepths.Deep,
                RequiresFactIds = [needed],
                DeedOrder = DeedOrders.Listed,
                RequiredDeeds =
                [
                    new LeverDeed { Id = "r9-d1", Description = "Mend the wheel.", Place = "mill", Time = "day", Witnesses = [Miller] },
                    new LeverDeed { Id = "r9-d2", Description = "Speak the words.", Time = "night", PerformedBy = new DeedPerformers { Who = [DeedPerformers.Players] } },
                ],
                Consequences = new LeverConsequences
                {
                    World = ["The mill grinds again."],
                    Attitudes = [new AttitudeChange { CharacterId = Miller, Change = "His wheel turns again.", Delta = 3 }],
                    Fates = [new CharacterFate { CharacterId = Miller, Status = "departed", Reason = "He goes to his sister." }],
                },
            },
        ];
        return needed;
    }

    [Fact]
    public async Task A_case_ends_when_the_deeds_of_one_way_are_done_and_stays_ended_for_that_guild_only()
    {
        var needed = GiveTheCaseAWayToEnd();
        var behaviour = Behaviour();
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipTo = "10:00" });
        await Writer().RecordStandingAsync(Miller, Report(-1));

        // Before the players know what it takes, they are shown no way, and a deed they name is not theirs to do.
        Assert.Empty((await behaviour.EndingAsync(Society, packet.MysteryId)).Result!.Ways);
        var early = (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d1", PlaceId = "mill", CharacterId = Ylva })).Result!;
        Assert.False(early.Done);

        await Runs().ChangeAsync(Society, packet.MysteryId, run =>
        {
            run.Ledger.Add(new LedgerEntry { FactId = needed });
            return true;
        });
        var way = Assert.Single((await behaviour.EndingAsync(Society, packet.MysteryId)).Result!.Ways);
        Assert.Equal([true, false], way.Deeds.Select(d => d.Open));

        // The wrong place, the wrong order and the wrong time are each refused, in words.
        Assert.Equal("This is not the place for it.", (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d1", PlaceId = "inn" })).Result!.Why);
        Assert.Equal("Something else must be done first.", (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d2" })).Result!.Why);

        var first = (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d1", PlaceId = "mill", CharacterId = Ylva })).Result!;
        Assert.True(first.Done);
        Assert.Equal([Miller], first.Bring);
        Assert.Null(first.Outcome);
        Assert.StartsWith("This is not the time for it", (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d2" })).Result!.Why, StringComparison.Ordinal);

        // The last deed ends it: the outcome is told, time stops, and the miller thinks better of them.
        await behaviour.ClockAsync(Society, packet.MysteryId, new ClockChange { SkipTo = "23:00" });
        var last = (await behaviour.DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d2", CharacterId = Ylva })).Result!;
        Assert.True(last.Done);
        Assert.Equal(SolveDepths.Deep, last.Outcome!.SolveDepth);
        Assert.Equal(["The mill grinds again."], last.Outcome.World);
        Assert.Equal("departed", Assert.Single(last.Outcome.Fates).Status);

        // Another session: it is still ended, and nothing more can be done or happens.
        var after = (await Behaviour().EndingAsync(Society, packet.MysteryId)).Result!;
        Assert.True(after.Ended);
        Assert.Equal("The wheel is mended and the miller forgiven.", after.Outcome!.Description);
        var run = await Runs().GetAsync(Society, packet.MysteryId);
        Assert.Equal(WorldClock.Paused, run.Clock!.Mode);
        Assert.Equal(2, run.Npcs[Miller].People[Ylva].Attitude);
        Assert.Equal("The case is closed.", (await Behaviour().DeedAsync(Society, packet.MysteryId, new DeedReport { DeedId = "r9-d1", PlaceId = "mill" })).Result!.Why);
        await Behaviour().ClockAsync(Society, packet.MysteryId, new ClockChange { Mode = WorldClock.Running });
        Assert.Empty((await Behaviour().BeatsAsync(Society, packet.MysteryId, new BeatTick())).Result!);

        // The people of the case know it is over, and what it was to them; in another guild's run they do not.
        var contexts = new NpcContextService(new OneCase(packet), new OnePack(), new FileWorldStore(Options.Create(new MysteryOptions { WorldPath = Path.Combine(folder, "worlds") })), Settings, Behaviour(), Runs());
        var told = (await contexts.GetAsync(Miller, new NpcContextRequest { SocietyId = Society, MysteryId = packet.MysteryId })).Result!;
        Assert.Contains("# How it ended", told.Dynamic, StringComparison.Ordinal);
        Assert.Contains("The mill grinds again.", told.Dynamic, StringComparison.Ordinal);
        Assert.Contains("You think better of the Society for it.", told.Dynamic, StringComparison.Ordinal);
        Assert.DoesNotContain("How it ended", told.Prefix, StringComparison.Ordinal);
        var untold = (await contexts.GetAsync(Miller, new NpcContextRequest { SocietyId = "guild-other", MysteryId = packet.MysteryId })).Result!;
        Assert.DoesNotContain("How it ended", untold.Dynamic, StringComparison.Ordinal);

        // Another guild playing the same mystery meets it from the start.
        var other = (await Behaviour().EndingAsync("guild-other", packet.MysteryId)).Result!;
        Assert.False(other.Ended);
        Assert.Empty(other.Ways);
    }
}
