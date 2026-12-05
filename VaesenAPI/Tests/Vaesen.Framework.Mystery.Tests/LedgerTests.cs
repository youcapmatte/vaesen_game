using Microsoft.Extensions.Options;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Services;

namespace Vaesen.Framework.Mystery.Tests;

/// <summary>
/// The discovered-facts ledger and the first part of the knowledge writer (KB-140, KB-146): what a cast member told
/// is recorded only if it was theirs to tell, and what the players have learned opens what waits on it.
/// </summary>
public sealed class LedgerTests : IDisposable
{
    private const string Miller = "npc-case-miller";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "vaesen-ledger-" + Guid.NewGuid().ToString("N"));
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

    private CaseRuns Runs() => new(new FileCaseRunStore(Options.Create(new MysteryOptions { CasePacketPath = Path.Combine(folder, "cases") })));

    private KnowledgeWriter Writer() => new(new OneCase(packet), Runs());

    private RevealReport Report(int trust, params string[] factIds) => new() { SocietyId = "society-test", MysteryId = packet.MysteryId, Trust = trust, FactIds = [.. factIds] };

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task What_someone_told_that_was_theirs_to_tell_is_recorded_once()
    {
        var writer = Writer();

        // f5 is the miller's to tell from the start (c5 asks for nothing).
        var first = await writer.RecordRevealAsync(Miller, Report(0, "f5"));
        var again = await writer.RecordRevealAsync(Miller, Report(0, "f5"));

        Assert.Equal(["f5"], first.Result!.Recorded);
        Assert.Equal(["f5"], again.Result!.Known);
        Assert.Empty(again.Result.Recorded);
        var entry = Assert.Single((await writer.LedgerAsync("society-test", packet.MysteryId)).Entries);
        Assert.Equal(("f5", Miller, "c5"), (entry.FactId, entry.SourceCharacterId, entry.ChannelId));
        // A new writer reads the same ledger from disk.
        Assert.True((await Writer().LedgerAsync("society-test", packet.MysteryId)).Knows("f5"));
    }

    [Fact]
    public async Task What_was_not_theirs_to_tell_is_refused_and_not_recorded()
    {
        var writer = Writer();

        // f14 is Sealed for the miller on arrival, f6 is what he lies about, f99 is no fact, and the maid knows no f14.
        var outcome = await writer.RecordRevealAsync(Miller, Report(0, "f14", "f6", "f99"));
        var stranger = await writer.RecordRevealAsync("npc-case-maid", Report(0, "f14"));

        Assert.Equal(["f14", "f6", "f99"], outcome.Result!.Rejected);
        Assert.Equal(["f14"], stranger.Result!.Rejected);
        Assert.Empty((await writer.LedgerAsync("society-test", packet.MysteryId)).Entries);
        Assert.Equal(ErrorCodes.NotFound, (await writer.RecordRevealAsync("npc-nobody", Report(0, "f5"))).ErrorCode);
        Assert.Equal(ErrorCodes.NotFound, (await writer.RecordRevealAsync(Miller, new RevealReport { SocietyId = "society-test", MysteryId = "gone", FactIds = ["f5"] })).ErrorCode);
    }

    [Fact]
    public async Task A_clue_no_person_tells_is_found_when_its_conditions_hold_and_not_before()
    {
        var writer = Writer();
        // c2: a trace told by nobody, to be seen only at night. c3: found with a roll of inspection.
        FoundReport At(string channel, string[]? times = null, string[]? rolls = null) =>
            new() { SocietyId = "society-test", MysteryId = packet.MysteryId, ChannelId = channel, Times = [.. times ?? []], Rolls = [.. rolls ?? []] };

        var byDay = await writer.RecordFoundAsync(At("c2", times: ["day"]));
        Assert.False(byDay.Result!.Found);
        Assert.Null(byDay.Result.Reveal);
        Assert.Equal(["time:night"], byDay.Result.Unmet);

        var byNight = await writer.RecordFoundAsync(At("c2", times: ["night"]));
        Assert.True(byNight.Result!.Found);
        Assert.Equal(packet.FindChannel("c2")!.Reveal, byNight.Result.Reveal);
        Assert.True(byNight.Result.Recorded);
        var entry = Assert.Single((await writer.LedgerAsync("society-test", packet.MysteryId)).Entries);
        Assert.Equal(("f4", "", "c2"), (entry.FactId, entry.SourceCharacterId, entry.ChannelId));

        // Found again: seen again, recorded once.
        var again = await writer.RecordFoundAsync(At("c2", times: ["night"]));
        Assert.True(again.Result!.Found);
        Assert.False(again.Result.Recorded);

        // A roll the server has not passed finds nothing; passed, it does.
        Assert.False((await writer.RecordFoundAsync(At("c3"))).Result!.Found);
        Assert.True((await writer.RecordFoundAsync(At("c3", rolls: ["inspection"]))).Result!.Found);

        // What a person tells is told, not found.
        Assert.Equal(ErrorCodes.NotFound, (await writer.RecordFoundAsync(At("c5"))).ErrorCode);
    }

    [Fact]
    public async Task The_players_notes_hold_what_the_hook_told_and_what_they_saw_and_nothing_more()
    {
        var writer = Writer();
        var behaviour = new Behaviour.BehaviourService(new OneCase(packet), new OnePack(), Options.Create(new MysteryOptions()), Runs(), writer);
        await writer.RecordFoundAsync(new FoundReport { SocietyId = "society-test", MysteryId = packet.MysteryId, ChannelId = "c2", Times = ["night"] });

        var notes = (await behaviour.NotesAsync("society-test", packet.MysteryId)).Result!;

        // Headed by the place, never by the case's title.
        Assert.DoesNotContain(packet.Title, notes.Title, StringComparison.Ordinal);
        // What the hook told, then the clue: as it was seen, not as the gamemaster's fact puts it.
        Assert.All(Disclosure.OpeningFacts(packet), id => Assert.Contains(notes.Notes, n => n.FactId == id));
        var found = Assert.Single(notes.Notes, n => n.FactId == "f4");
        Assert.Equal(packet.FindChannel("c2")!.Reveal, found.Text);
        Assert.StartsWith("Found at ", found.From, StringComparison.Ordinal);
        // Nothing the players have not been given.
        Assert.Equal(Disclosure.OpeningFacts(packet).Count + 1, notes.Notes.Count);
    }

    [Fact]
    public async Task What_the_players_have_learned_opens_what_waits_on_it()
    {
        var writer = Writer();
        // c21 lets the miller tell f14 at trust 2 once the players know f6. Before that it is not his to tell.
        Assert.Equal(["f14"], (await writer.RecordRevealAsync(Miller, Report(2, "f14"))).Result!.Rejected);

        // The players learn f6 from someone it is open for: the maid tells it in the sample case... or anyone who may.
        var teller = packet.Cast.First(m => m.CharacterId != Miller && m.Knows.Exists(k => k.FactId == "f6")
            && Bands.Shows(Disclosure.Decide(packet, m, m.Knows.Find(k => k.FactId == "f6")!, new DisclosureState { Trust = 3, KnownFactIds = Disclosure.OpeningFacts(packet), Rolls = ["manipulation", "investigation", "empathy"] }).Band));
        var told = await writer.RecordRevealAsync(teller.CharacterId, new RevealReport { SocietyId = "society-test", MysteryId = packet.MysteryId, Trust = 3, Rolls = ["manipulation", "investigation", "empathy"], FactIds = ["f6"] });
        Assert.Equal(["f6"], told.Result!.Recorded);

        // Now it is: the ledger is part of the state of play.
        Assert.Equal(["f14"], (await writer.RecordRevealAsync(Miller, Report(2, "f14"))).Result!.Recorded);
    }
}
