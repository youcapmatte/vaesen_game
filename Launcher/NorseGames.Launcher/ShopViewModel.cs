using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The shop: one page for everything Norse Games sells, a section per game, narrowed to one game if the player wants.
/// What is on the shelves belongs to each game (<see cref="GameViewModel.ShowStore"/>).
/// </summary>
/// <param name="games">The launcher's games, in the order of its list.</param>
/// <param name="reload">Reads the store again.</param>
public partial class ShopViewModel(Func<IReadOnlyList<GameViewModel>> games, Func<Task> reload) : ObservableObject
{
    /// <summary>The id of the only game shown, or null for all. An id, because a game is made anew when its catalog entry changes.</summary>
    private string? _only;

    /// <summary>What can be bought first; games that are only announced come last.</summary>
    public ObservableCollection<ShopSectionViewModel> Sections { get; } = [];

    /// <summary>"All" and each game. Empty with a single game: there is nothing to choose.</summary>
    public ObservableCollection<ShopFilterViewModel> Filters { get; } = [];

    [ObservableProperty] private bool _hasFilters;

    /// <summary>What the player searches for: every word of it must be in a product's name, description, kind or game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearch))]
    [NotifyCanExecuteChangedFor(nameof(ClearSearchCommand))]
    private string _search = "";

    public bool HasSearch => Search.Length > 0;

    /// <summary>There are products to search among.</summary>
    [ObservableProperty] private bool _canSearch;

    /// <summary>Why a search shows nothing, or empty.</summary>
    [ObservableProperty] private string _noMatches = "";

    partial void OnSearchChanged(string value)
    {
        Arrange();
        Turned?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(HasSearch))]
    private void ClearSearch() => Search = "";

    /// <summary>There is something to show, or a reason why there is not.</summary>
    [ObservableProperty] private bool _isAvailable;

    /// <summary>The window shows the shop instead of a game.</summary>
    [ObservableProperty] private bool _isOpen;

    /// <summary>Why the shop is empty ("The shop cannot be reached right now."), or empty.</summary>
    [ObservableProperty] private string _notice = "";

    /// <summary>The shop shows its products but is not selling right now.</summary>
    [ObservableProperty] private bool _isClosed;

    /// <summary>Something shown can be bought, so the page says how paying works.</summary>
    [ObservableProperty] private bool _hasItemsForSale;

    /// <summary>Other products are in front of the player than before: the page begins at the top.</summary>
    public event Action? Turned;

    /// <summary>From the bar at the top: everything.</summary>
    [RelayCommand]
    private void Open() => OpenAt(null);

    /// <summary>Opens the shop at one game's products, or at everything.</summary>
    internal void OpenAt(string? gameId)
    {
        if (!IsAvailable)
            return;
        Search = "";
        IsOpen = true;
        Choose(gameId);
    }

    private void Choose(string? gameId)
    {
        _only = gameId;
        Arrange();
        Turned?.Invoke();
    }

    [RelayCommand]
    private Task RetryAsync() => reload();

    /// <summary>The games have been given what the store has for them.</summary>
    internal void Show(bool closed)
    {
        IsClosed = closed;
        Notice = "";
        Arrange();
        IsAvailable = CanSearch;
        if (!IsAvailable)
            IsOpen = false;
    }

    /// <summary>The store could not be read: what was shown stays, and a shop with nothing in it says why.</summary>
    internal void ShowUnavailable(string notice)
    {
        if (CanSearch)
            return;
        Notice = notice;
        IsAvailable = true;
    }

    /// <summary>Makes the sections and the filter match the games and what they have.</summary>
    internal void Arrange()
    {
        var sold = games().Where(game => game.HasStoreItems).OrderBy(game => !game.HasStoreItemsForSale).ToList();
        if (sold.All(game => game.Game.Id != _only))
            _only = null;

        List<(string? Id, string Name)> choices = sold.Count > 1 ? [(null, Texts.T("All")), .. sold.Select(game => ((string?)game.Game.Id, game.Name))] : [];
        if (!Filters.Select(filter => (filter.Id, filter.Name)).SequenceEqual(choices))
        {
            Filters.Clear();
            foreach (var (id, name) in choices)
                Filters.Add(new ShopFilterViewModel(id, name, Choose));
        }
        foreach (var filter in Filters)
            filter.IsSelected = filter.Id == _only;
        HasFilters = Filters.Count > 0;

        CanSearch = sold.Count > 0;
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var game in sold)
            game.ArrangeShelves(item => words.All(word => IsIn(word, item.Name) || IsIn(word, item.Description) || IsIn(word, item.KindText) || IsIn(word, game.Name)));

        // The heading is for telling games apart.
        var wanted = sold.Where(game => _only is null || game.Game.Id == _only).ToList();
        var shown = wanted.Where(game => game.ShopGames.Count + game.ShopSubscriptions.Count + game.ShopAddOns.Count > 0).ToList();
        FriendsViewModel.Update(Sections, shown.Select(game => new ShopSectionViewModel(game, wanted.Count > 1)).ToList());
        HasItemsForSale = shown.Any(game => game.HasStoreItemsForSale);
        NoMatches = words.Length > 0 && shown.Count == 0
            ? _only is null || wanted.Count == 0
                ? Texts.T("Nothing in the shop matches \u201c{0}\u201d.", Search.Trim())
                : Texts.T("Nothing for {0} matches \u201c{1}\u201d.", wanted[0].Name, Search.Trim())
            : "";
    }

    /// <summary>Whatever the case, and with or without accents: "nacken" finds "Näcken".</summary>
    private static bool IsIn(string word, string text) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}

/// <summary>One game's part of the shop.</summary>
public sealed record ShopSectionViewModel(GameViewModel Game, bool HasHeading);

/// <summary>One of the choices over the shop: all games, or one.</summary>
public sealed partial class ShopFilterViewModel(string? id, string name, Action<string?> choose) : ObservableObject
{
    public string? Id => id;
    public string Name => name;

    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Choose() => choose(id);
}
