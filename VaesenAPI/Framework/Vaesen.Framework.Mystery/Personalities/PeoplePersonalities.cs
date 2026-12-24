using Vaesen.Framework.Mystery.Behaviour;
using Vaesen.Framework.Mystery.Generation;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>What a world's and a case's people ask <see cref="IPersonalityService"/> for.</summary>
public static class PeoplePersonalities
{
    /// <summary>
    /// Personalities for those of <paramref name="people"/> who have none. Traits already scored are kept. The same
    /// Society and id always give the same numbers; a canonical character has the same ones in every Society.
    /// </summary>
    public static async Task GiveAsync(
        IPersonalityService service, string societyId, IReadOnlyList<CharacterInstance> people, Func<CharacterInstance, string> detail,
        List<GenerationLogEntry>? log = null, int caseAttempt = 0, CancellationToken cancellationToken = default)
    {
        var without = people.Where(p => p.PersonalitySheet is null).ToList();
        var made = await service.CreateManyAsync(without.Select(p => For(p, detail(p), societyId)).ToList(), log, caseAttempt, cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var person in without)
        {
            if (made.Success && made.Result!.TryGetValue(person.Id, out var sheet))
            {
                person.PersonalitySheet = sheet;
                person.Personality = sheet.Traits;
            }
        }
    }

    /// <summary>
    /// Personalities for a finished case's cast. Someone the Society's world already knows keeps theirs; the people the
    /// case turns on are worded by the creative model, the residents by the small one. Someone who already lives in the
    /// world in the small model's words, and whom a case now turns on, is worded again by the creative one: the same
    /// person, from their everyday life and not from the case, since the words stay with them. Not if they were in an
    /// earlier case (<paramref name="met"/>): whom the players know does not change.
    /// </summary>
    /// <returns>Those worded again, for the world to keep.</returns>
    public static async Task<List<CastMember>> GiveAsync(
        IPersonalityService service, CasePacket packet, SocietyWorld? world, ContentPack pack, List<GenerationLogEntry>? log = null, int caseAttempt = 0,
        IReadOnlySet<string>? met = null, CancellationToken cancellationToken = default)
    {
        var requests = new List<PersonalityRequest>();
        var reword = new Dictionary<string, PersonalitySheet>(StringComparer.Ordinal);
        foreach (var member in packet.Cast)
        {
            var person = world?.Find(member.CharacterId);
            var definition = pack.FindCharacter(person?.DefinitionId ?? member.CharacterId);
            if ((person?.PersonalitySheet ?? definition?.PersonalitySheet) is { } own)
            {
                member.PersonalitySheet = own;
                if (person is not null && member.Importance == CastImportance.Significant && own.Detail == PersonalityDetails.Light
                    && person.MysteryIds.Count == 0 && met?.Contains(person.Id) != true)
                {
                    reword[person.Id] = own;
                    requests.Add(For(person, PersonalityDetails.Full, packet.SocietyId));
                }

                continue;
            }

            var identity = member.Identity ?? person?.Identity ?? definition?.Identity ?? new CharacterIdentity();
            var known = person is not null || definition is not null;
            requests.Add(Settle(new PersonalityRequest
            {
                Id = member.CharacterId,
                Name = member.Name,
                Role = member.PlotRole,
                Age = identity.Age,
                Gender = identity.Gender,
                Occupation = identity.Occupation,
                Rank = identity.Rank,
                About = About(member.Wants.Drives, member.Wants.Fears, member.VoiceNotes),
                Presets = [.. member.PersonalityPresets ?? []],
                Fixed = Scored(person?.Personality ?? definition?.Personality),
                Detail = member.Importance == CastImportance.Significant ? PersonalityDetails.Full : PersonalityDetails.Light,
                Seed = known ? Seed(definition is null ? packet.SocietyId : "", member.CharacterId) : packet.Brief.Seed ^ ScheduleBuilder.StableHash(member.CharacterId),
            }));
        }

        var made = await service.CreateManyAsync(requests, log, caseAttempt, reword, cancellationToken).ConfigureAwait(false);
        foreach (var member in packet.Cast.Where(c => c.PersonalitySheet is null))
        {
            member.PersonalitySheet = made.Result?.GetValueOrDefault(member.CharacterId);
        }

        var again = new List<CastMember>();
        foreach (var member in packet.Cast.Where(c => reword.ContainsKey(c.CharacterId)))
        {
            if (made.Result?.GetValueOrDefault(member.CharacterId) is { Detail: PersonalityDetails.Full } sheet)
            {
                member.PersonalitySheet = sheet;
                again.Add(member);
            }
        }

        return again;
    }

    /// <summary>
    /// For someone made before personalities had facets: the sheet their five scores and id always give, in ready-made
    /// words. Null for someone who was never scored.
    /// </summary>
    public static PersonalitySheet? FromScores(string characterId, PersonalityProfile? scores)
    {
        var known = Scored(scores);
        if (known.Count == 0)
        {
            return null;
        }

        var request = Settle(new PersonalityRequest { Id = characterId, Fixed = known, Seed = Seed("", characterId) });
        var sheet = PersonalityRoller.Roll(request).Result;
        if (sheet is not null)
        {
            // An exception to a nature someone wrote by hand is not for the dice to add.
            PersonalityWords.Write(sheet, allowException: false);
        }

        return sheet;
    }

    /// <summary>
    /// The request, eased until it can be one person: a generated case is never lost because a model asked for a timid
    /// bully. The later presets go first, then all of them, then the scores.
    /// </summary>
    public static PersonalityRequest Settle(PersonalityRequest request)
    {
        while (!PersonalityRoller.Roll(request).Success)
        {
            if (request.Presets.Count > 0)
            {
                request.Presets.RemoveAt(request.Presets.Count - 1);
            }
            else if (request.Fixed.Count > 0)
            {
                request.Fixed.Clear();
            }
            else
            {
                break;
            }
        }

        return request;
    }

    private static PersonalityRequest For(CharacterInstance p, string detail, string societyId) => Settle(new PersonalityRequest
    {
        Id = p.Id,
        Name = p.Name,
        Role = p.Background,
        Age = p.Identity.Age,
        Gender = p.Identity.Gender,
        Occupation = p.Identity.Occupation,
        Rank = p.Identity.Rank,
        About = About(p.Drives.Select(d => d.Text), p.Fears, p.Voice.Register),
        Fixed = Scored(p.Personality),
        Detail = detail,
        AllowException = p.DefinitionId is null,
        Seed = Seed(p.DefinitionId is null ? societyId : "", p.Id),
    });

    private static int Seed(string societyId, string characterId) => ScheduleBuilder.StableHash(societyId + characterId);

    private static string About(IEnumerable<string> drives, IEnumerable<string> fears, string voice) => string.Join(" ", new[]
    {
        string.Join("; ", drives) is { Length: > 0 } d ? $"Wants: {d}." : "",
        string.Join("; ", fears) is { Length: > 0 } f ? $"Fears: {f}." : "",
        string.IsNullOrWhiteSpace(voice) ? "" : $"Speaks like this: {voice}",
    }.Where(t => t.Length > 0));

    /// <summary>The five scores as fixed values; all threes is what someone has who was never scored.</summary>
    private static Dictionary<string, int> Scored(PersonalityProfile? p) =>
        p is null || Traits.All.All(t => Traits.Get(p, t) == 3) || Traits.All.Any(t => Traits.Get(p, t) is < 1 or > 5)
            ? []
            : Traits.All.ToDictionary(t => t, t => Traits.Get(p, t), StringComparer.Ordinal);
}
