using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace NorseGames.Launcher;

/// <summary>
/// The shop's pictures: Assets/Products/{product id}.png, built into the launcher (Art/draw.py makes them). A product
/// without one shows the first letter of its name.
/// </summary>
public static class ProductPicture
{
    private static readonly ConcurrentDictionary<string, Bitmap?> Loaded = new();

    public static Bitmap? For(string productId) => Loaded.GetOrAdd(productId, Load);

    private static Bitmap? Load(string productId)
    {
        // The id comes from the store: only a plain one may name a file.
        if (productId.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')))
            return null;
        try
        {
            var uri = new Uri($"avares://{typeof(ProductPicture).Assembly.GetName().Name}/Assets/Products/{productId}.png");
            if (!AssetLoader.Exists(uri))
                return null;
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
