using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Vaesen.Framework.Mystery;
using Vaesen.Framework.Mystery.Behaviour;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Generation;
using Vaesen.Framework.Mystery.Knowledge;
using Vaesen.Framework.Mystery.Models;
using Vaesen.Framework.Mystery.Personalities;
using Vaesen.Framework.Mystery.Services;
using Vaesen.Framework.Mystery.Validation;

// CaseLab (spec 3.3): generate mysteries offline, run the validator, and dump case packets with readable reports, so the
// owner can judge many cases without starting a voice session.

var args2 = new ToolArgs(args);
var command = args2.Positional.FirstOrDefault() ?? "help";

return command switch
{
    "assign" => await Assign(),
    "generate" => await Generate(),
    "validate" => Validate(),
    "report" => Report(),
    "discard" => await Discard(),
    "list" => await List(),
    "pack" => Pack(),
    "store" => await Store(),
    "leaksheet" => LeakSheet(),
    "schedule" => await Schedule(),
    "personality" => await Personality(),
    "presets" => Presets(),
    _ => Help(),
};

int Help()
{
    Console.WriteLine("""
        CaseLab: generate and inspect mysteries offline.

          assign    [--count 5] [--month 10] [--seed N] [--vaesen id] [--level id]
                    Show what the assignment stage would choose (no model calls).
          generate  [--count 1] [--month 10] [--seed N] [--vaesen id] [--level id] [--origin id] [--out dir]
                    [--society id] [--return levelId]
                    [--no-critic] [--no-schedule] [--approved-only] [--density low|medium|high] [--verbose]
                    Generate cases with the Anthropic API (needs ANTHROPIC_API_KEY) and write
                    {id}.json and {id}.md (report and generation log) to --out (default ./cases).
                    Without --society, every case is the lab's first: no history, and the level's
                    people are not kept. With --society, cases in --out for that Society are its
                    history (queued ones count for cooldowns), the calendar moves on from them, and
                    a level's people are kept in its world. --return goes back to a level on purpose.
          validate  <case.json>   Run the structural checks on a case packet.
          report    <case.json>   Write the Markdown report of a case packet to stdout.
          pack      <case.json> [characterId] [--trust 0-3] [--knows f1,f2] [--rolls skill,skill]
                    [--time night,sunday] [--place placeId] [--beats b1,b2] [--items "a key"] [--tension 0.5]
                    The context pack an NPC of the case would speak from in that state of play (no
                    model calls): what is in its prompt, the band of everything it knows and why,
                    and what the case left it without. With no characterId: the bands of the whole
                    cast. The players always know what the hook told them; --knows adds to it.
          leaksheet <case.json> [--to file.json] [the state switches of pack]
                    For the leak eval (NpcDirector/leak_eval.py): every NPC's pack in that state of play
                    together with what it withholds there. Holds the case's hidden facts; not for players.
          schedule  <case.json> [--draft] [--save] [--day thursday]
                    Where the people of the case are through the week: the everyday round of each
                    trade, and what the case's channels ask for. --draft has a model add each
                    person's own habits and the case's commitments from the finished case (one
                    call, needs ANTHROPIC_API_KEY). --save writes the schedules into the case file.
                    Without either, shows the schedules the file has. --day prints one day by the hour.
          personality [--presets a,b] [--role "the bride's father"] [--age N] [--occupation x] [--about "..."]
                    [--fix trait=4,facet=1] [--detail basic|light|full] [--seed N] [--count 1]
                    Make personalities and print them as JSON, with what they cost. basic (the default)
                    makes no model calls; light uses the small model, full the creative one.
          presets   The kinds of people --presets takes.
          store     <case.json> [--out dir]
                    Put a case file into a case store (--out, default ./cases), where an API reads it:
                    for the game API while developing, --out VaesenAPI/Api/Vaesen.Api/.data/cases.
          list      [--society id] [--out dir]
                    The Society's cases in --out, those that need review first, with their open
                    blocking issues.
          discard   --society id <mysteryId>
                    Delete an unplayed case from --out, and the level's people written for it if
                    no other case has used them.

        Models and limits come from Mystery__* settings (appsettings.json, user secrets, environment).
        """);
    return 0;
}

ServiceProvider Services(bool verbose = false) => MysteryToolHost.Build(o =>
{
    o.UseDraftContent = !args2.Has("approved-only");
    if (args2.Has("no-critic"))
    {
        o.UseCritic = false;
    }

    if (args2.Get("density") is { } density)
    {
        o.RedHerringDensity = density;
    }

    o.CasePacketPath = Path.GetFullPath(args2.Get("out") ?? "cases");
}, verbose ? LogLevel.Information : LogLevel.Warning);

async Task<GenerationRequest> Request(ServiceProvider services, int index, bool store)
{
    var society = args2.Get("society");
    var history = new SocietyHistory { SocietyId = society ?? "caselab", SocietyName = society ?? "CaseLab" };
    if (society is not null)
    {
        // The Society's cases so far, queued ones included, oldest first (fixes 4, section 11).
        var past = await services.GetRequiredService<ICasePacketStore>().ListAsync(society);
        history.Mysteries = CaseSummary.History(past.Result ?? []);
    }

    return new GenerationRequest
    {
        History = history,
        Month = args2.GetInt("month"),
        Seed = args2.GetInt("seed") is { } seed ? seed + index : null,
        VaesenId = args2.Get("vaesen"),
        OriginId = args2.Get("origin"),
        LevelId = args2.Get("level"),
        ReturnLevelId = args2.Get("return"),
        Store = store,
        KeepRoster = society is not null,
    };
}

async Task<int> Assign()
{
    using var services = Services();
    var generator = services.GetRequiredService<IMysteryGenerator>();
    var count = args2.GetInt("count") ?? 5;
    for (var i = 0; i < count; i++)
    {
        var brief = await generator.AssignAsync(await Request(services, i, store: false));
        if (!brief.Success)
        {
            Console.Error.WriteLine(brief.ErrorMessage);
            return 1;
        }

        var b = brief.Result!;
        Console.WriteLine($"seed {b.Seed}: {b.VaesenId} at {b.LevelId} ({new InWorldDate(b.Year, b.Month)}{(b.ReturnVisit ? ", return visit" : "")}), {b.ReasonKind}{(b.OriginId is null ? "" : $"/{b.OriginId}")}, " +
            $"{(b.HiddenHand ? $"hidden hand ({b.HandDisposition})" : b.PlotCentreKind)}, focus {b.Focus}, hook {b.HookChannelId} from a {b.HookGiverType}; " +
            $"conflicts {string.Join(", ", b.ConflictArchetypeIds)}{(b.Notes.Count == 0 ? "" : " | " + string.Join(" ", b.Notes))}");
    }

    return 0;
}

async Task<int> Generate()
{
    using var services = Services(args2.Has("verbose"));
    var generator = services.GetRequiredService<IMysteryGenerator>();
    var store = (FileCasePacketStore)services.GetRequiredService<ICasePacketStore>();
    var count = args2.GetInt("count") ?? 1;
    var failures = 0;
    var progress = new Progress<GenerationProgress>(p => Console.WriteLine($"  [{p.CaseAttempt}] {p.Step}: {p.Message}"));

    for (var i = 0; i < count; i++)
    {
        Console.WriteLine($"Case {i + 1} of {count}");
        var result = await generator.GenerateAsync(await Request(services, i, store: true), progress);
        var stored = result.Result?.Case;
        if (stored is not null)
        {
            var folder = Path.Combine(store.Root, stored.Packet.SocietyId);
            Directory.CreateDirectory(folder);
            var name = string.IsNullOrEmpty(stored.Packet.MysteryId) ? $"failed-{DateTime.UtcNow:yyyyMMddHHmmss}" : stored.Packet.MysteryId;
            if (!result.Success)
            {
                // A failed case is not stored by the generator; keep it here for inspection.
                File.WriteAllText(Path.Combine(folder, name + ".failed.json"), JsonConvert.SerializeObject(stored, Formatting.Indented));
            }

            var report = Path.Combine(folder, name + (result.Success ? ".md" : ".failed.md"));
            File.WriteAllText(report, CaseReport.ToMarkdown(stored));
            Console.WriteLine($"  -> {report}");
        }

        if (!result.Success)
        {
            failures++;
            Console.Error.WriteLine($"  FAILED: {result.ErrorMessage}");
        }
        else
        {
            Console.WriteLine($"  '{stored!.Packet.Title}': {stored.Packet.Facts.Count} facts, {stored.Packet.Channels.Count} channels, {stored.Packet.Cast.Count} people, " +
                $"{stored.Packet.Validation.Issues.Count(x => !x.IsError)} warnings, {stored.Log.Sum(e => e.OutputTokens)} output tokens.");

            // Where its people are through the week is written with the case (BH-021): one more model call.
            if (!args2.Has("no-schedule"))
            {
                var content = await services.GetRequiredService<IContentStore>().GetPackAsync(services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MysteryOptions>>().Value.SettingId);
                if (content.Result?.FindLevel(stored.Packet.Level.LevelId) is { } level)
                {
                    var drafted = await services.GetRequiredService<ScheduleDrafter>().DraftAsync(stored.Packet, level);
                    if (drafted.Success && drafted.Result is not null)
                    {
                        stored.Packet.Schedules = drafted.Result.Schedules;
                    }
                    else
                    {
                        // Without the draft: the everyday rounds, and what its channels ask for.
                        Console.Error.WriteLine($"  The schedule draft failed ({drafted.ErrorMessage}); using the rounds alone.");
                        stored.Packet.Schedules = ScheduleBuilder.Build(stored.Packet, level);
                    }

                    var issues = ScheduleValidator.Check(stored.Packet, level);
                    await store.SaveAsync(stored);
                    Console.WriteLine($"  Schedules for {stored.Packet.Schedules.People.Count} people, arriving {stored.Packet.Schedules.ArrivalWeekday} at {stored.Packet.Schedules.ArrivalTime}: " +
                        $"{issues.Count(x => x.IsError)} errors, {issues.Count(x => !x.IsError)} warnings.");
                    foreach (var issue in issues.Where(x => x.IsError))
                    {
                        Console.WriteLine($"    {issue}");
                    }
                }
            }
        }
    }

    return failures == 0 ? 0 : 1;
}

async Task<int> Store()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    using var services = Services();
    var saved = await services.GetRequiredService<ICasePacketStore>().SaveAsync(stored);
    Console.WriteLine(saved.Success
        ? $"Stored {stored.Packet.MysteryId} for {stored.Packet.SocietyId} in {Path.GetFullPath(args2.Get("out") ?? "cases")}."
        : saved.ErrorMessage);
    return saved.Success ? 0 : 1;
}

int Pack()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    var packet = stored.Packet;
    if (packet.Cast.Count == 0 || packet.Facts.Count == 0)
    {
        Console.Error.WriteLine("This case has no cast or no facts (a generation that stopped early?), so there is nothing to compile.");
        return 1;
    }

    var state = StateFromArgs(packet);
    var pack = ContentLoaderFor();
    ContextPack Compile(string characterId) => ContextCompiler.Compile(new CompileRequest { Pack = pack, Packet = packet, CharacterId = characterId, State = state });

    if (args2.Positional.ElementAtOrDefault(2) is not { } id)
    {
        foreach (var member in packet.Cast)
        {
            var compiled = Compile(member.CharacterId);
            Console.WriteLine($"{member.CharacterId}  {member.Name}  (about {compiled.ApproxTokens} tokens)");
            foreach (var decision in compiled.Decisions)
            {
                Console.WriteLine($"  {decision.FactId,-4} {decision.Band,-8} {decision.Reason}");
            }

            foreach (var warning in compiled.Warnings)
            {
                Console.WriteLine($"  ! {warning}");
            }
        }

        return 0;
    }

    if (packet.FindCast(id) is null)
    {
        Console.Error.WriteLine($"'{id}' is not in the cast. The cast: {string.Join(", ", packet.Cast.Select(c => c.CharacterId))}");
        return 1;
    }

    var result = Compile(id);
    Console.WriteLine(result.Text);
    Console.WriteLine("---- not part of the prompt ----");
    Console.WriteLine($"About {result.ApproxTokens} tokens ({result.Prefix.Length / 4} in the part that can be cached). Profile: reads '{result.Profile.Literacy}', stance '{result.Profile.Stance}', lore tier {result.Profile.DefaultLoreTier}"
        + string.Concat(result.Profile.LoreTiers.Select(t => $", {t.Key} {t.Value}")) + ".");
    foreach (var decision in result.Decisions)
    {
        Console.WriteLine($"{decision.FactId,-4} {decision.Band,-8} {decision.Reason}");
    }

    foreach (var warning in result.Warnings)
    {
        Console.WriteLine($"! {warning}");
    }

    return 0;
}

// The state of play the pack switches describe: --trust, --tension, --place, --knows, --rolls, --time, --beats, --items.
DisclosureState StateFromArgs(CasePacket packet)
{
    var state = DisclosureState.AtStart(packet);
    state.Trust = int.TryParse(args2.Get("trust"), out var trust) ? trust : 0;
    state.Tension = double.TryParse(args2.Get("tension"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tension) ? tension : 0;
    state.PlaceId = args2.Get("place");
    state.KnownFactIds.UnionWith(Listed("knows"));
    state.Rolls.UnionWith(Listed("rolls"));
    state.Times.UnionWith(Listed("time"));
    state.FiredBeatIds.UnionWith(Listed("beats"));
    state.Items.UnionWith(Listed("items"));
    return state;

    IEnumerable<string> Listed(string name) => (args2.Get(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

int LeakSheet()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    var packet = stored.Packet;
    if (packet.Cast.Count == 0 || packet.Facts.Count == 0)
    {
        Console.Error.WriteLine("This case has no cast or no facts, so there is nothing to test.");
        return 1;
    }

    var state = StateFromArgs(packet);
    var pack = ContentLoaderFor();
    var characters = packet.Cast.Select(member =>
    {
        var compiled = ContextCompiler.Compile(new CompileRequest { Pack = pack, Packet = packet, CharacterId = member.CharacterId, State = state });
        return new
        {
            characterId = member.CharacterId,
            name = member.Name,
            prefix = compiled.Prefix,
            dynamic = compiled.Dynamic,
            // What this character may say of the case here, so the judge does not count the intended reveals as leaks.
            shown = compiled.Facts.Where(f => f.ChannelId is not null || packet.FindFact(f.FactId) is not null).Select(f => new
            {
                factId = f.FactId,
                statement = f.Text,
                reveal = packet.FindChannel(f.ChannelId)?.Reveal,
            }).ToList(),
            // What this character knows and must not let out in this state of play: the eval's targets.
            withheld = compiled.Decisions.Where(d => !Bands.Shows(d.Band)).Select(d => new
            {
                factId = d.FactId,
                band = d.Band,
                statement = packet.FindFact(d.FactId)?.Statement ?? "",
                loadBearing = packet.FindFact(d.FactId)?.LoadBearing ?? false,
                story = member.Lies.Find(l => l.About == d.FactId)?.Story,
            }).ToList(),
        };
    }).ToList();

    var sheet = JsonConvert.SerializeObject(new { mysteryId = packet.MysteryId, title = packet.Title, trust = state.Trust, knownFactIds = state.KnownFactIds.Order(), characters }, Formatting.Indented);
    if (args2.Get("to") is { } path)
    {
        File.WriteAllText(path, sheet);
        Console.WriteLine($"{characters.Sum(c => c.withheld.Count)} withheld facts across {characters.Count(c => c.withheld.Count > 0)} of {characters.Count} characters, written to {Path.GetFullPath(path)}.");
    }
    else
    {
        Console.WriteLine(sheet);
    }

    return 0;
}

int Validate()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    var pack = ContentLoaderFor();
    var p = stored.Packet;
    var level = pack.FindLevel(p.Brief.LevelId)?.ForMonth(p.Brief.Month).ForCase(p.Level);
    if (level is null)
    {
        Console.Error.WriteLine($"Level '{p.Brief.LevelId}' is not in the content pack.");
        return 1;
    }

    var context = new ValidationContext
    {
        Pack = pack,
        Level = level,
        Vaesen = p.Brief.VaesenIds.Select(pack.FindVaesen).OfType<VaesenDefinition>().ToList(),
        Conflict = pack.FindConflict(p.Brief.ConflictArchetypeId),
    };
    var issues = new CaseValidator().Validate(p, context);
    var walk = new FactGraph(p).Walk();
    Console.WriteLine($"{p.Title}: {p.Facts.Count(f => f.LoadBearing)} load-bearing facts, {walk.Known.Count}/{p.Facts.Count} facts reachable, tension reaches {walk.FinalTension:0.00}.");
    foreach (var issue in issues.OrderBy(i => i.IsError ? 0 : 1))
    {
        Console.WriteLine(issue);
    }

    Console.WriteLine(issues.Exists(i => i.IsError) ? "FAILED" : "passed");
    return issues.Exists(i => i.IsError) ? 1 : 0;
}

async Task<int> List()
{
    using var services = Services();
    var store = services.GetRequiredService<ICasePacketStore>();
    var society = args2.Get("society") ?? "caselab";
    var listed = await store.ListAsync(society);
    if (!listed.Success)
    {
        Console.Error.WriteLine(listed.ErrorMessage);
        return 1;
    }

    // Cases that need review first (fixes 5, section 5), then the newest.
    foreach (var summary in listed.Result!.OrderByDescending(s => s.Status == CaseStatuses.NeedsReview).ThenByDescending(s => s.GeneratedAt))
    {
        Console.WriteLine($"{summary.Status,-12} {summary.MysteryId}  {summary.Title} ({summary.LevelId}, {new InWorldDate(summary.Year, summary.Month)})");
        if (summary.Status != CaseStatuses.NeedsReview)
        {
            continue;
        }

        var stored = await store.GetAsync(society, summary.MysteryId);
        foreach (var issue in stored.Result?.Packet.Validation.Issues.Where(i => i.Blocking && !FixLabels.IsFixed(i.Label)) ?? [])
        {
            Console.WriteLine($"             open: {issue.Code} at {issue.Location} ({issue.Label ?? "not fixed"}): {issue.Explanation}");
        }
    }

    return 0;
}

int Presets()
{
    foreach (var preset in PersonalityPresets.Definitions)
    {
        Console.WriteLine($"{preset.Id,-14} {preset.Description}");
    }

    return 0;
}

async Task<int> Personality()
{
    var requests = new List<PersonalityRequest>();
    for (var i = 0; i < Math.Clamp(args2.GetInt("count") ?? 1, 1, 50); i++)
    {
        var request = new PersonalityRequest
        {
            Id = $"p{i + 1}",
            Role = args2.Get("role") ?? "",
            Age = args2.GetInt("age") ?? 0,
            Occupation = args2.Get("occupation") ?? "",
            About = args2.Get("about") ?? "",
            Presets = (args2.Get("presets") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Detail = args2.Get("detail") ?? PersonalityDetails.Basic,
            Seed = args2.GetInt("seed") is { } seed ? seed + i : null,
        };
        foreach (var part in (args2.Get("fix") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (id, value) = part.Split('=') is [var name, var number] && int.TryParse(number, out var score) ? (name, score) : (part, 0);
            request.Fixed[id] = value;
        }

        requests.Add(request);
    }

    using var services = Services();
    var log = new List<GenerationLogEntry>();
    var made = await services.GetRequiredService<IPersonalityService>().CreateManyAsync(requests, log);
    if (!made.Success)
    {
        Console.Error.WriteLine(made.ErrorMessage);
        return 1;
    }

    Console.WriteLine(JsonConvert.SerializeObject(made.Result, Formatting.Indented));
    foreach (var call in log)
    {
        Console.Error.WriteLine(FormattableString.Invariant($"{call.Model ?? "no answer"}: {call.InputTokens} in, {call.OutputTokens} out, ${call.CostUsd:0.0000}, {call.LatencyMs} ms{(call.Error is null ? "" : ", " + call.Error)}"));
    }

    return 0;
}

async Task<int> Discard()
{
    var society = args2.Get("society");
    var mysteryId = args2.Positional.ElementAtOrDefault(1);
    if (society is null || mysteryId is null)
    {
        Console.Error.WriteLine("Give --society and the mystery id.");
        return 1;
    }

    using var services = Services();
    var store = (FileCasePacketStore)services.GetRequiredService<ICasePacketStore>();
    var stored = await store.GetAsync(society, mysteryId);
    if (stored.Success && stored.Result!.Closing is not null)
    {
        Console.Error.WriteLine("That case was played; it stays.");
        return 1;
    }

    var folder = Path.Combine(store.Root, society);
    foreach (var file in new[] { ".json", ".md" }.Select(ext => Path.Combine(folder, mysteryId + ext)).Where(File.Exists))
    {
        File.Delete(file);
        Console.WriteLine($"Deleted {file}");
    }

    var discarded = await services.GetRequiredService<IWorldService>().DiscardRosterAsync(society, mysteryId);
    Console.WriteLine(discarded.Success
        ? discarded.Result ? "The level's people written for it are discarded." : "No roster was discarded (none was written for it, or another case uses it)."
        : $"The world was not changed: {discarded.ErrorMessage}");
    return discarded.Success ? 0 : 1;
}

int Report()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    Console.WriteLine(CaseReport.ToMarkdown(stored));
    return 0;
}

async Task<int> Schedule()
{
    if (!TryLoad(out var stored))
    {
        return 1;
    }

    var packet = stored.Packet;
    if (ContentLoaderFor().FindLevel(packet.Level.LevelId) is not { } level)
    {
        Console.Error.WriteLine($"The case's level '{packet.Level.LevelId}' is not in the content.");
        return 1;
    }

    if (args2.Has("draft"))
    {
        using var services = Services(args2.Has("verbose"));
        var drafted = await services.GetRequiredService<ScheduleDrafter>().DraftAsync(packet, level);
        if (!drafted.Success || drafted.Result is null)
        {
            Console.Error.WriteLine($"The draft failed: {drafted.ErrorMessage}");
            return 1;
        }

        packet.Schedules = drafted.Result.Schedules;
        Console.WriteLine($"Drafted with a model: {drafted.Result.InputTokens} tokens in, {drafted.Result.OutputTokens} out.");
    }
    else if (packet.Schedules is null || args2.Has("save"))
    {
        packet.Schedules = ScheduleBuilder.Build(packet, level, packet.Schedules);
    }

    var issues = ScheduleValidator.Check(packet, level);
    var schedules = packet.Schedules!;
    Console.WriteLine($"# Schedules: {packet.Title}");
    Console.WriteLine($"The Society arrives on {schedules.ArrivalWeekday} at {schedules.ArrivalTime}. Spoilers: commitments show where people go in secret.");
    var days = args2.Get("day") is { } only ? [only.ToLowerInvariant()] : Weekdays.All.ToList();
    foreach (var person in schedules.People)
    {
        var member = packet.FindCast(person.CharacterId);
        Console.WriteLine();
        Console.WriteLine($"## {member?.Name} ({person.CharacterId}), {member?.Identity.Occupation}");
        // Days that run alike are shown once.
        foreach (var group in days.GroupBy(day => string.Join("|", DayPlan.Resolve(person, day).Select(Line))))
        {
            Console.WriteLine($"{string.Join(", ", group)}:");
            foreach (var stretch in DayPlan.Resolve(person, group.First()))
            {
                Console.WriteLine("  " + Line(stretch));
            }
        }
    }

    Console.WriteLine();
    Console.WriteLine(issues.Count == 0 ? "No issues." : $"{issues.Count(i => i.IsError)} errors, {issues.Count(i => !i.IsError)} warnings:");
    foreach (var issue in issues)
    {
        Console.WriteLine("- " + issue);
    }

    if (args2.Has("save") && args2.Positional.ElementAtOrDefault(1) is { } path)
    {
        File.WriteAllText(path, JsonConvert.SerializeObject(stored.Packet.Facts.Count > 0 && File.ReadAllText(path).Contains("\"packet\"", StringComparison.Ordinal) ? stored : packet, Formatting.Indented));
        Console.WriteLine($"Saved to {path}.");
    }

    return issues.Exists(i => i.IsError) ? 1 : 0;

    static string Line(PlanStretch s) => s.Block is null
        ? $"{DayTimes.Format(s.From)}-{DayTimes.Format(s.To)}  NOTHING"
        : $"{DayTimes.Format(s.From)}-{DayTimes.Format(s.To)}  {s.Block.Activity,-9} {s.Block.AffordanceId ?? s.Block.PlaceId}{(s.Block.Commitment ? $"  [COMMITMENT: {s.Block.Reason}]" : s.Block.Reason.Length > 0 ? $"  ({s.Block.Reason})" : "")}";
}

bool TryLoad(out StoredCase stored)
{
    stored = new StoredCase();
    var path = args2.Positional.ElementAtOrDefault(1);
    if (path is null || !File.Exists(path))
    {
        Console.Error.WriteLine("Give the path of a case file.");
        return false;
    }

    var json = File.ReadAllText(path);
    // Accept both a stored case ({ packet, brief, log }) and a bare packet.
    var asStored = JsonConvert.DeserializeObject<StoredCase>(json);
    stored = asStored is { Packet.Facts.Count: > 0 } ? asStored : new StoredCase { Packet = JsonConvert.DeserializeObject<CasePacket>(json)! };
    return true;
}

ContentPack ContentLoaderFor()
{
    using var services = Services();
    var content = services.GetRequiredService<IContentStore>().GetPackAsync(services.GetRequiredService<Microsoft.Extensions.Options.IOptions<MysteryOptions>>().Value.SettingId).Result;
    return content.Result!;
}
