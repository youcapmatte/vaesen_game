using System.Collections.Concurrent;
using System.Text;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// The terms of purchase, one text file per version: Terms/purchase-{version}.txt, built into the assembly.
/// A purchase stores the version its buyer accepted, so a version that has been in use is never changed or removed:
/// new terms are a new file, and "Store:TermsVersion" says which one is in force.
/// </summary>
public static class PurchaseTerms
{
    private static readonly ConcurrentDictionary<string, string?> Texts = new(StringComparer.Ordinal);

    /// <summary>The text of a version, or null when there is no such version.</summary>
    public static string? Find(string version) => Texts.GetOrAdd(version, static v =>
    {
        using var stream = typeof(PurchaseTerms).Assembly.GetManifestResourceStream($"Terms/purchase-{v}.txt");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().ReplaceLineEndings("\n").Trim();
    });
}
