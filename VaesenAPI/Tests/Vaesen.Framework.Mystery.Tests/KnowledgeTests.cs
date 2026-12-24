using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Tests;

/// <summary>
/// The NPC knowledge system (Docs/NPC-Knowledge-Requirements.md): who can know what, the four disclosure bands, and
/// the context pack an NPC speaks from. The rule under test throughout: what must not be said yet is not in the pack.
/// </summary>
public sealed class KnowledgeTests
{
    private const string Miller = "npc-case-miller";
    private const string WiseWoman = "npc-kajsa-granback";
    private const string Manager = "npc-case-sawmill-manager";

    private static readonly ContentPack Pack = ContentTests.LoadPack();

    private static ContextPack Compile(string characterId, Action<DisclosureState>? change = null, CasePacket? packet = null)
    {
        packet ??= ValidatorTests.SampleCase();
        var state = DisclosureState.AtStart(packet);
        change?.Invoke(state);
        return ContextCompiler.Compile(new CompileRequest { Pack = Pack, Packet = packet, CharacterId = characterId, State = state });
    }

    private static string Band(ContextPack pack, string factId) => pack.Decisions.Single(d => d.FactId == factId).Band;

    [Fact]
    public void Nothing_withheld_is_in_anyones_pack_on_arrival()
    {
        var packet = ValidatorTests.SampleCase();
        foreach (var member in packet.Cast)
        {
            var pack = Compile(member.CharacterId);
            var withheld = pack.Decisions.Where(d => !Bands.Shows(d.Band)).ToList();
            foreach (var decision in withheld)
            {
                Assert.DoesNotContain(packet.FindFact(decision.FactId)!.Statement, pack.Text, StringComparison.Ordinal);
                Assert.All(Disclosure.Held(packet, member, decision.FactId), c => Assert.DoesNotContain(c.Reveal, pack.Text, StringComparison.Ordinal));
                Assert.DoesNotContain(pack.Facts, f => f.FactId == decision.FactId);
            }

            // Prose the case says gives a withheld fact away is not written either.
            var hidden = withheld.Select(d => d.FactId).ToHashSet();
            Assert.All(member.GivesAway!.Where(l => l.FactIds.Exists(hidden.Contains)), l => Assert.DoesNotContain(l.Text, pack.Text, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Prose_that_gives_a_fact_away_comes_back_when_the_fact_is_out()
    {
        const string fear = "that Johan's death is on him";
        const string secret = "He left nothing at the race this year.";

        var onArrival = Compile(Miller);
        var caught = Compile(Miller, s => s.KnownFactIds.Add("f6"));

        Assert.DoesNotContain(fear, onArrival.Text, StringComparison.Ordinal);
        Assert.Contains("the company", onArrival.Dynamic, StringComparison.Ordinal);
        Assert.Contains(fear, caught.Dynamic, StringComparison.Ordinal);
        Assert.Contains(secret, caught.Dynamic, StringComparison.Ordinal);
        // Prose tied to nothing is hers to keep or tell, whatever else she withholds.
        Assert.Contains("She was tried for witchcraft talk in 1838.", Compile(WiseWoman).Dynamic, StringComparison.Ordinal);
    }

    [Fact]
    public void What_someone_is_to_a_person_does_not_tell_what_that_person_keeps_back()
    {
        var packet = ValidatorTests.SampleCase();
        var ties = packet.FindCast(Miller)!.Relationships;
        ties.Find(r => r.CharacterId == "npc-case-miller-wife")!.Nature = "his wife, who saw that he left no offering at the race this season";
        ties.Find(r => r.CharacterId == Manager)!.Nature = "knows he left no offering at the race this season";

        var onArrival = Compile(Miller, packet: packet);
        // Everything out: other facts of the case share words with this one.
        var caught = Compile(Miller, s => s.KnownFactIds.UnionWith(packet.Facts.Select(f => f.Id)), packet);

        Assert.DoesNotContain("left no offering", onArrival.Text, StringComparison.Ordinal);
        Assert.Contains("Signe Holm. What they are to you: his wife. You are fond of Signe.", onArrival.Dynamic, StringComparison.Ordinal);
        Assert.Contains("Hugo Wester. You dislike Hugo.", onArrival.Dynamic, StringComparison.Ordinal);
        Assert.Contains(onArrival.Warnings, w => w.Contains("Signe Holm", StringComparison.Ordinal));
        Assert.Contains("his wife, who saw that he left no offering", caught.Dynamic, StringComparison.Ordinal);
    }

    [Fact]
    public void A_case_that_does_not_say_which_prose_is_safe_gets_none_of_its_secrets_while_anything_is_withheld()
    {
        var packet = ValidatorTests.SampleCase();
        packet.Cast.ForEach(c => c.GivesAway = null);

        foreach (var member in packet.Cast)
        {
            var pack = Compile(member.CharacterId, packet: packet);
            if (pack.Decisions.Exists(d => !Bands.Shows(d.Band)))
            {
                Assert.All(member.Secrets, s => Assert.DoesNotContain(s, pack.Text, StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void Prose_tied_to_a_fact_must_be_the_persons_own()
    {
        var packet = ValidatorTests.SampleCase();
        Assert.DoesNotContain(new Validation.CaseValidator().Validate(packet, ValidatorTests.ContextFor(packet)), i => i.IsError);

        packet.FindCast(Miller)!.GivesAway!.Add(new ProseLink { Text = "He is afraid of the dark.", FactIds = ["f6"] });

        var issues = new Validation.CaseValidator().Validate(packet, ValidatorTests.ContextFor(packet));
        Assert.Contains(issues, i => i.IsError && i.Location == "cast:" + Miller && i.Explanation.Contains("givesAway", StringComparison.Ordinal));
    }

    [Fact]
    public void A_liar_gets_the_story_and_not_the_truth()
    {
        var packet = ValidatorTests.SampleCase();
        var miller = packet.FindCast(Miller)!;

        var pack = Compile(Miller);

        Assert.Equal(Bands.Lie, Band(pack, "f6"));
        Assert.Contains(miller.Lies.Single().Story, pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(packet.FindFact("f6")!.Statement, pack.Text, StringComparison.Ordinal);
        // His own belief says the same thing in other words ("for leaving nothing"), so it is held back too.
        Assert.DoesNotContain(miller.Thinks.Single().Belief, pack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_liar_the_players_have_caught_knows_they_know()
    {
        var packet = ValidatorTests.SampleCase();

        var pack = Compile(Miller, s => s.KnownFactIds.Add("f6"));

        Assert.Equal(Bands.Guarded, Band(pack, "f6"));
        Assert.Contains(packet.FindFact("f6")!.Statement, pack.Text, StringComparison.Ordinal);
        Assert.Contains(packet.FindCast(Miller)!.Lies.Single().Story, pack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_channel_opens_when_its_conditions_hold_and_leaves_the_cached_part_alone()
    {
        // c21: trust>=2 and knowsFact:f6.
        var packet = ValidatorTests.SampleCase();
        var statement = packet.FindFact("f14")!.Statement;

        var stranger = Compile(Miller);
        var trusted = Compile(Miller, s => s.Trust = 3);
        var earned = Compile(Miller, s =>
        {
            s.Trust = 2;
            s.KnownFactIds.Add("f6");
        });

        Assert.Equal(Bands.Sealed, Band(stranger, "f14"));
        Assert.DoesNotContain(statement, stranger.Text, StringComparison.Ordinal);
        Assert.Equal(Bands.Sealed, Band(trusted, "f14"));
        Assert.Equal(Bands.Open, Band(earned, "f14"));
        Assert.Contains(statement, earned.Text, StringComparison.Ordinal);
        Assert.Contains(earned.Facts, f => f.FactId == "f14" && f.ChannelId == "c21");
        Assert.Equal(stranger.Prefix, earned.Prefix);
        // What anyone can see from his door he tells a stranger.
        Assert.Equal(Bands.Open, Band(stranger, "f5"));
    }

    [Fact]
    public void Someone_keeping_a_fact_back_has_something_to_say_of_it_and_not_the_fact()
    {
        var packet = ValidatorTests.SampleCase();
        var aside = packet.FindCast(Miller)!.Deflections!.Single(d => d.About == "f14");

        var stranger = Compile(Miller);
        var earned = Compile(Miller, s =>
        {
            s.Trust = 2;
            s.KnownFactIds.Add("f6");
        });

        Assert.Contains(aside.Topic, stranger.Dynamic, StringComparison.Ordinal);
        Assert.Contains(aside.Says, stranger.Dynamic, StringComparison.Ordinal);
        Assert.DoesNotContain(packet.FindFact("f14")!.Statement, stranger.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(stranger.Warnings, w => w.Contains("is Sealed", StringComparison.Ordinal));
        // Once he may tell it, the way round it is gone.
        Assert.DoesNotContain(aside.Says, earned.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_case_must_give_everyone_something_to_say_of_what_they_keep_back()
    {
        var validator = new Validation.CaseValidator();
        List<CoherenceIssue> Check(Action<CasePacket> change)
        {
            var packet = ValidatorTests.SampleCase();
            change(packet);
            return validator.Validate(packet, ValidatorTests.ContextFor(packet)).Where(i => i.Location == "cast:" + Miller).ToList();
        }

        // Written without one: rejected, naming the fact.
        Assert.Contains(Check(p => p.FindCast(Miller)!.Deflections!.Clear()), i => i.IsError && i.Explanation.Contains("f14", StringComparison.Ordinal));
        // A case from before deflections existed is told, not rejected.
        var old = Check(p => p.Cast.ForEach(c => c.Deflections = null));
        Assert.Contains(old, i => !i.IsError && i.Explanation.Contains("f14", StringComparison.Ordinal));
        Assert.DoesNotContain(old, i => i.IsError);
        // A deflection that tells the fact is no deflection.
        Assert.Contains(Check(p => p.FindCast(Miller)!.Deflections![0].Says = p.FindFact("f14")!.Statement), i => i.IsError && i.Explanation.Contains("tells it", StringComparison.Ordinal));
        // The fact he lies about, the one he tells freely and the ones the hook states need none.
        Assert.All(new[] { "f1", "f5", "f6" }, id => Assert.False(Disclosure.MayBeSealed(ValidatorTests.SampleCase(), ValidatorTests.SampleCase().FindCast(Miller)!, ValidatorTests.SampleCase().FindFact(id)!)));
    }

    [Fact]
    public void What_someone_else_tells_to_anyone_is_no_secret_a_person_can_keep()
    {
        // f5 bears on the answer and the miller tells it with no condition (c5). The maid knows it and holds no channel.
        const string Maid = "npc-case-maid";
        var packet = ValidatorTests.SampleCase();
        var fact = packet.FindFact("f5")!;
        packet.FindCast(Maid)!.Knows.Add(new CastKnowledge { FactId = "f5", Source = $"told:{Miller}", When = "last week" });

        var pack = Compile(Maid, packet: packet);

        Assert.Equal(Bands.Guarded, Band(pack, "f5"));
        Assert.Contains("c5", pack.Decisions.Single(d => d.FactId == "f5").Reason, StringComparison.Ordinal);
        Assert.Contains(fact.Statement, pack.Text, StringComparison.Ordinal);
        Assert.False(Disclosure.MayBeSealed(packet, packet.FindCast(Maid)!, fact));

        // The manager's channel asks only for a fact the hook states, so it is free too. Once both ask for something,
        // it is a secret again, and she needs something to say of it.
        packet.FindChannel("c5")!.Access.Requires = ["roll:manipulation"];
        Assert.Equal(Bands.Guarded, Band(Compile(Maid, packet: packet), "f5"));
        packet.FindChannel("c25")!.Access.Requires = ["knowsFact:f1", "trust>=1"];
        Assert.Equal(Bands.Sealed, Band(Compile(Maid, packet: packet), "f5"));
        Assert.True(Disclosure.MayBeSealed(packet, packet.FindCast(Maid)!, fact));
    }

    private static List<CoherenceIssue> Problems(CasePacket packet) =>
        new Validation.CaseValidator().Validate(packet, ValidatorTests.ContextFor(packet)).Where(i => i.IsError).ToList();

    [Fact]
    public void What_anyone_can_see_is_no_secret()
    {
        // f14 is Sealed for the miller on arrival, behind a channel of his own.
        var packet = ValidatorTests.SampleCase();
        var miller = packet.FindCast(Miller)!;
        var fact = packet.FindFact("f14")!;
        Assert.Equal(Bands.Sealed, Band(Compile(Miller, packet: packet), "f14"));

        fact.Visible = true;

        Assert.Equal(Bands.Guarded, Band(Compile(Miller, packet: packet), "f14"));
        Assert.False(Disclosure.MayBeSealed(packet, miller, fact));
        Assert.False(Disclosure.KeepsBack(packet, miller, fact));

        // And he cannot lie about it: anyone can go and look.
        miller.Lies.Add(new CastLie { About = "f14", Story = "There is nothing there." });
        Assert.Contains(Problems(packet), i => i.Location == "cast:" + Miller && i.Explanation.Contains("lies about f14", StringComparison.Ordinal));
    }

    [Fact]
    public void What_anyone_can_see_can_be_seen_by_going_there()
    {
        List<CoherenceIssue> Check(params CaseChannel[] channels)
        {
            var packet = ValidatorTests.SampleCase();
            packet.FindFact("f14")!.Visible = true;
            packet.Channels.RemoveAll(c => c.FactId == "f14");
            packet.Channels.AddRange(channels);
            return Problems(packet).Where(i => i.Explanation.Contains("f14 is visible", StringComparison.Ordinal)).ToList();
        }

        static CaseChannel Trace(params string[] requires) =>
            new() { Id = "c90", FactId = "f14", Kind = ChannelKinds.Trace, PlaceId = "mill", Reveal = "It is there.", Access = new ChannelAccess { Requires = [.. requires] } };

        Assert.Equal("channels", Assert.Single(Check()).Location);
        // The weir of the fifth case: in the open at the mill pond, and found only by a roll.
        Assert.Equal("channel:c90", Assert.Single(Check(Trace("roll:inspection"))).Location);
        Assert.Empty(Check(Trace()));
        Assert.Empty(Check(Trace("time:evening")));
    }

    [Fact]
    public void A_lie_does_not_admit_what_its_teller_keeps_back()
    {
        // The miller lies about one fact and keeps f14 back.
        List<CoherenceIssue> Check(Action<CasePacket, CastLie> change)
        {
            var packet = ValidatorTests.SampleCase();
            change(packet, packet.FindCast(Miller)!.Lies[0]);
            return Problems(packet).Where(i => i.Location == "cast:" + Miller).ToList();
        }

        Assert.Contains(Check((_, lie) => lie.RestsOn = ["f14"]), i => i.Explanation.Contains("admits f14", StringComparison.Ordinal));
        Assert.Contains(Check((_, lie) => lie.RestsOn = ["f999"]), i => i.Code == IssueCodes.UnknownReference);
        // What the hook states, what he tells anyone, and what anyone can see may be in his story.
        Assert.Empty(Check((_, lie) => lie.RestsOn = ["f1", "f5"]));
        Assert.DoesNotContain(Check((p, lie) =>
        {
            p.FindFact("f14")!.Visible = true;
            lie.RestsOn = ["f14"];
        }), i => i.Explanation.Contains("admits", StringComparison.Ordinal));
    }

    [Fact]
    public void Whoever_brings_the_case_to_the_Society_has_the_hook_to_tell_and_nobody_else_does()
    {
        var packet = ValidatorTests.SampleCase();
        var giver = packet.Cast[0];
        packet.Hook.HookGiverId = giver.CharacterId;
        packet.Hook.Text = "The wheel at Forsby has stopped, and nobody will say why.";

        Assert.Contains(packet.Hook.Text, Compile(giver.CharacterId, packet: packet).Text, StringComparison.Ordinal);
        Assert.Contains("# Why you are here", Compile(giver.CharacterId, packet: packet).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("# Why you are here", Compile(packet.Cast[1].CharacterId, packet: packet).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mistaken_belief_about_what_someone_keeps_back_stays_out_even_when_the_case_forgot_to_tie_it()
    {
        // The sample case has ties, so untied prose is trusted. f14 is Sealed for the miller on arrival.
        var packet = ValidatorTests.SampleCase();
        var miller = packet.FindCast(Miller)!;
        var words = packet.FindFact("f14")!.Statement.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 5).Take(3).ToList();
        var reading = $"He thinks it was only {string.Join(" and ", words)}, and nothing worse.";
        miller.Thinks.Add(new CastBelief { Belief = reading, True = false });
        miller.Thinks.Add(new CastBelief { Belief = "He thinks the rye will be late this year.", True = false });

        var pack = Compile(Miller, packet: packet);

        Assert.Equal(Bands.Sealed, Band(pack, "f14"));
        Assert.DoesNotContain(reading, pack.Text, StringComparison.Ordinal);
        Assert.Contains(pack.Warnings, w => w.Contains("mistaken belief", StringComparison.Ordinal));
        // A mistaken belief about something else is his to hold and to voice.
        Assert.Contains("the rye will be late", pack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Trust_alone_never_opens_a_load_bearing_fact()
    {
        var packet = ValidatorTests.SampleCase();
        packet.FindChannel("c21")!.Access.Requires = ["trust>=2"];
        packet.FindChannel("c20")!.Access.Requires = ["trust>=1"];

        var issues = new Validation.CaseValidator().Validate(packet, ValidatorTests.ContextFor(packet));

        Assert.Contains(issues, i => i.IsError && i.Location == "channel:c21" && i.Explanation.Contains("trust alone", StringComparison.Ordinal));
        // c20 tells a fact the case can be solved without: trust is enough for that.
        Assert.DoesNotContain(issues, i => i.Location == "channel:c20" && i.Explanation.Contains("trust alone", StringComparison.Ordinal));
        Assert.True(Disclosure.TrustAlone(new CaseChannel { Access = new ChannelAccess { Requires = ["trust>=1", "time:night"] } }));
        Assert.False(Disclosure.TrustAlone(new CaseChannel { Access = new ChannelAccess { Requires = ["trust>=1", "roll:manipulation"] } }));
        Assert.False(Disclosure.TrustAlone(new CaseChannel { Access = new ChannelAccess { Requires = ["trust>=0"] } }));
        Assert.False(Disclosure.TrustAlone(new CaseChannel { Access = new ChannelAccess { Requires = ["trust>=1"], Item = "the clerk's key" } }));
    }

    [Fact]
    public void Every_condition_of_a_channel_must_hold()
    {
        // c9: knowsFact:f6 and trust>=1.
        Assert.Equal(Bands.Sealed, Band(Compile(WiseWoman, s => s.Trust = 3), "f7"));
        Assert.Equal(Bands.Sealed, Band(Compile(WiseWoman, s => s.KnownFactIds.Add("f6")), "f7"));
        Assert.Equal(Bands.Open, Band(Compile(WiseWoman, s =>
        {
            s.Trust = 1;
            s.KnownFactIds.Add("f6");
        }), "f7"));
    }

    [Fact]
    public void A_condition_that_cannot_be_read_opens_nothing()
    {
        var state = new DisclosureState { Trust = 3, Tension = 0.5 };

        Assert.False(Disclosure.Met("moon:full", state));
        Assert.False(Disclosure.Met("trust>=many", state));
        Assert.True(Disclosure.Met("trust>=3", state));
        Assert.True(Disclosure.Met("tension>=0.5", state));
        Assert.False(Disclosure.Met("tension>=0.6", state));
        Assert.False(Disclosure.Met("roll:learning", state));
    }

    [Fact]
    public void What_someone_knows_with_no_channel_stays_with_them_if_it_bears_on_the_answer()
    {
        // The manager knows f14 (his own doing) and the case gives no way to it through him.
        var pack = Compile(Manager, s => s.Trust = 3);

        Assert.Equal(Bands.Sealed, Band(pack, "f14"));
        Assert.DoesNotContain(ValidatorTests.SampleCase().FindFact("f14")!.Statement, pack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_lore_keeper_gets_the_lore_a_case_rests_on_only_with_the_facts_it_belongs_to()
    {
        var nack = Pack.FindVaesen("nack")!;
        var offering = nack.DeepLore.Single(l => l.Id == "nack-dl-mill-offering").Text;
        var iron = nack.DeepLore.Single(l => l.Id == "nack-dl-iron").Text;
        var packet = ValidatorTests.SampleCase();
        var inCase = packet.Facts.SelectMany(f => f.LoreIds).ToHashSet();
        var other = nack.DeepLore.First(l => !inCase.Contains(l.Id)).Text;

        var onArrival = Compile(WiseWoman);
        var later = Compile(WiseWoman, s =>
        {
            s.Trust = 1;
            s.KnownFactIds.Add("f6");
        });

        // Her tier gives her the deep lore of water spirits, but not the part this case is built on (KB-097).
        Assert.Equal(2, onArrival.Profile.LoreTier(nack.Family));
        Assert.Contains(other, onArrival.Prefix, StringComparison.Ordinal);
        Assert.DoesNotContain(offering, onArrival.Text, StringComparison.Ordinal);

        // f6 and f7 rest on the offering; once she may speak of both, the lore comes with them. f9 is still closed.
        Assert.Contains(offering, later.Dynamic, StringComparison.Ordinal);
        Assert.DoesNotContain(iron, later.Text, StringComparison.Ordinal);
        Assert.Equal(onArrival.Prefix, later.Prefix);
    }

    [Fact]
    public void Deep_lore_is_for_those_who_keep_it()
    {
        var nack = Pack.FindVaesen("nack")!;
        var inCase = ValidatorTests.SampleCase().Facts.SelectMany(f => f.LoreIds).ToHashSet();
        var deep = nack.DeepLore.First(l => !inCase.Contains(l.Id)).Text;

        var manager = Compile(Manager);

        Assert.Equal(Literacy.Educated, manager.Profile.Literacy);
        Assert.Equal(Stances.Scoffs, manager.Profile.Stance);
        Assert.DoesNotContain(deep, manager.Text, StringComparison.Ordinal);
        // What everyone says of the old ones, he has heard too, for every creature and not only the case's.
        Assert.Contains(nack.CommonKnowledge[0].Text, manager.Prefix, StringComparison.Ordinal);
        Assert.Contains(Pack.FindVaesen("nisse")!.CommonKnowledge[0].Text, manager.Prefix, StringComparison.Ordinal);
    }

    [Fact]
    public void A_visitor_does_not_know_what_everyone_here_knows()
    {
        var level = Pack.FindLevel("level-forsby-october")!;
        var packet = ValidatorTests.SampleCase();
        packet.FindCast(Manager)!.HomePlaceId = null;

        var resident = Compile(Miller, packet: packet);
        var visitor = Compile(Manager, packet: packet);

        Assert.Contains(level.PublicFacts[0], resident.Prefix, StringComparison.Ordinal);
        Assert.DoesNotContain(level.PublicFacts[0], visitor.Text, StringComparison.Ordinal);
        Assert.Null(visitor.Profile.HomeLevelId);
    }

    [Fact]
    public void An_audience_rule_reads_fixed_traits_only()
    {
        var keeper = new EpistemicProfile { HomeLevelId = "level-forsby-october", Stance = Stances.Practises, LoreTiers = { ["water-spirit"] = 2 } };
        var clerk = new EpistemicProfile { Literacy = Literacy.Educated, Stance = Stances.Scoffs, DefaultLoreTier = 0, Occupation = "parish clerk" };

        Assert.True(AudienceRule.For("everyone").Holds(clerk));
        Assert.True(AudienceRule.For("level:level-forsby-october", "loreTier:water-spirit>=2").Holds(keeper));
        Assert.False(AudienceRule.For("level:level-forsby-october").Holds(clerk));
        Assert.False(AudienceRule.For("loreTier:water-spirit>=2").Holds(clerk));
        Assert.True(AudienceRule.For("educated", "occupation:clerk").Holds(clerk));
        Assert.True(AudienceRule.For("stance>=believes").Holds(keeper));
        Assert.False(AudienceRule.For("stance>=believes").Holds(clerk));

        // What changes in play says what is told, never what is known.
        foreach (var condition in new[] { "trust>=1", "knowsFact:f1", "roll:learning", "time:night", "tension>=0.5" })
        {
            var rule = AudienceRule.For("everyone", condition);
            Assert.False(rule.IsValid);
            Assert.False(rule.Holds(keeper));
        }

        Assert.False(AudienceRule.For("nonsense").IsValid);
        Assert.False(AudienceRule.For().IsValid);
        // In the grammar, with no data behind it yet: it parses, and holds for no one.
        var region = AudienceRule.For("region:uppland");
        Assert.True(region.IsValid);
        Assert.Single(region.Unsupported);
        Assert.False(region.Holds(keeper));
    }

    [Fact]
    public void The_pack_says_what_the_case_left_a_character_without()
    {
        // A case from before deflections and the trust rule.
        var packet = ValidatorTests.SampleCase();
        packet.Cast.ForEach(c => c.Deflections = null);
        packet.FindChannel("c21")!.Access.Requires = ["trust>=2"];

        var pack = Compile(Miller, packet: packet);

        Assert.Contains(pack.Warnings, w => w.Contains("f14 is Sealed", StringComparison.Ordinal));
        Assert.Contains(pack.Warnings, w => w.Contains("c21", StringComparison.Ordinal) && w.Contains("trust alone", StringComparison.Ordinal));
        Assert.DoesNotContain(pack.Warnings, w => w.Contains("f6 is Sealed", StringComparison.Ordinal));
    }

    [Fact]
    public void What_a_person_can_be_brought_to_do_follows_the_tension()
    {
        var packet = ValidatorTests.SampleCase();
        var member = packet.Cast.First(c => c.Wants.PermittedActions.Exists(a => a.Desperation == DesperationTiers.High));
        var action = member.Wants.PermittedActions.First(a => a.Desperation == DesperationTiers.High).Description;

        Assert.DoesNotContain(action, Compile(member.CharacterId).Dynamic, StringComparison.Ordinal);
        Assert.Contains(action, Compile(member.CharacterId, s => s.Tension = 0.7).Dynamic, StringComparison.Ordinal);
    }
}
