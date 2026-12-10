using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NorseGames.Launcher;

/// <summary>
/// A small window in the corner of the screen that says what the player would see if the launcher were in front.
/// It never takes the keyboard from what they are doing, and goes when the line it shows does.
/// </summary>
public partial class NotificationWindow : Window
{
    private readonly Action _open;

    public NotificationWindow() : this(() => { })
    {
    }

    /// <param name="open">Brings the launcher to the front, showing what this is about.</param>
    public NotificationWindow(Action open)
    {
        _open = open;
        InitializeComponent();
        // Its height is known once it is laid out, and changes with the text.
        Opened += (_, _) => MoveToCorner();
        SizeChanged += (_, _) => MoveToCorner();
    }

    /// <summary>The lower right corner of the first screen, clear of the taskbar.</summary>
    private void MoveToCorner()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen)
            return;
        const int margin = 16;
        var size = PixelSize.FromSize(ClientSize, screen.Scaling);
        var edge = (int)(margin * screen.Scaling);
        Position = new PixelPoint(screen.WorkingArea.Right - size.Width - edge, screen.WorkingArea.Bottom - size.Height - edge);
    }

    private void OnOpenClick(object? sender, RoutedEventArgs e) => _open();
}
