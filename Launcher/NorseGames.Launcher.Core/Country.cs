using System.Globalization;

namespace NorseGames.Launcher.Core;

/// <summary>A country a player can live in.</summary>
/// <param name="Code">ISO 3166 two-letter code ("SE").</param>
/// <param name="Name">Its name in English.</param>
public sealed record Country(string Code, string Name)
{
    /// <summary>Every country the system knows, by name.</summary>
    public static IReadOnlyList<Country> All { get; } = Load();

    /// <summary>The country this computer is set to, when it is one of <see cref="All"/>.</summary>
    public static Country? Here
    {
        get
        {
            try
            {
                var code = RegionInfo.CurrentRegion.TwoLetterISORegionName;
                return All.FirstOrDefault(country => country.Code == code);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    public override string ToString() => Name;

    private static List<Country> Load()
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                // Two letters only: the rest are areas ("World", "Latin America"), not countries.
                if (region.TwoLetterISORegionName is { Length: 2 } code && code.All(char.IsAsciiLetterUpper))
                    found.TryAdd(code, region.EnglishName);
            }
            catch (ArgumentException)
            {
            }
        }
        return [.. found.Select(pair => new Country(pair.Key, pair.Value)).OrderBy(country => country.Name, StringComparer.OrdinalIgnoreCase)];
    }
}
