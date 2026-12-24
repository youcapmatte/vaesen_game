using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Ai;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Generation;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Personalities;
using Vaesen.Framework.Mystery.Services;
using Vaesen.Framework.Mystery.Validation;

namespace Vaesen.Framework.Mystery.Tests;

/// <summary>Personalities: numbers that belong to one person, presets, the words, and where they end up.</summary>
public sealed class PersonalityTests
{
    private static PersonalitySheet Roll(int seed, params string[] presets) => Made(new PersonalityRequest { Seed = seed, Presets = [.. presets] });

    private static PersonalitySheet Made(PersonalityRequest request)
    {
        var rolled = PersonalityRoller.Roll(request);
        Assert.True(rolled.Success, rolled.ErrorMessage);
        PersonalityWords.Write(rolled.Result!, request.AllowException);
        return rolled.Result!;
    }

    private static void AssertOnePerson(PersonalitySheet sheet)
    {
        Assert.Equal(15, sheet.Facets.Count);
        foreach (var trait in Traits.All)
        {
            var value = Traits.Get(sheet.Traits, trait);
            var own = Facets.Of(trait).Select(f => sheet.Facets[f.Id]).ToList();
            Assert.InRange(value, 1, 5);
            Assert.All(own, f => Assert.InRange(f, Math.Max(1, value - 1), Math.Min(5, value + 1)));
            Assert.Equal(value, (int)Math.Round(own.Average()));
        }

        // The extremes that never go together.
        foreach (var (a, b) in new[]
        {
            (Facets.Anxiety, Facets.Assertiveness), (Facets.Anxiety, Facets.Trust), (Facets.Gloom, Facets.Energy),
            (Facets.Gloom, Facets.Sociability), (Facets.Volatility, Facets.Politeness),
        })
        {
            Assert.False(sheet.Facets[a] == 5 && sheet.Facets[b] == 5, $"{a} and {b} are both 5.");
        }
    }

    [Fact]
    public void Nobody_is_made_of_parts_that_do_not_belong_together()
    {
        var sheets = Enumerable.Range(0, 3000).Select(i => Roll(i)).ToList();

        Assert.All(sheets, AssertOnePerson);
        // Calm people are not neurotic, and the other way about.
        Assert.DoesNotContain(sheets, s => s.Traits.Neuroticism <= 2 && Facets.Of(Traits.Neuroticism).Any(f => s.Facets[f.Id] >= 4));
        Assert.DoesNotContain(sheets, s => s.Traits.Neuroticism >= 4 && Facets.Of(Traits.Neuroticism).Any(f => s.Facets[f.Id] <= 2));
    }

    [Fact]
    public void Most_people_are_near_the_middle_and_they_differ()
    {
        var sheets = Enumerable.Range(0, 3000).Select(i => Roll(i)).ToList();

        foreach (var trait in Traits.All)
        {
            var values = sheets.Select(s => Traits.Get(s.Traits, trait)).ToList();
            Assert.InRange(values.Average(), 2.6, 3.4);
            Assert.InRange(values.Count(v => v is >= 2 and <= 4) / 3000.0, 0.85, 0.99);
            Assert.Equal(5, values.Distinct().Count());
        }

        Assert.True(sheets.Select(s => string.Join(",", s.Facets.Values)).Distinct().Count() > 2900);
        Assert.InRange(sheets.Count(s => s.Exception is not null) / 3000.0, 0.25, 0.4);
    }

    [Fact]
    public void Every_preset_gives_people_of_its_kind_who_still_differ()
    {
        Assert.Equal(PersonalityPresets.All.Order(), PersonalityPresets.Definitions.Select(p => p.Id).Order());
        foreach (var preset in PersonalityPresets.Definitions)
        {
            Assert.All(preset.Facets.Keys, id => Assert.NotNull(Facets.Find(id)));
            var sheets = Enumerable.Range(0, 200).Select(i => Roll(i, preset.Id)).ToList();
            Assert.All(sheets, AssertOnePerson);
            Assert.All(sheets, s => Assert.All(preset.Facets, r => Assert.True(r.Value.Contains(s.Facets[r.Key]), $"{preset.Id}: {r.Key} {s.Facets[r.Key]}")));
            Assert.True(sheets.Select(s => string.Join(",", s.Facets.Values)).Distinct().Count() > 100, preset.Id);
            Assert.All(sheets, s => Assert.False(s.Exception is not null && preset.Facets.ContainsKey(s.Exception.Facet)));
        }
    }

    [Fact]
    public void Two_presets_are_one_person_or_a_clear_no()
    {
        foreach (var a in PersonalityPresets.All)
        {
            foreach (var b in PersonalityPresets.All.Where(b => b != a))
            {
                var rolled = PersonalityRoller.Roll(new PersonalityRequest { Seed = 7, Presets = [a, b] });
                if (rolled.Success)
                {
                    AssertOnePerson(rolled.Result!);
                }
                else
                {
                    Assert.Equal(ErrorCodes.Invalid, rolled.ErrorCode);
                    Assert.Contains("cannot be one person", rolled.ErrorMessage, StringComparison.Ordinal);
                }
            }
        }

        var drunk = Roll(3, PersonalityPresets.Aggressive, PersonalityPresets.HeavyDrinker);
        Assert.InRange(drunk.Facets[Facets.Volatility], 4, 5);
        Assert.Contains(Facets.Find(Facets.Volatility)!.Phrase(drunk.Facets[Facets.Volatility])!, drunk.Temperament, StringComparison.Ordinal);
        Assert.Contains("You drink", Assert.Single(drunk.Habits), StringComparison.Ordinal);
        var no = PersonalityRoller.Roll(new PersonalityRequest { Presets = [PersonalityPresets.Timid, PersonalityPresets.Aggressive] });
        Assert.False(no.Success);
        Assert.Contains("timid + aggressive", no.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_set_of_five_scores_can_be_one_person()
    {
        // A world's people come with five scores of a model's; only the few that pull every way at once may fail.
        var failed = 0;
        for (var i = 0; i < 3125; i++)
        {
            var scores = Traits.All.Select((t, n) => (t, v: i / (int)Math.Pow(5, n) % 5 + 1)).ToDictionary(x => x.t, x => x.v);
            var rolled = PersonalityRoller.Roll(new PersonalityRequest { Seed = i, Fixed = scores });
            failed += rolled.Success ? 0 : 1;
            if (rolled.Success)
            {
                AssertOnePerson(rolled.Result!);
                Assert.All(scores, s => Assert.Equal(s.Value, Traits.Get(rolled.Result!.Traits, s.Key)));
            }
        }

        Assert.InRange(failed, 0, 60);
    }

    [Fact]
    public void Fixed_scores_hold_and_bad_requests_are_refused()
    {
        var sheet = Made(new PersonalityRequest { Seed = 1, Fixed = { [Traits.Extraversion] = 5, [Facets.Trust] = 1 } });
        Assert.Equal(5, sheet.Traits.Extraversion);
        Assert.Equal(1, sheet.Facets[Facets.Trust]);

        Assert.Equal(ErrorCodes.Invalid, PersonalityRoller.Roll(new PersonalityRequest { Presets = ["pirate"] }).ErrorCode);
        Assert.Equal(ErrorCodes.Invalid, PersonalityRoller.Roll(new PersonalityRequest { Fixed = { ["charm"] = 3 } }).ErrorCode);
        Assert.Equal(ErrorCodes.Invalid, PersonalityRoller.Roll(new PersonalityRequest { Fixed = { [Facets.Trust] = 9 } }).ErrorCode);
        Assert.Equal(ErrorCodes.Invalid, PersonalityRoller.Roll(new PersonalityRequest { Fixed = { [Traits.Neuroticism] = 1, [Facets.Anxiety] = 5 } }).ErrorCode);
        Assert.Equal(ErrorCodes.Invalid, PersonalityRoller.Roll(new PersonalityRequest { Age = 9, Presets = [PersonalityPresets.HeavyDrinker] }).ErrorCode);
    }

    [Fact]
    public async Task The_same_seed_gives_the_same_person_and_basic_asks_no_model()
    {
        var model = new WordModel();
        var service = Service(model);
        var first = await service.CreateAsync(new PersonalityRequest { Seed = 42 });
        var again = await service.CreateAsync(new PersonalityRequest { Seed = 42 });
        var drawn = await service.CreateAsync(new PersonalityRequest());

        Assert.Equal(JsonConvert.SerializeObject(first.Result), JsonConvert.SerializeObject(again.Result));
        Assert.Equal(JsonConvert.SerializeObject(drawn.Result), JsonConvert.SerializeObject((await service.CreateAsync(new PersonalityRequest { Seed = drawn.Result!.Seed })).Result));
        Assert.Empty(model.Requests);
        Assert.All(new[] { first.Result!.Temperament, first.Result.UnderPressure, first.Result.WinsOver, first.Result.ShutsDown, first.Result.Speech, first.Result.Lying }, t => Assert.StartsWith(t[..1].ToUpperInvariant(), t, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Important_people_are_worded_by_the_creative_model_and_others_by_the_small_one()
    {
        var model = new WordModel();
        var options = new MysteryOptions();
        var log = new List<GenerationLogEntry>();
        var made = await Service(model).CreateManyAsync(
        [
            new() { Id = "a", Detail = PersonalityDetails.Full, Role = "the father", Presets = [PersonalityPresets.Aggressive] },
            new() { Id = "b", Detail = PersonalityDetails.Light },
            new() { Id = "c", Detail = PersonalityDetails.Full },
            new() { Id = "d" },
        ], log);

        Assert.True(made.Success, made.ErrorMessage);
        Assert.Equal([options.CreativeModel, options.LightModel], model.Requests.Select(r => r.Model));
        Assert.Contains("the father", model.Requests[0].Instruction, StringComparison.Ordinal);
        Assert.Equal("temperament of a", made.Result!["a"].Temperament);
        Assert.Equal([PersonalityDetails.Full, PersonalityDetails.Light, PersonalityDetails.Full, PersonalityDetails.Basic], made.Result.Values.Select(s => s.Detail));
        Assert.Equal(2, log.Count);
    }

    [Fact]
    public async Task A_model_that_fails_or_forgets_someone_costs_nobody_their_personality()
    {
        var down = await Service(new WordModel { Down = true }).CreateAsync(new PersonalityRequest { Detail = PersonalityDetails.Full });
        Assert.True(down.Success);
        Assert.Equal(PersonalityDetails.Basic, down.Result!.Detail);
        Assert.NotEmpty(down.Result.Temperament);

        var forgetful = new WordModel { ForgetsOnce = "b" };
        var made = await Service(forgetful).CreateManyAsync([new() { Id = "a", Detail = PersonalityDetails.Light }, new() { Id = "b", Detail = PersonalityDetails.Light }]);
        Assert.Equal(2, forgetful.Requests.Count);
        Assert.DoesNotContain("\"id\":\"a\"", forgetful.Requests[1].Instruction, StringComparison.Ordinal);
        Assert.Equal("temperament of b", made.Result!["b"].Temperament);

        Assert.False((await Service(new WordModel()).CreateManyAsync([new() { Id = "a" }, new() { Id = "a" }])).Success);
    }

    [Fact]
    public async Task A_tragedy_a_model_makes_up_does_not_become_a_false_clue()
    {
        var seed = Enumerable.Range(0, 100).First(i => Roll(i).Exception is not null);
        var ready = Roll(seed).Exception!.Text;
        async Task<string> Text(string answer, string detail = PersonalityDetails.Full) =>
            (await Service(new WordModel { Exception = answer }).CreateAsync(new PersonalityRequest { Seed = seed, Detail = detail })).Result!.Exception!.Text;

        Assert.Equal(ready, await Text("You are careless near the mill race: your brother was lost in the race years ago."));
        Assert.Equal(ready, await Text("Only at a funeral supper, since your mother was buried."));
        Assert.Equal("Except about soup: you know how it should taste.", await Text("Except about soup: you know how it should taste."));
        // The small model does not word exceptions at all.
        Assert.Equal(ready, await Text("Except about soup: you know how it should taste.", PersonalityDetails.Light));
    }

    [Fact]
    public void The_prompt_carries_the_nature_and_never_a_line_that_gives_the_case_away()
    {
        var pack = ContentTests.LoadPack();
        var packet = ValidatorTests.SampleCase();
        var miller = packet.FindCast("npc-case-miller")!;
        var withheld = packet.FindFact("f14")!.Statement;
        var sheet = Roll(5, PersonalityPresets.Gossip);
        sheet.UnderPressure = withheld;
        sheet.Quirks = ["You rub your left thumb."];
        sheet.SampleLines = ["Good flour needs a slow stone.", withheld];
        miller.PersonalitySheet = sheet;

        var compiled = ContextCompiler.Compile(new CompileRequest { Pack = pack, Packet = packet, CharacterId = miller.CharacterId, State = DisclosureState.AtStart(packet) });

        Assert.Contains("# Your nature", compiled.Prefix, StringComparison.Ordinal);
        Assert.Contains(sheet.Temperament, compiled.Prefix, StringComparison.Ordinal);
        Assert.Contains("You rub your left thumb.", compiled.Prefix, StringComparison.Ordinal);
        Assert.Contains("Good flour needs a slow stone.", compiled.Prefix, StringComparison.Ordinal);
        Assert.Contains("never decides what you may tell", compiled.Prefix, StringComparison.Ordinal);
        Assert.DoesNotContain(withheld, compiled.Text, StringComparison.Ordinal);
        Assert.Equal(2, compiled.Warnings.Count(w => w.Contains("their nature", StringComparison.Ordinal)));
    }

    [Fact]
    public void Characters_scored_before_there_were_facets_get_the_same_nature_every_time()
    {
        foreach (var c in ContentTests.LoadPack().Characters)
        {
            var sheet = PeoplePersonalities.FromScores(c.Id, c.Personality);
            Assert.NotNull(sheet);
            Assert.All(Traits.All, t => Assert.Equal(Traits.Get(c.Personality, t), Traits.Get(sheet.Traits, t)));
            Assert.Equal(JsonConvert.SerializeObject(sheet), JsonConvert.SerializeObject(PeoplePersonalities.FromScores(c.Id, c.Personality)));
        }

        Assert.Null(PeoplePersonalities.FromScores("npc-x", new PersonalityProfile()));
    }

    [Fact]
    public async Task A_generated_case_gives_everyone_a_personality_and_the_place_keeps_its_peoples()
    {
        var options = new MysteryOptions { UseCritic = false };
        var sample = ValidatorTests.SampleCase();
        var scripted = new PipelineTests.ScriptedModel(sample, criticFailsFirst: false)
        {
            // The second contradicts the first: it goes, and the case stands.
            PresetsFor = { ["npc-case-miller"] = [PersonalityPresets.Aggressive, PersonalityPresets.Timid] },
        };
        PipelineTests.Build(options, scripted, out _);
        var wrapped = Microsoft.Extensions.Options.Options.Create(options);
        var content = new FileContentStore(wrapped);
        var store = new FileCasePacketStore(wrapped);
        var personalities = new PersonalityService(content, scripted, wrapped, NullLogger<PersonalityService>.Instance);
        var worlds = new WorldService(new FileWorldStore(wrapped), store, content, scripted, wrapped, NullLogger<WorldService>.Instance, personalities);
        var generator = new MysteryGenerator(content, store, scripted, new CaseValidator(), worlds, wrapped, NullLogger<MysteryGenerator>.Instance, personalities);

        var result = await generator.GenerateAsync(new GenerationRequest
        {
            History = new SocietyHistory { SocietyId = "society-test", SocietyName = "Test Society" },
            Month = 10, Seed = PipelineTests.MatchingSeed(options), VaesenId = "nack", LevelId = "level-forsby-october",
        });

        Assert.True(result.Success, result.ErrorMessage);
        var packet = (await store.GetAsync("society-test", result.Result!.Case.Packet.MysteryId)).Result!.Packet;
        Assert.All(packet.Cast, c => Assert.NotNull(c.PersonalitySheet));
        Assert.All(packet.Cast, c => AssertOnePerson(c.PersonalitySheet!));
        Assert.Equal([PersonalityPresets.Aggressive], packet.FindCast("npc-case-miller")!.PersonalitySheet!.Presets);
        Assert.Equal(PersonalityDetails.Full, packet.FindCast("npc-case-miller")!.PersonalitySheet!.Detail);
        Assert.Contains(result.Result.Case.Log, e => e.Step == PersonalityService.StepName);

        var world = (await worlds.GetAsync("society-test")).Result!;
        Assert.All(world.Characters, c => Assert.NotNull(c.PersonalitySheet));
        Assert.All(world.Characters, c => Assert.Equal(JsonConvert.SerializeObject(c.PersonalitySheet!.Traits), JsonConvert.SerializeObject(c.Personality)));
        Assert.All(packet.Cast.Where(c => world.Find(c.CharacterId) is not null), c =>
            Assert.Equal(JsonConvert.SerializeObject(world.Find(c.CharacterId)!.PersonalitySheet), JsonConvert.SerializeObject(c.PersonalitySheet)));
    }

    private static SocietyWorld Village(params string[] ids) => new()
    {
        SocietyId = "society-test",
        Characters = ids.Select((id, i) =>
        {
            var sheet = Roll(i);
            sheet.Detail = PersonalityDetails.Light;
            return new CharacterInstance { Id = id, Name = "Name " + id, Background = "everyday life of " + id, PersonalitySheet = sheet, Personality = sheet.Traits };
        }).ToList(),
    };

    private static CasePacket CaseWith(SocietyWorld world, params string[] significant) => new()
    {
        SocietyId = world.SocietyId,
        Cast = world.Characters.Select(c => new CastMember
        {
            CharacterId = c.Id, Name = c.Name, PlotRole = "the hidden culprit",
            Importance = significant.Contains(c.Id) ? CastImportance.Significant : CastImportance.Resident,
        }).ToList(),
    };

    [Fact]
    public async Task A_resident_a_case_turns_on_is_worded_again_unless_the_players_have_met_them()
    {
        var world = Village("key", "minor", "played", "queued");
        world.Find("played")!.MysteryIds.Add("mystery-old");
        var before = world.Characters.ToDictionary(c => c.Id, c => JsonConvert.SerializeObject(c.PersonalitySheet));
        var packet = CaseWith(world, "key", "played", "queued");
        var model = new WordModel();

        var again = await PeoplePersonalities.GiveAsync(Service(model), packet, world, ContentTests.LoadPack(), met: new HashSet<string> { "queued" });

        Assert.Equal(["key"], again.Select(c => c.CharacterId));
        var request = Assert.Single(model.Requests);
        Assert.Equal(new MysteryOptions().CreativeModel, request.Model);
        // The words stay with them after this case, so nothing of it goes in.
        Assert.Contains("everyday life of key", request.Instruction, StringComparison.Ordinal);
        Assert.DoesNotContain("the hidden culprit", request.Instruction, StringComparison.Ordinal);

        var old = world.Find("key")!.PersonalitySheet!;
        var now = packet.FindCast("key")!.PersonalitySheet!;
        Assert.Equal("temperament of key", now.Temperament);
        Assert.Equal(PersonalityDetails.Full, now.Detail);
        Assert.Equal(old.Facets, now.Facets);
        Assert.Equal(old.Seed, now.Seed);
        Assert.Equal(old.Exception?.Facet, now.Exception?.Facet);
        Assert.Equal(before["key"], JsonConvert.SerializeObject(old));
        Assert.All(new[] { "minor", "played", "queued" }, id => Assert.Equal(before[id], JsonConvert.SerializeObject(packet.FindCast(id)!.PersonalitySheet)));

        // A model that is down leaves them as they were.
        var other = CaseWith(world, "key");
        Assert.Empty(await PeoplePersonalities.GiveAsync(Service(new WordModel { Down = true }), other, world, ContentTests.LoadPack()));
        Assert.Equal(before["key"], JsonConvert.SerializeObject(other.FindCast("key")!.PersonalitySheet));
    }

    [Fact]
    public async Task The_world_keeps_the_new_words()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MysteryOptions { WorldPath = Path.Combine(Path.GetTempPath(), "vaesen-tests", Guid.NewGuid().ToString("N")) });
        var store = new FileWorldStore(options);
        var worlds = new WorldService(store, new FileCasePacketStore(options), new FileContentStore(options), new WordModel(), options, NullLogger<WorldService>.Instance);
        var world = Village("key", "minor");
        Assert.True((await store.SaveAsync(world)).Success);
        var packet = CaseWith(world, "key");
        var again = await PeoplePersonalities.GiveAsync(Service(new WordModel()), packet, world, ContentTests.LoadPack());

        Assert.True((await worlds.RecordRosterAsync("society-test", "level-x", "mystery-1", null, again)).Success);

        var kept = (await worlds.GetAsync("society-test")).Result!;
        Assert.Equal("temperament of key", kept.Find("key")!.PersonalitySheet!.Temperament);
        Assert.Equal(PersonalityDetails.Light, kept.Find("minor")!.PersonalitySheet!.Detail);
        Directory.Delete(options.Value.WorldPath, recursive: true);
    }

    [Fact]
    public void The_cast_schema_offers_the_presets_as_the_items_of_a_list()
    {
        var schema = StructuredSchema.For(typeof(ResidentsOutput)).ToJsonString();
        var presets = Newtonsoft.Json.Linq.JObject.Parse(schema).Descendants().OfType<Newtonsoft.Json.Linq.JProperty>().First(p => p.Name == "personalityPresets").Value;
        Assert.Equal("array", (string?)presets["type"]);
        Assert.Null(presets["enum"]);
        Assert.Equal(PersonalityPresets.All, presets["items"]!["enum"]!.ToObject<List<string>>());
    }

    private static PersonalityService Service(IMysteryModel model)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MysteryOptions { ContentPath = Path.Combine(AppContext.BaseDirectory, "Content"), UseDraftContent = true });
        return new PersonalityService(new FileContentStore(options), model, options, NullLogger<PersonalityService>.Instance);
    }

    /// <summary>The words for everyone an instruction lists.</summary>
    internal static PersonalityWordsOutput Words(string instruction) => new()
    {
        People = System.Text.RegularExpressions.Regex.Matches(instruction, "\\{\"id\":\"([^\"]+)\"").Select(m => m.Groups[1].Value).Select(id => new PersonalityWordsDraft
        {
            Id = id, Temperament = "temperament of " + id, UnderPressure = "pressed", WinsOver = "won", ShutsDown = "shut", Speech = "slow", Lying = "badly",
            Quirks = ["hums"], SampleLines = ["Fine day."], ExceptionText = "except on Sundays",
        }).ToList(),
    };

    private sealed class WordModel : IMysteryModel
    {
        public List<ModelRequest> Requests { get; } = [];

        public bool Down { get; init; }

        public string? ForgetsOnce { get; set; }

        public string? Exception { get; init; }

        public Task<ResultBase<ModelReply<T>>> GenerateAsync<T>(ModelRequest request, CancellationToken cancellationToken = default) where T : class
        {
            Requests.Add(request);
            var ret = new ResultBase<ModelReply<T>>();
            if (Down)
            {
                return Task.FromResult(ret.Fail("The model is down.", "model_unavailable"));
            }

            var words = Words(request.Instruction);
            words.People.ForEach(p => p.ExceptionText = Exception ?? p.ExceptionText);
            words.People.RemoveAll(p => p.Id == ForgetsOnce);
            ForgetsOnce = null;
            return Task.FromResult(ret.Ok(new ModelReply<T> { Value = (T)(object)words, Model = request.Model }));
        }
    }
}
