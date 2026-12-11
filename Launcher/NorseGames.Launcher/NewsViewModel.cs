using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>What is new in a game, or in the launcher: the card on the game's page, and the panel with everything.</summary>
/// <param name="id">The game's id, or <see cref="NewsService.Launcher"/>.</param>
/// <param name="open">Opens the panel with these news.</param>
public sealed partial class NewsViewModel(string id, string title, NewsService? service, Action<NewsViewModel> open) : ObservableObject
{
    private bool _hasPictures;

    /// <summary>"What's new in Vaesen".</summary>
    public string Title => title;

    public ObservableCollection<NewsEntryViewModel> Entries { get; } = [];

    /// <summary>The newest, for the card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNews))]
    private NewsEntryViewModel? _latest;

    public bool HasNews => Latest is not null;

    /// <summary>What was read last time, at once.</summary>
    public void ShowKept()
    {
        if (service is not null)
            Show(service.LoadCached(id));
    }

    /// <summary>Reads the news. When they cannot be read what is shown stays.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (service is null || await Task.Run(() => service.FetchAsync(id, ct), ct) is not { } entries)
            return;
        Show(entries);
        if (Latest is { } latest)
            await latest.LoadPictureAsync(service, ct);
        if (_hasPictures)
            await LoadPicturesAsync();
    }

    private void Show(IReadOnlyList<NewsEntry> entries)
    {
        // Rows with the same words stay, and their pictures with them.
        var rows = entries.Select(entry => Entries.FirstOrDefault(shown => shown.Shows(entry)) ?? new NewsEntryViewModel(entry)).ToList();
        FriendsViewModel.Update(Entries, rows);
        Latest = Entries.FirstOrDefault();
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        open(this);
        _hasPictures = true;
        await LoadPicturesAsync();
    }

    private async Task LoadPicturesAsync()
    {
        if (service is null)
            return;
        foreach (var entry in Entries.ToList())
            await entry.LoadPictureAsync(service, CancellationToken.None);
    }
}

/// <summary>One version's news, in the player's language.</summary>
public sealed partial class NewsEntryViewModel : ObservableObject
{
    private static readonly Lazy<Bitmap?> Default = new(() =>
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://NorseGamesLauncher/Assets/News/default.jpg"));
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    });

    private readonly NewsEntry _entry;
    private readonly NewsText _text;
    private bool _isLoaded;

    public NewsEntryViewModel(NewsEntry entry)
    {
        _entry = entry;
        _text = entry.In(Texts.Current.Code);
        _picture = Default.Value;
    }

    public string Title => _text.Title;
    public string Summary => _text.Summary;
    public IReadOnlyList<string> Items => _text.Items ?? [];
    public bool HasItems => Items.Count > 0;
    public string VersionOnly => Texts.T("Version {0}", _entry.Version);
    public string VersionText => VersionOnly + "  ·  " + Texts.Day(_entry.Published);

    /// <summary>The entry has a picture of its own. Without one the panel does not repeat the usual one at every version.</summary>
    public bool HasOwnPicture => _entry.Picture is not null;

    [ObservableProperty] private Bitmap? _picture;

    internal bool Shows(NewsEntry entry) =>
        _entry.Id == entry.Id && _entry.Picture == entry.Picture && _entry.Published == entry.Published
        && entry.In(Texts.Current.Code) is var other && other.Title == Title && other.Summary == Summary && (other.Items ?? []).SequenceEqual(Items);

    internal async Task LoadPictureAsync(NewsService service, CancellationToken ct)
    {
        if (_isLoaded || _entry.Picture is null)
            return;
        var bytes = await Task.Run(() => service.GetPictureAsync(_entry, ct), ct);
        if (bytes is null)
            return;
        _isLoaded = true;
        try
        {
            // No wider than it is shown on a dense screen, however big the picture on the host is.
            Picture = await Task.Run(() => Bitmap.DecodeToWidth(new MemoryStream(bytes), 1120), ct);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            LauncherLog.Write("A news picture cannot be shown", e);
        }
    }
}
