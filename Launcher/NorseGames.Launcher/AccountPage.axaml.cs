using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

public partial class AccountPage : UserControl
{
    public AccountPage() => InitializeComponent();

    private async void OnSaveDataClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AccountPageViewModel account || TopLevel.GetTopLevel(this) is not { } window || await account.GetDataAsync() is not { } data)
            return;
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Texts.T("Save your data"),
            SuggestedFileName = "norse-games-account.json",
            DefaultExtension = "json",
        });
        if (file is null)
            return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(data);
            account.Notice = Texts.T("Saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            account.Message = Texts.T("The file could not be written: {0}", error.Message);
        }
    }
}
