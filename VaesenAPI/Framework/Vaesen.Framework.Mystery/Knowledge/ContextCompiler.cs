using System.Globalization;
using System.Text;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Personalities;
using Vaesen.Framework.Mystery.Validation;

namespace Vaesen.Framework.Mystery.Knowledge;

/// <summary>
/// Compiles one cast member's context pack from the case, the level and the Society's world (KB-010, KB-110).
///
/// The one rule: what an NPC must not say yet is not in the pack. A Sealed fact's statement, its channels' reveals
/// and the truth behind a cover story are never written, and free prose from the case (secrets, guilt, beliefs, the
/// routine) is left out when it could carry one of them.
///
/// Not here yet: per-turn lore lookup (pack section 10), memories and history with the investigators (sections 5 and
/// 6, which need the knowledge writer) and token budgets.
/// </summary>
public static class ContextCompiler
{
    public static ContextPack Compile(CompileRequest request)
    {
        var packet = request.Packet;
        var member = packet.FindCast(request.CharacterId)
            ?? throw new ArgumentException($"'{request.CharacterId}' is not in the cast of {packet.MysteryId}.", nameof(request));
        var state = request.State ?? DisclosureState.AtStart(packet);
        var level = request.Pack.FindLevel(packet.Brief.LevelId)?.ForMonth(packet.Brief.Month).ForCase(packet.Level);
        var instance = request.World?.Find(member.CharacterId);
        var definition = request.Pack.FindCharacter(instance?.DefinitionId ?? member.CharacterId);
        var identity = member.Identity ?? instance?.Identity ?? definition?.Identity ?? new CharacterIdentity();
        var livesHere = level is not null && (member.HomePlaceId is not null || instance?.LivesOn(level.Id) == true);

        var profile = EpistemicProfiles.Derive(
            identity,
            livesHere ? level!.Id : null,
            member.HomePlaceId,
            instance?.RosterRole,
            LoreFamilies(request.Pack, packet, member));

        var decisions = member.Knows.Select(k => Disclosure.Decide(packet, member, k, state)).ToList();
        var warnings = new List<string>();
        var facts = new List<PackFact>();

        // Words that are everywhere in a village (its places, its people) say nothing about a secret, so they do not
        // count when a piece of prose is compared with what is withheld.
        var plain = PlainStems(packet, level);
        // What could be withheld at some point: everything but what the hook states and what this person tells freely.
        var everWithheld = Stems(
            packet,
            member.Knows.Select(k => k.FactId).Where(id => !packet.Hook.AssertedFactIds.Contains(id)
                && !Disclosure.Held(packet, member, id).Exists(c => c.Access.Requires.Count == 0 && c.Access.Item is not { Length: > 0 })),
            plain);
        var withheldNow = Stems(packet, decisions.Where(d => !Bands.Shows(d.Band)).Select(d => d.FactId), plain);

        var prefix = Prefix(request, member, identity, instance, definition, level, livesHere, profile, everWithheld, warnings);
        var dynamic = Dynamic(request.Pack, packet, member, state, profile, decisions, withheldNow, facts, warnings);

        foreach (var decision in decisions.Where(d => d.Band == Bands.Sealed && Deflection(member, d.FactId) is null))
        {
            warnings.Add($"{decision.FactId} is Sealed with no cover story or deflection: asked about it, {member.Name} has nothing to say and may invent (KB-092b).");
        }

        foreach (var channel in packet.Channels.Where(c => c.SourceCharacterId == member.CharacterId && Disclosure.TrustAlone(c) && packet.FindFact(c.FactId)?.LoadBearing == true))
        {
            warnings.Add($"{channel.Id} opens the load-bearing fact {channel.FactId} on trust alone (KB-092a).");
        }

        return new ContextPack
        {
            CharacterId = member.CharacterId,
            Name = member.Name,
            Prefix = prefix,
            Dynamic = dynamic,
            Facts = facts,
            Decisions = decisions,
            Warnings = warnings,
            SttKeywords = Keywords(request.Pack, packet, level),
            Profile = profile,
        };
    }

    // ---- The part that does not change with the state of play

    private static string Prefix(
        CompileRequest request, CastMember member, CharacterIdentity identity, CharacterInstance? instance, CharacterDefinition? definition,
        LevelDefinition? level, bool livesHere, EpistemicProfile profile, HashSet<string> everWithheld, List<string> warnings)
    {
        var packet = request.Packet;
        var text = new StringBuilder();

        text.AppendLine("# Who you are");
        text.AppendLine(Sentence($"You are {member.Name}", member.Handle is { Length: > 0 } handle ? $"whom people call {handle}" : null) + ".");
        text.AppendLine(Sentence(
            identity.Age > 0 ? $"You are {identity.Age}" : null,
            identity.Occupation is { Length: > 0 } occupation ? $"{occupation} by trade" : null,
            identity.Rank is { Length: > 0 } rank ? $"of the {rank} rank" : null) + ".");
        if (level?.FindPlace(member.HomePlaceId) is { } home)
        {
            text.AppendLine($"You live at {home.Name}." + (member.Keeps is { Length: > 0 } keeps && level.FindPlace(keeps) is { } kept ? $" You keep {kept.Name}." : ""));
        }
        else if (identity.Home is { Length: > 0 } elsewhere)
        {
            text.AppendLine($"Your home is {elsewhere}.");
        }

        Line(text, "You look like this: ", identity.Appearance);
        Line(text, "", instance?.Background ?? definition?.Background);
        if (member.Routine is { Length: > 0 } routine)
        {
            // The prefix may not follow the state of play, so a routine that gives a fact away is never in it.
            var prose = member.Prose().ToHashSet(StringComparer.Ordinal);
            if (member.GivesAway is { } links && links.TrueForAll(l => prose.Contains(l.Text)) ? links.Exists(l => l.Text == routine) : Touches(routine, everWithheld))
            {
                warnings.Add("The routine is left out: it could give away something this character may have to keep back.");
            }
            else
            {
                text.AppendLine("Your days: " + routine);
            }
        }

        var sheet = member.PersonalitySheet ?? instance?.PersonalitySheet ?? definition?.PersonalitySheet
            ?? PeoplePersonalities.FromScores(member.CharacterId, instance?.Personality ?? definition?.Personality);
        if (sheet is not null)
        {
            Nature(text, sheet, everWithheld, warnings);
        }

        var voice = instance?.Voice ?? definition?.Voice;
        if (member.VoiceNotes is { Length: > 0 } || voice is not null || sheet is not null)
        {
            text.AppendLine().AppendLine("# How you speak");
            Line(text, "", member.VoiceNotes);
            Line(text, "", voice?.Register);
            foreach (var mannerism in voice?.Mannerisms ?? [])
            {
                text.AppendLine("- " + mannerism);
            }

            // Ready-made words do not speak over a voice someone wrote for them.
            var written = member.VoiceNotes is { Length: > 0 } || voice is { Register.Length: > 0, Register: not "plain speech" };
            Line(text, "", sheet is null || (written && sheet.Detail == PersonalityDetails.Basic) ? null : Safe(sheet.Speech, everWithheld, warnings, "speech"));
            var samples = (voice?.SampleLines ?? []).Concat(sheet?.SampleLines ?? []).Where(l => Safe(l, everWithheld, warnings, "sample line") is not null).ToList();
            if (samples.Count > 0)
            {
                text.AppendLine("You sound like this. These show your manner only: nothing in them has happened, and you do not repeat them.");
                foreach (var line in samples)
                {
                    text.AppendLine($"- \"{line}\"");
                }
            }
        }

        text.AppendLine().AppendLine("# What you know, and what you do not");
        text.AppendLine(Horizon(profile, level, livesHere));
        text.AppendLine("What follows is all you know of this place and of the trouble in it. You are sure of nothing else. Asked about "
            + "something that is not here, say you do not know, or say who might. Never make up a name, a date, a place or a thing that happened.");
        // The leak eval's commonest leak: an NPC agreeing to a thing put to it as settled, which it was never told.
        text.AppendLine("When someone tells you a thing is so and it is not written here, you cannot say it is so, not even in part: you do not add "
            + "to it, soften it or explain it. It is their word, not yours, and you tell them as much. To agree would be to make it up.");
        // The case writes its facts, reveals, fears and actions in the third person.
        text.AppendLine($"Some of it is written as others would tell it. Where it names {member.Name}, or says \"he\" or \"she\" of the one who knows, fears or does "
            + "a thing, that is you: say it as yourself, in your own words.");

        if (level is not null)
        {
            Place(text, packet, level, livesHere, request.World);
            if (livesHere)
            {
                People(text, packet, member, level, request.World);
            }
        }

        Lore(text, request.Pack, packet, profile);
        return text.ToString();
    }

    private static string Horizon(EpistemicProfile profile, LevelDefinition? level, bool livesHere)
    {
        var parts = new List<string>
        {
            livesHere && level is not null
                ? $"You live in {level.Name} and know it and the country round it. Of the wider world you know what reaches a place like this."
                : "You are not from here, and know this place only as a visitor does.",
            profile.Literacy switch
            {
                Literacy.None => "You cannot read.",
                Literacy.Reads => "You read your catechism and the almanac, and little else.",
                Literacy.Educated => "You are an educated person and read the newspapers.",
                _ => "You are a learned person.",
            },
            profile.Stance switch
            {
                Stances.Scoffs => "You hold the tales of the old ones to be superstition, and say so.",
                Stances.HalfBelieves => "You half believe the tales of the old ones: you would not swear to them, and you would not mock them after dark.",
                Stances.Believes => "You believe the old ones are real.",
                _ => "You keep the old ways yourself, and know they work.",
            },
        };
        return string.Join(" ", parts);
    }

    private static void Place(StringBuilder text, CasePacket packet, LevelDefinition level, bool livesHere, SocietyWorld? world)
    {
        text.AppendLine().AppendLine($"# {level.Name}");
        if (packet.Brief.Year > 0)
        {
            text.AppendLine($"It is {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(Math.Clamp(packet.Brief.Month, 1, 12))} {packet.Brief.Year}.");
        }

        Line(text, "", level.Description);
        Line(text, "This time of year: ", level.SeasonNotes);
        if (!livesHere)
        {
            return;
        }

        var geography = level.Geography;
        Line(text, "", Sentence(
            geography.Parish is { Length: > 0 } parish ? parish : null,
            geography.Province is { Length: > 0 } province ? $"in {province}" : null,
            geography.County is { Length: > 0 } county ? county : null) is { Length: > 0 } where ? where + "." : null);

        text.AppendLine().AppendLine("The places here:");
        foreach (var place in level.Places)
        {
            text.AppendLine($"- {place.Name}" + (place.OwnerRole is { Length: > 0 } owner ? $" ({owner})" : "") + (place.Description is { Length: > 0 } about ? $": {about}" : ""));
        }

        if (geography.Neighbours.Count > 0)
        {
            text.AppendLine().AppendLine("Round about:");
            foreach (var neighbour in geography.Neighbours)
            {
                text.AppendLine("- " + Sentence(neighbour.Name, neighbour.Kind, neighbour.Distance)
                    + (neighbour.Offers.Count > 0 ? $"; it has {string.Join(", ", neighbour.Offers)}" : ""));
            }
        }

        var authorities = geography.Authorities;
        var who = new (string Label, string Value)[]
        {
            ("The law", authorities.Police), ("The court", authorities.Court), ("A doctor", authorities.Doctor), ("The post", authorities.Post),
            ("The telegraph", authorities.Telegraph), ("A bank", authorities.Bank), ("The newspaper", authorities.Newspaper),
        }.Where(a => a.Value is { Length: > 0 }).ToList();
        if (who.Count > 0)
        {
            text.AppendLine().AppendLine("Where things are to be had:");
            foreach (var (label, value) in who)
            {
                text.AppendLine($"- {label}: {value}");
            }
        }

        // The level's public facts have the audience "lives here": everyone on the level knows them, a visitor does not.
        if (level.PublicFacts.Count > 0)
        {
            text.AppendLine().AppendLine("What everyone here knows:");
            foreach (var fact in level.PublicFacts)
            {
                text.AppendLine("- " + fact);
            }

            text.AppendLine("Where any of this differs from what you know of yourself and your own household, you are right and the talk is wrong.");
        }

        var changed = world?.Overlay.Where(o => o.LevelId == level.Id && o.Text is { Length: > 0 }).ToList() ?? [];
        if (changed.Count > 0)
        {
            text.AppendLine().AppendLine("What has happened here since:");
            foreach (var entry in changed)
            {
                text.AppendLine("- " + entry.Text);
            }
        }
    }

    /// <summary>Who lives here, by what anyone in the village could say of them: name, trade, home. Never their part in the case.</summary>
    private static void People(StringBuilder text, CasePacket packet, CastMember member, LevelDefinition level, SocietyWorld? world)
    {
        var lines = new List<string>();
        foreach (var other in packet.Cast.Where(c => c.CharacterId != member.CharacterId && c.HomePlaceId is not null))
        {
            var who = other.Identity ?? world?.Find(other.CharacterId)?.Identity;
            lines.Add(Sentence(
                other.Name + (other.Handle is { Length: > 0 } handle ? $" (\"{handle}\")" : ""),
                who?.Occupation,
                level.FindPlace(other.HomePlaceId) is { } home ? $"lives at {home.Name}" : null));
        }

        foreach (var resident in world?.PeopleOf(level.Id).Where(r => r.Id != member.CharacterId && packet.FindCast(r.Id) is null && r.Status == CharacterStatuses.Alive) ?? [])
        {
            lines.Add(Sentence(resident.Name, resident.Identity.Occupation, level.FindPlace(resident.HomePlaceId) is { } home ? $"lives at {home.Name}" : null));
        }

        foreach (var absent in packet.OffstagePeople)
        {
            lines.Add(Sentence(absent.Name, absent.Relation) + " (not here to be spoken with)");
        }

        if (lines.Count == 0)
        {
            return;
        }

        text.AppendLine().AppendLine("The people here, as anyone knows them:");
        foreach (var line in lines)
        {
            text.AppendLine("- " + line);
        }
    }

    /// <summary>
    /// What is said of the old ones, for every creature of the setting (naming only the case's own would give it
    /// away). Common knowledge has the audience "everyone"; deep lore needs tier 2 in the creature's family. Deep lore
    /// the case builds on is not here: it comes with the case fact it belongs to (<see cref="CaseLore"/>).
    /// </summary>
    private static void Lore(StringBuilder text, ContentPack pack, CasePacket packet, EpistemicProfile profile)
    {
        var inCase = packet.Facts.SelectMany(f => f.LoreIds).ToHashSet(StringComparer.Ordinal);
        var everyone = AudienceRule.For(AudienceRule.Everyone);
        var written = false;
        foreach (var creature in pack.Vaesen.OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            var keeper = AudienceRule.For($"{AudienceRule.LoreTier}:{creature.Family}>=2");
            var items = creature.CommonKnowledge.Where(_ => everyone.Holds(profile)).Select(i => i.Text)
                .Concat(creature.DeepLore.Where(i => keeper.Holds(profile) && !inCase.Contains(i.Id)).Select(i => i.Text))
                .Where(t => t is { Length: > 0 })
                .ToList();
            if (items.Count == 0)
            {
                continue;
            }

            if (!written)
            {
                text.AppendLine().AppendLine("# What is said of the old ones");
                text.AppendLine("This is what you have heard. Beyond it you know nothing of them, and you do not guess.");
                written = true;
            }

            text.AppendLine().AppendLine(creature.Name + ":");
            foreach (var item in items)
            {
                text.AppendLine("- " + item);
            }
        }
    }

    // ---- The part that follows the state of play

    private static string Dynamic(
        ContentPack pack, CasePacket packet, CastMember member, DisclosureState state, EpistemicProfile profile,
        List<BandDecision> decisions, HashSet<string> withheldNow, List<PackFact> facts, List<string> warnings)
    {
        var text = new StringBuilder();
        text.AppendLine("# The person you are speaking with");
        text.AppendLine(Math.Clamp(state.Trust, 0, 3) switch
        {
            0 => "A stranger from the Society. You have no reason yet to trust them.",
            1 => "Someone from the Society who has given you a little reason to trust them.",
            2 => "Someone from the Society whom you have come to trust.",
            _ => "Someone from the Society whom you trust as you trust few people.",
        });

        var open = new List<string>();
        var guarded = new List<string>();
        var stories = new List<string>();
        var asides = new List<string>();
        foreach (var decision in decisions)
        {
            var fact = packet.FindFact(decision.FactId);
            var known = member.Knows.Find(k => k.FactId == decision.FactId);
            if (fact is null || known is null)
            {
                continue;
            }

            var lie = member.Lies.Find(l => l.About == fact.Id);
            switch (decision.Band)
            {
                case Bands.Open:
                    var reveal = packet.FindChannel(decision.ChannelId)?.Reveal;
                    open.Add($"{fact.Statement} ({Learned(packet, known)}.)" + (reveal is { Length: > 0 } ? $" How it comes out when you tell it: {reveal}" : ""));
                    facts.Add(new PackFact(fact.Id, decision.Band, decision.ChannelId, fact.Statement));
                    break;
                case Bands.Guarded when lie is not null:
                    guarded.Add($"{fact.Statement} ({Learned(packet, known)}.) You have been saying otherwise: \"{lie.Story}\" They know the truth now. "
                        + "Whether you go on denying it or give way is up to your fears.");
                    facts.Add(new PackFact(fact.Id, decision.Band, decision.ChannelId, fact.Statement));
                    break;
                case Bands.Guarded:
                    guarded.Add($"{fact.Statement} ({Learned(packet, known)}.)");
                    facts.Add(new PackFact(fact.Id, decision.Band, decision.ChannelId, fact.Statement));
                    break;
                case Bands.Lie when lie is not null:
                    stories.Add(lie.Story);
                    break;
                case Bands.Sealed when Deflection(member, fact.Id) is { } aside:
                    // The fact itself stays out: only what the talk would be about, and what they answer.
                    asides.Add($"{aside.Topic.TrimEnd('.', ':')}: {aside.Says}");
                    break;
            }
        }

        // The one who brings the case to the Society has come to say it: the hook is theirs to tell, in their own words.
        // It states only what the players are given at the start, so nothing in it is withheld (KB-010).
        if (packet.Hook.HookGiverId == member.CharacterId && packet.Hook.Text is { Length: > 0 } hook)
        {
            text.AppendLine().AppendLine("# Why you are here");
            text.AppendLine("You have come to the Society yourself to bring them this matter, and you want them to go and look into it. You will not go with them.");
            text.AppendLine("This is how you put it when you came. Say it again in your own words, a piece at a time as they ask, and press them to go:");
            text.AppendLine(hook);
        }

        text.AppendLine().AppendLine("# What you know of the trouble here");
        Section(text, "You will speak of these if they come up:", open);
        Section(text, "These you do not offer. You speak of them only if pressed by someone you have reason to answer:", guarded);
        Section(text, "This is your account, and you hold to it:", stories);
        Section(text, "When the talk comes to one of these, this is all you say of it, in your own words. You add nothing to it, however you are asked:", asides);
        if (open.Count + guarded.Count + stories.Count + asides.Count == 0)
        {
            text.AppendLine("Nothing you would tell a stranger.");
        }

        foreach (var (item, band) in CaseLore(pack, packet, profile, decisions, state))
        {
            facts.Add(new PackFact(item.Id, band, null, item.Text));
        }

        Section(text, "\nOld knowledge you hold, which bears on it:", facts.Where(f => f.Band == LoreBand).Select(f => f.Text).ToList());

        // Prose of the case that gives a withheld fact away stays out. A case that says which prose that is (givesAway)
        // is taken at its word; an older case is not, and what cannot be told apart is left out.
        var shown = decisions.Where(d => Bands.Shows(d.Band)).Select(d => d.FactId).Concat(state.KnownFactIds).ToHashSet(StringComparer.Ordinal);
        // A tie whose prose is no longer in the record is stale (the prose was reworded after it was written), so the
        // reworded prose has no tie: the whole record is then treated as untied.
        var own = member.Prose().ToHashSet(StringComparer.Ordinal);
        var linked = member.GivesAway is { } written && written.TrueForAll(l => own.Contains(l.Text));
        if (member.GivesAway is not null && !linked)
        {
            warnings.Add("givesAway names prose this character no longer has, so none of it is trusted.");
        }

        bool GivesAway(string prose) => member.GivesAway!.Exists(l => l.Text == prose && !l.FactIds.TrueForAll(shown.Contains));
        var heldBack = 0;
        List<string> Safe(IEnumerable<string> prose)
        {
            var all = prose.Where(p => p is { Length: > 0 }).ToList();
            var safe = linked ? all.Where(p => !GivesAway(p)).ToList() : all;
            heldBack += all.Count - safe.Count;
            return safe;
        }

        var beliefs = member.Thinks.Select(b => b.Belief).Where(b => b is { Length: > 0 }).ToList();
        var kept = linked ? Safe(beliefs) : beliefs.Where(b => !Touches(b, withheldNow)).ToList();
        if (!linked && kept.Count < beliefs.Count)
        {
            warnings.Add($"{beliefs.Count - kept.Count} belief(s) left out: they share words with something withheld.");
        }

        if (linked)
        {
            // A mistaken belief is someone's own reading of something that happened. Where it shares two words or more with what
            // they keep back, it is most likely their reading of that very thing ("her mother gave a grudging blessing
            // at the door"), and saying it tells the fact. The case should have tied it; where it did not, it is held
            // back all the same, and the warning says so (KB-092d).
            var mistaken = member.Thinks.Where(t => !t.True && t.Belief is { Length: > 0 } && kept.Contains(t.Belief) && SceneWords.Of(t.Belief).Count(withheldNow.Contains) >= 2).Select(t => t.Belief).ToList();
            if (mistaken.Count > 0)
            {
                kept = kept.Where(b => !mistaken.Contains(b)).ToList();
                warnings.Add($"{mistaken.Count} mistaken belief(s) left out: untied, and sharing words with something withheld.");
            }
        }

        Section(text, "\n# What you think (you may be wrong)", kept);

        text.AppendLine().AppendLine("# What you want");
        Section(text, "You want:", Safe(member.Wants.Drives));
        Section(text, "You fear:", Safe(member.Wants.Fears));
        var unlocked = DesperationTiers.UnlockedAt(state.Tension);
        Section(text, "What you might do, as things stand:", Safe(member.Wants.PermittedActions.Where(a => unlocked.Contains(a.Desperation)).Select(a => a.Description)));

        // Secrets and guilt are prose with no link to a fact, so code cannot tell which of them is the withheld truth
        // in other words. While anything is withheld, none of them is written.
        var privateThings = Safe(member.Secrets).Concat(Safe([member.Wants.Guilt ?? ""]).Select(g => $"What weighs on you: {g}")).ToList();
        if (heldBack > 0)
        {
            warnings.Add($"{heldBack} piece(s) of this character's own prose left out: the case says they give away a fact that is withheld.");
        }

        if (linked || withheldNow.Count == 0)
        {
            Section(text, "\n# What you keep to yourself\nYou do not volunteer these.", privateThings);
        }
        else if (privateThings.Count > 0)
        {
            warnings.Add($"{privateThings.Count} secret(s) or guilt left out while a fact is withheld: the case does not say which fact each is about.");
        }

        var ties = member.Relationships
            .Select(r => (Other: packet.FindCast(r.CharacterId), r.Nature, r.Sentiment))
            .Where(r => r.Other is not null)
            .Select(r => (r.Other, Nature: SafeRelation(r.Nature, r.Other!, withheldNow, warnings), r.Sentiment))
            .Where(r => r.Nature.Length > 0 || r.Sentiment != 0)
            .Select(r => $"{r.Other!.Name}." + (r.Nature.Length > 0 ? $" What they are to you: {r.Nature}." : "") + Feeling(r.Sentiment, r.Other.Name.Split(' ')[0]))
            .ToList();
        Section(text, "\n# People close to you", ties);
        return text.ToString();
    }

    /// <summary>The band case lore is listed under in <see cref="ContextPack.Facts"/>.</summary>
    public const string LoreBand = "lore";

    /// <summary>
    /// Deep lore the case is built on, for a keeper of it (KB-097): the case's channel conditions apply on top of the
    /// audience. An item is given only when every case fact that rests on it is one this character may speak of, or
    /// one the players already hold.
    /// </summary>
    private static IEnumerable<(LoreItem Item, string Band)> CaseLore(ContentPack pack, CasePacket packet, EpistemicProfile profile, List<BandDecision> decisions, DisclosureState state)
    {
        var shown = decisions.Where(d => Bands.Shows(d.Band)).Select(d => d.FactId).Concat(state.KnownFactIds).ToHashSet(StringComparer.Ordinal);
        foreach (var creature in pack.Vaesen.OrderBy(v => v.Id, StringComparer.Ordinal))
        {
            if (!AudienceRule.For($"{AudienceRule.LoreTier}:{creature.Family}>=2").Holds(profile))
            {
                continue;
            }

            foreach (var item in creature.DeepLore)
            {
                var resting = packet.Facts.Where(f => f.LoreIds.Contains(item.Id)).ToList();
                if (resting.Count > 0 && resting.TrueForAll(f => shown.Contains(f.Id)))
                {
                    yield return (item, LoreBand);
                }
            }
        }
    }

    // ---- Helpers

    /// <summary>The creature families this person holds old knowledge of in the case.</summary>
    private static List<string> LoreFamilies(ContentPack pack, CasePacket packet, CastMember member)
    {
        var loreIds = member.Knows.Where(k => k.Source == KnowledgeSources.Lore)
            .SelectMany(k => packet.FindFact(k.FactId)?.LoreIds ?? [])
            .ToHashSet(StringComparer.Ordinal);
        var families = pack.Vaesen
            .Where(v => v.DeepLore.Concat(v.CommonKnowledge).Any(i => loreIds.Contains(i.Id)))
            .Select(v => v.Family)
            .ToList();

        // Old knowledge of a fact that names no lore item: it is the case's creature they know.
        if (families.Count == 0 && member.Knows.Exists(k => k.Source == KnowledgeSources.Lore))
        {
            families.AddRange(packet.Brief.VaesenIds.Select(pack.FindVaesen).OfType<VaesenDefinition>().Select(v => v.Family));
        }

        return families.Distinct(StringComparer.Ordinal).ToList();
    }

    private static CastDeflection? Deflection(CastMember member, string factId) =>
        member.Deflections?.Find(d => d.About == factId && d.Topic is { Length: > 0 } && d.Says is { Length: > 0 });

    private static string Learned(CasePacket packet, CastKnowledge known)
    {
        var source = known.Source;
        var how = source switch
        {
            KnowledgeSources.Witnessed => "you saw it yourself",
            KnowledgeSources.Self => "it was your own doing",
            KnowledgeSources.Lore => "it is old knowledge",
            _ when source.StartsWith(KnowledgeSources.BystanderPrefix, StringComparison.Ordinal) => $"you had it from a {source[KnowledgeSources.BystanderPrefix.Length..]}, as talk",
            _ when source.StartsWith(KnowledgeSources.OffstagePrefix, StringComparison.Ordinal) =>
                $"{packet.OffstagePeople.Find(o => o.Id == source[KnowledgeSources.OffstagePrefix.Length..])?.Name ?? "someone"} told you",
            _ when source.StartsWith(KnowledgeSources.PressPrefix, StringComparison.Ordinal) => "you read it in the newspaper",
            _ when source.StartsWith(KnowledgeSources.FoundPrefix, StringComparison.Ordinal) => "you found it out yourself",
            _ when source.StartsWith(KnowledgeSources.ToldPrefix, StringComparison.Ordinal) =>
                $"{packet.FindCast(source[KnowledgeSources.ToldPrefix.Length..])?.Name ?? "someone"} told you",
            _ => "you know it",
        };
        return known.When is { Length: > 0 } when && !string.Equals(when, "always", StringComparison.OrdinalIgnoreCase) ? $"{how}, {when}" : how;
    }

    private static string Feeling(int sentiment, string name) => sentiment switch
    {
        >= 3 => $" You love {name}.",
        2 => $" You are fond of {name}.",
        1 => $" You like {name} well enough.",
        -1 => $" You do not care for {name}.",
        -2 => $" You dislike {name}.",
        <= -3 => $" You hate {name}.",
        _ => "",
    };

    /// <summary>The distinctive word stems of what these facts state and of how their channels reveal them.</summary>
    private static HashSet<string> Stems(CasePacket packet, IEnumerable<string> factIds, HashSet<string> plain)
    {
        var stems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in factIds.Distinct(StringComparer.Ordinal))
        {
            stems.UnionWith(SceneWords.Of(packet.FindFact(id)?.Statement));
            foreach (var channel in packet.Channels.Where(c => c.FactId == id))
            {
                stems.UnionWith(SceneWords.Of(channel.Reveal));
            }
        }

        stems.ExceptWith(plain);
        return stems;
    }

    private static HashSet<string> PlainStems(CasePacket packet, LevelDefinition? level)
    {
        var names = packet.Cast.Select(c => c.Name)
            .Concat(packet.OffstagePeople.Select(o => o.Name))
            .Concat(level?.Places.Select(p => p.Name) ?? [])
            .Append(level?.Name);
        return SceneWords.Of(string.Join(" ", names));
    }

    private static bool Touches(string text, HashSet<string> withheld) => withheld.Count > 0 && SceneWords.Of(text).Overlaps(withheld);

    private static List<string> Keywords(ContentPack pack, CasePacket packet, LevelDefinition? level) =>
        packet.Cast.Select(c => c.Name)
            .Concat(packet.Cast.Select(c => c.Handle).OfType<string>())
            .Concat(packet.OffstagePeople.Select(o => o.Name))
            .Concat(level?.Places.Select(p => p.Name) ?? [])
            .Concat(level is null ? [] : [level.Name])
            .Concat(pack.Vaesen.Select(v => v.Name))
            .Where(k => k is { Length: > 0 })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Who they are by nature. It decides how they say a thing, and never what they may tell.</summary>
    private static void Nature(StringBuilder text, PersonalitySheet sheet, HashSet<string> everWithheld, List<string> warnings)
    {
        string? Kept(string? line, string what) => Safe(line, everWithheld, warnings, what);

        text.AppendLine().AppendLine("# Your nature");
        Line(text, "", Kept(sheet.Temperament, "temperament"));

        // The ready-made phrases say what the scores are, whatever a model made of them.
        if (sheet.Detail != PersonalityDetails.Basic)
        {
            foreach (var trait in PersonalityWords.Nature(sheet, 4))
            {
                text.AppendLine("- " + trait);
            }
        }

        Line(text, "", Kept(sheet.UnderPressure, "underPressure"));
        Line(text, "", Kept(sheet.WinsOver, "winsOver"));
        Line(text, "", Kept(sheet.ShutsDown, "shutsDown"));
        Line(text, "When you lie or dodge: ", Kept(sheet.Lying, "lying"));
        foreach (var more in sheet.Habits.Concat(sheet.Quirks).Append(sheet.Exception?.Text ?? ""))
        {
            Line(text, "- ", Kept(more, "quirk"));
        }

        text.AppendLine("Let this show in how you say things, not by telling people about it. It never decides what you may tell: what you keep back stays kept back, "
            + "however warm, weak, drunk or talkative you are.");
    }

    private const string Kinship =
        "father mother parent son daughter child children brother sister sibling husband wife widow widower uncle aunt cousin nephew niece grandfather grandmother grandson granddaughter "
        + "betrothed eldest youngest friend neighbour master servant landlord tenant";

    /// <summary>
    /// What someone is to this character, up to where it tells of something withheld: "the smith's journeyman who
    /// drilled the cramps with him" is the smith's journeyman. Left whole, it told a liar the truth behind the lie,
    /// and in the first eval of a case with one (2026-12-24) the secret came out.
    /// </summary>
    private static string SafeRelation(string nature, CastMember other, HashSet<string> withheld, List<string> warnings)
    {
        // Their name, trade and kinship say who they are, not what is kept back.
        var naming = SceneWords.Of($"{other.Name} {other.Handle} {other.Identity?.Occupation} {Kinship}").ToHashSet(StringComparer.Ordinal);
        bool Tells(string text) => SceneWords.Of(text).Any(w => withheld.Contains(w) && !naming.Contains(w));
        if (!Tells(nature))
        {
            return nature;
        }

        warnings.Add($"Part of what {other.Name} is to this character is left out: it could give away something withheld.");
        var kept = "";
        foreach (System.Text.RegularExpressions.Match end in System.Text.RegularExpressions.Regex.Matches(nature, @"\s*[;,(]|\s+(?:who|whom|whose|and)\b"))
        {
            if (Tells(nature[..end.Index]))
            {
                break;
            }

            kept = nature[..end.Index];
        }

        return kept.Trim(' ', ',', ';', '(');
    }

    /// <summary>
    /// A line of someone's nature, or null when it shares two words or more with what they may have to keep back: a
    /// model that knew their part in the story may have let some of it through.
    /// </summary>
    private static string? Safe(string? line, HashSet<string> everWithheld, List<string> warnings, string what)
    {
        if (line is not { Length: > 0 })
        {
            return null;
        }

        if (SceneWords.Of(line).Count(everWithheld.Contains) < 2)
        {
            return line;
        }

        warnings.Add($"A line of their nature is left out ({what}): it could give away something this character may have to keep back.");
        return null;
    }

    private static string Sentence(params string?[] parts) => string.Join(", ", parts.Where(p => p is { Length: > 0 }));

    private static void Line(StringBuilder text, string lead, string? value)
    {
        if (value is { Length: > 0 })
        {
            text.AppendLine(lead + value);
        }
    }

    private static void Section(StringBuilder text, string heading, List<string> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        text.AppendLine(heading);
        foreach (var item in items)
        {
            text.AppendLine("- " + item);
        }
    }
}
