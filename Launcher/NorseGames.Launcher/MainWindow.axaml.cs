using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace NorseGames.Launcher;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel launcher)
                launcher.PropertyChanged += OnLauncherChanged;
        };
        // Back from the browser, perhaps from a page where the subscription was changed.
        Activated += async (_, _) =>
        {
            if (DataContext is MainViewModel launcher)
                await launcher.ReturnedAsync();
        };
    }

    /// <summary>A form that opens is ready to type in: the cursor is in its first box that is still empty.</summary>
    private void OnLauncherChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.AccountForm) || sender is not MainViewModel launcher)
            return;
        var box = launcher.AccountForm switch
        {
            AccountFormKind.SignUp => FirstNameBox,
            AccountFormKind.SignIn when launcher.FormEmail.Length > 0 => PasswordBox,
            AccountFormKind.SignIn or AccountFormKind.Reset => EmailBox,
            _ => null,
        };
        if (box is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus());
    }

    private async void OnBrowseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel { SelectedGame: var game })
            return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where to install " + game.Name,
            AllowMultiple = false,
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (path is not null)
            game.InstallDirectory = path;
    }
}
