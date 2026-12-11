using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>A language the launcher speaks.</summary>
/// <param name="Code">As in a translation's file name and in the news: "sv".</param>
/// <param name="Name">What the language calls itself.</param>
/// <param name="Culture">How it writes dates and numbers.</param>
public sealed record Language(string Code, string Name, string Culture)
{
    public override string ToString() => Name;
}

/// <summary>
/// The launcher's texts in the player's language. English is written where it is used, and is the key:
/// <c>Texts.T("Friends")</c> gives what <c>Languages/sv.json</c> has for "Friends", or the English itself. The language
/// is set once, when the launcher opens; choosing another takes a restart.
/// </summary>
public static class Texts
{
    public static IReadOnlyList<Language> All { get; } =
    [
        new("en", "English", "en-GB"),
        new("sv", "Svenska", "sv-SE"),
        new("nb", "Norsk", "nb-NO"),
        new("da", "Dansk", "da-DK"),
        new("de", "Deutsch", "de-DE"),
    ];

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Read = new();
    private static IReadOnlyDictionary<string, string> _texts = new Dictionary<string, string>();

    public static Language Current { get; private set; } = All[0];

    /// <summary>For dates and numbers. English keeps the neutral forms it always had here.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    /// <summary>Speaks this language from now on.</summary>
    /// <param name="code">A language of <see cref="All"/>; empty follows the computer.</param>
    public static void Use(string? code)
    {
        Current = Find(code) ?? ForThisComputer();
        Culture = Current.Code == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(Current.Culture);
        _texts = Of(Current.Code);
    }

    public static Language? Find(string? code) => All.FirstOrDefault(language => language.Code == code);

    /// <summary>The computer's language where the launcher speaks it, else English.</summary>
    public static Language ForThisComputer() => For(CultureInfo.CurrentUICulture);

    public static Language For(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName is "no" or "nn" ? Find("nb")! : Find(culture.TwoLetterISOLanguageName) ?? All[0];

    /// <summary>A text in the player's language.</summary>
    public static string T(string english) => _texts.TryGetValue(english, out var text) && text.Length > 0 ? text : english;

    /// <summary>A text with something put into it, where it says {0}, {1}…</summary>
    public static string T(string english, params object?[] values) => string.Format(Culture, T(english), values);

    /// <summary>Capitals as the language writes them, for small headings.</summary>
    public static string Capitals(string text) => text.ToUpper(Culture);

    public static string Day(DateTimeOffset date) => date.ToLocalTime().ToString(Current.Code == "de" ? "d. MMMM yyyy" : "d MMMM yyyy", Culture);

    /// <summary>A language's translations, as they are built into the launcher.</summary>
    public static IReadOnlyDictionary<string, string> Of(string code) => Built(code);

    /// <summary>The countries by their two letters, in the language spoken now. Empty for English, which the system has.</summary>
    public static IReadOnlyDictionary<string, string> CountryNames() => Built("Countries." + Current.Code);

    private static IReadOnlyDictionary<string, string> Built(string code) => Read.GetOrAdd(code, static code =>
    {
        using var stream = typeof(Texts).Assembly.GetManifestResourceStream($"Languages.{code}.json");
        return stream is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });
}
