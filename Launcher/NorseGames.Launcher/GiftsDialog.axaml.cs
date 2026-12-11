using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public partial class GiftsDialog : UserControl
{
    public GiftsDialog() => InitializeComponent();

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GiftViewModel gift } || DataContext is not GiftsViewModel gifts
            || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        await clipboard.SetTextAsync(gift.Code);
        gifts.IsMessageBad = false;
        gifts.Message = Texts.T("The code is copied. Send it to whoever it is for.");
    }
}
