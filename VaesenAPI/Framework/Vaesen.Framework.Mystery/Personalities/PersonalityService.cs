using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Mystery.Ai;
using Vaesen.Framework.Mystery.Data;
using Vaesen.Framework.Mystery.Generation;
using Vaesen.Framework.Mystery.Models;

namespace Vaesen.Framework.Mystery.Personalities;

/// <summary>What the wording call answers.</summary>
public sealed class PersonalityWordsOutput
{
    [JsonProperty("people")]
    public List<PersonalityWordsDraft> People { get; set; } = [];
}

public sealed class PersonalityWordsDraft
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("temperament")]
    public string Temperament { get; set; } = "";

    [JsonProperty("underPressure")]
    public string UnderPressure { get; set; } = "";

    [JsonProperty("winsOver")]
    public string WinsOver { get; set; } = "";

    [JsonProperty("shutsDown")]
    public string ShutsDown { get; set; } = "";

    [JsonProperty("speech")]
    public string Speech { get; set; } = "";

    [JsonProperty("lying")]
    public string Lying { get; set; } = "";

    [JsonProperty("quirks")]
    public List<string> Quirks { get; set; } = [];

    [JsonProperty("sampleLines")]
    public List<string> SampleLines { get; set; } = [];

    [JsonProperty("exceptionText")]
    public string? ExceptionText { get; set; }
}

/// <summary>
/// The one place personalities come from: the mystery generator, the world seeding, the API and the tools all ask here.
/// Code draws the numbers (<see cref="PersonalityRoller"/>); the words are ready-made or a model's, by the request's
/// detail. For when a world or a case is made, never for while people play.
/// </summary>
public interface IPersonalityService
{
    /// <summary>One personality. Fails with <see cref="ErrorCodes.Invalid"/> when what is asked for cannot be one person.</summary>
    Task<ResultBase<PersonalitySheet>> CreateAsync(PersonalityRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Several, by their ids. People of one detail are worded in one call, so that they differ from each other. A model
    /// that does not answer costs no one their personality: they keep the ready-made words. Calls are logged in
    /// <paramref name="log"/>.
    /// </summary>
    Task<ResultBase<Dictionary<string, PersonalitySheet>>> CreateManyAsync(
        IReadOnlyList<PersonalityRequest> requests, List<GenerationLogEntry>? log = null, int caseAttempt = 0,
        IReadOnlyDictionary<string, PersonalitySheet>? reword = null, CancellationToken cancellationToken = default);
}

public sealed partial class PersonalityService(
    IContentStore content, IMysteryModel model, IOptions<MysteryOptions> options, ILogger<PersonalityService> logger) : IPersonalityService
{
    public const string StepName = "personality";

    /// <summary>The most people one call puts into words.</summary>
    public const int PeoplePerCall = 12;

    public async Task<ResultBase<PersonalitySheet>> CreateAsync(PersonalityRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PersonalitySheet>();
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            // A model needs something to answer by.
            request.Id = "person";
        }

        var made = await CreateManyAsync([request], cancellationToken: cancellationToken).ConfigureAwait(false);
        return made.Success ? ret.Ok(made.Result!.Values.Single()) : ret.Fail(made.ErrorMessage, made.ErrorCode);
    }

    public async Task<ResultBase<Dictionary<string, PersonalitySheet>>> CreateManyAsync(
        IReadOnlyList<PersonalityRequest> requests, List<GenerationLogEntry>? log = null, int caseAttempt = 0,
        IReadOnlyDictionary<string, PersonalitySheet>? reword = null, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Dictionary<string, PersonalitySheet>>();
        var sheets = new Dictionary<string, PersonalitySheet>(StringComparer.Ordinal);
        foreach (var request in requests)
        {
            if (!PersonalityDetails.All.Contains(request.Detail))
            {
                return ret.Fail($"Unknown detail '{request.Detail}'. There are: {string.Join(", ", PersonalityDetails.All)}.", ErrorCodes.Invalid);
            }

            if (reword?.GetValueOrDefault(request.Id) is { } same)
            {
                // The same person in better words: a copy, so that a model that fails leaves them as they were.
                sheets[request.Id] = JsonConvert.DeserializeObject<PersonalitySheet>(JsonConvert.SerializeObject(same))!;
                continue;
            }

            var rolled = PersonalityRoller.Roll(request);
            if (!rolled.Success)
            {
                return ret.Fail(request.Id.Length > 0 ? $"{request.Id}: {rolled.ErrorMessage}" : rolled.ErrorMessage, rolled.ErrorCode);
            }

            PersonalityWords.Write(rolled.Result!, request.AllowException);
            if (!sheets.TryAdd(request.Id, rolled.Result!))
            {
                return ret.Fail($"The id '{request.Id}' is asked for twice.", ErrorCodes.Invalid);
            }
        }

        foreach (var group in requests.Where(r => r.Detail != PersonalityDetails.Basic).GroupBy(r => r.Detail))
        {
            foreach (var people in group.Chunk(PeoplePerCall))
            {
                await WordAsync(group.Key, people, sheets, log, caseAttempt, cancellationToken).ConfigureAwait(false);
            }
        }

        return ret.Ok(sheets);
    }

    private async Task WordAsync(
        string detail, PersonalityRequest[] people, Dictionary<string, PersonalitySheet> sheets, List<GenerationLogEntry>? log, int caseAttempt, CancellationToken ct)
    {
        var o = options.Value;
        var pack = await content.GetPackAsync(o.SettingId, ct).ConfigureAwait(false);
        if (!pack.Success || pack.Result is null)
        {
            logger.LogWarning("Personalities keep their ready-made words, no content: {Error}", pack.ErrorMessage);
            return;
        }

        var full = detail == PersonalityDetails.Full;
        var system = PromptBuilder.System(pack.Result.Setting);
        var left = people.ToList();
        var problem = "";

        // Once more for those the first answer left out or left blank.
        for (var attempt = 0; attempt < 2 && left.Count > 0; attempt++)
        {
            var instruction = PromptBuilder.Fill(PromptBuilder.Template("personality"), new Dictionary<string, string>
            {
                ["people"] = PromptBuilder.Json(left.Select(p => Describe(p, sheets[p.Id]))),
            }) + problem;
            var entry = new GenerationLogEntry { CaseAttempt = caseAttempt, Step = StepName, Attempt = attempt, Kind = LogEntryKinds.Full, Instruction = instruction };
            log?.Add(entry);
            var reply = await model.GenerateAsync<PersonalityWordsOutput>(new ModelRequest
            {
                Step = StepName,
                Model = full || string.IsNullOrWhiteSpace(o.LightModel) ? o.CreativeModel : o.LightModel,
                Effort = full ? o.StandardEffort : o.LightEffort,
                MaxTokens = o.PatchMaxOutputTokens,
                System = system,
                Instruction = instruction,
                Cache = false,
            }, ct).ConfigureAwait(false);

            if (!reply.Success)
            {
                entry.Error = reply.ErrorMessage;
                if (reply.ErrorCode is ModelErrorCodes.BadOutput or ModelErrorCodes.Truncated)
                {
                    problem = $"\n\nYour last answer could not be read: {reply.ErrorMessage} Be shorter.";
                    continue;
                }

                break;
            }

            var answer = reply.Result!;
            entry.Model = answer.Model;
            entry.InputTokens = answer.InputTokens;
            entry.OutputTokens = answer.OutputTokens;
            entry.CacheReadTokens = answer.CacheReadTokens;
            entry.CacheWriteTokens = answer.CacheWriteTokens;
            entry.LatencyMs = answer.LatencyMs;
            entry.PrefixHash = answer.PrefixHash;
            entry.CostUsd = ModelPrices.Cost(answer.Model, answer.InputTokens, answer.CacheWriteTokens, answer.CacheReadTokens, answer.OutputTokens);
            entry.Output = answer.RawJson;

            foreach (var words in answer.Value.People)
            {
                var asked = left.Find(p => p.Id == words.Id);
                if (asked is not null && Complete(words, sheets[words.Id], detail))
                {
                    Apply(sheets[words.Id], words, detail);
                    left.Remove(asked);
                }
            }

            entry.Passed = left.Count == 0;
            problem = "\n\nThese were missing from your last answer, or had empty fields. Fill in every field.";
        }

        if (left.Count > 0)
        {
            logger.LogWarning("These keep their ready-made words: {People}", string.Join(", ", left.Select(p => p.Id)));
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        @"\b(died|dies|dead|death|killed|murder\w*|drown\w*|buried|burial|funeral|grave\w*|vanish\w*|disappear\w*|perish\w*|corpse|ghost\w*|haunt\w*|cursed?|(was|were|been) lost|lost (a|your|his|her|their) (father|mother|brother|sister|son|daughter|child|wife|husband))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Tragedy();

    private static object Describe(PersonalityRequest p, PersonalitySheet sheet) => new
    {
        id = p.Id,
        name = Or(p.Name),
        role = Or(p.Role),
        age = p.Age > 0 ? p.Age : (int?)null,
        gender = Or(p.Gender),
        occupation = Or(p.Occupation),
        rank = Or(p.Rank),
        about = Or(p.About),
        kind = sheet.Presets.Count == 0 ? null : sheet.Presets.Select(id => PersonalityPresets.Find(id)!.Description),
        habits = sheet.Habits.Count == 0 ? null : sheet.Habits,
        // In words as well as numbers: from bare scores the small model wrote a lively talker as slow and quiet.
        nature = Facets.All.Where(f => sheet.Facets[f.Id] != 3).ToDictionary(f => $"{f.Id} {sheet.Facets[f.Id]}", f => f.Phrase(sheet.Facets[f.Id])),
        // Only the large model words its own: the small one wrote it as a plain contradiction.
        exception = p.Detail != PersonalityDetails.Full || sheet.Exception is null || Facets.Find(sheet.Exception.Facet) is not { } turned ? null : new
        {
            usually = turned.Phrase(sheet.Facets[turned.Id]),
            butInOneSituation = turned.Phrase(sheet.Facets[turned.Id] >= 4 ? 2 : 4),
        },
    };

    private static string? Or(string text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static bool Complete(PersonalityWordsDraft w, PersonalitySheet sheet, string detail) =>
        new[] { w.Temperament, w.UnderPressure, w.WinsOver, w.ShutsDown, w.Speech, w.Lying }.All(t => !string.IsNullOrWhiteSpace(t))
        && w.Quirks.Exists(q => !string.IsNullOrWhiteSpace(q))
        && (detail != PersonalityDetails.Full || sheet.Exception is null || !string.IsNullOrWhiteSpace(w.ExceptionText));

    private static void Apply(PersonalitySheet sheet, PersonalityWordsDraft w, string detail)
    {
        sheet.Temperament = w.Temperament.Trim();
        sheet.UnderPressure = w.UnderPressure.Trim();
        sheet.WinsOver = w.WinsOver.Trim();
        sheet.ShutsDown = w.ShutsDown.Trim();
        sheet.Speech = w.Speech.Trim();
        sheet.Lying = w.Lying.Trim();
        sheet.Quirks = w.Quirks.Where(q => !string.IsNullOrWhiteSpace(q)).Select(q => q.Trim()).Take(3).ToList();
        sheet.SampleLines = w.SampleLines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).Take(3).ToList();
        // A tragedy made up in passing is a false clue; the ready-made exception of the same facet stays then.
        if (detail == PersonalityDetails.Full && sheet.Exception is not null && !Tragedy().IsMatch(w.ExceptionText!))
        {
            sheet.Exception.Text = w.ExceptionText!.Trim();
        }

        sheet.Detail = detail;
    }
}
