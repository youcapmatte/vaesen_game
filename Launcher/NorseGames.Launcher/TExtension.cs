using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using NorseGames.Launcher.Core;
using QRCoder;

namespace NorseGames.Launcher;

/// <summary>A text of the window in the player's language: <c>Text="{vm:T 'Friends'}"</c>.</summary>
public sealed class TExtension(string english) : MarkupExtension
{
    public override string ProvideValue(IServiceProvider serviceProvider) => Texts.T(english);
}

/// <summary>The square picture an authenticator app reads.</summary>
public static class SquareCode
{
    public static Bitmap Draw(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return new Bitmap(new MemoryStream(png.GetGraphic(6)));
    }
}
