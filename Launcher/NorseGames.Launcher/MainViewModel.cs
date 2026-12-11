using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The launcher itself: the list of games, which one is shown, the launcher's own settings and its own updates.
/// What happens to a game is in its <see cref="GameViewModel"/>.
/// </summary>
/// <param name="createLauncherUpdater">Gives the updater for the launcher itself, or null when it cannot update (a development build).</param>
/// <param name="installAndRestart">Puts the downloaded launcher in place, starts it and closes this one.</param>
/// <param name="games">The games to list when the launcher opens: the catalog as it was last read.</param>
/// <param name="account">The player's Norse Games account; without one the launcher has no account area.</param>
/// <param name="store">The store; without one, or signed out, no game page shows anything to buy.</param>
/// <param name="openBrowser">Opens the payment page in the player's browser.</param>
/// <param name="friends">The friends list; without one, or signed out, there is no friends panel.</param>
/// <param name="idle">How long the computer has been untouched, or null when it cannot tell: makes the player away to their friends.</param>
/// <param name="fetchGames">Reads the catalog from the update host; null from it means the host has none.</param>
public partial class MainViewModel : ObservableObject
{
    private readonly LauncherSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<LauncherUpdater?>? _createLauncherUpdater;
    private readonly Action<LauncherUpdater>? _installAndRestart;
    private readonly ISubscriptionService _subscriptions;
    private readonly Func<CancellationToken, Task<IReadOnlyList<GameDefinition>?>>? _fetchGames;
    private readonly AccountService? _account;
    private readonly IStoreClient? _store;
    private readonly Action<Uri>? _openBrowser;
    private CancellationTokenSource? _signIn;

    /// <summary>How often the launcher asks whether the payment has been made, and for how long.</summary>
    public TimeSpan PaymentPollInterval { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan PaymentTimeout { get; init; } = TimeSpan.FromMinutes(30);

    public MainViewModel(
        LauncherSettings settings,
        ISubscriptionService subscriptions,
        Action saveSettings,
        Func<LauncherUpdater?>? createLauncherUpdater = null,
        Action<LauncherUpdater>? installAndRestart = null,
        IReadOnlyList<GameDefinition>? games = null,
        Func<CancellationToken, Task<IReadOnlyList<GameDefinition>?>>? fetchGames = null,
        AccountService? account = null,
        IStoreClient? store = null,
        Action<Uri>? openBrowser = null,
        IFriendsClient? friends = null,
        Func<TimeSpan?>? idle = null,
        Action<LauncherSound>? play = null)
    {
        _store = store;
        _openBrowser = openBrowser;
        _account = account is { IsConfigured: true } ? account : null;
        _subscriptions = subscriptions;
        _fetchGames = fetchGames;
        _settings = settings;
        _saveSettings = saveSettings;
        _createLauncherUpdater = createLauncherUpdater;
        _installAndRestart = installAndRestart;
        _updateUrl = settings.UpdateUrl;
        _desktopNotifications = settings.DesktopNotifications;
        _sounds = settings.Sounds;

        Games = [.. (games ?? LegacyVaesenLauncher.Catalog.GamesFor(GamePlatform.Current)).Select(CreateGame)];
        if (Games.Count == 0)
            throw new ArgumentException("The launcher needs at least one game.", nameof(games));
        Shop = new ShopViewModel(() => Games, LoadStoreAsync);
        _selectedGame = Games.FirstOrDefault(game => game.Game.Id == settings.SelectedGame) ?? Games[0];
        if (_account is not null && friends is not null)
            Friends = new FriendsViewModel(friends, idle ?? (() => null),
                () => Games.FirstOrDefault(game => game.State == GameState.Running)?.Game.Id,
                id => Games.FirstOrDefault(game => game.Game.Id == id)?.Name,
                sound =>
                {
                    if (_settings.Sounds)
                        play?.Invoke(sound);
                });
        if (Friends is not null)
            Friends.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(FriendsViewModel.NorseId))
                    return;
                OnPropertyChanged(nameof(AccountLabel));
                OnPropertyChanged(nameof(AccountInitial));
            };
    }

    private GameViewModel CreateGame(GameDefinition game) =>
        new(game, _settings, _subscriptions, _saveSettings) { OpenShop = id => Shop.OpenAt(id) };

    /// <summary>Everything that is sold, for all games.</summary>
    public ShopViewModel Shop { get; }

    /// <summary>The player's friends, or null when the launcher does not know where to ask.</summary>
    public FriendsViewModel? Friends { get; }

    public ObservableCollection<GameViewModel> Games { get; }

    /// <summary>The game whose page is shown. Never null: the list does not let go of its selection.</summary>
    [ObservableProperty] private GameViewModel _selectedGame;

    /// <summary>The launcher is replacing itself with a newer one; nothing else happens meanwhile.</summary>
    [ObservableProperty] private bool _isUpdatingLauncher;
    [ObservableProperty] private string _launcherStatusText = "";
    [ObservableProperty] private string _launcherDetailText = "";
    [ObservableProperty] private double _launcherProgressPercent;
    [ObservableProperty] private bool _isLauncherProgressIndeterminate;

    [ObservableProperty] private bool _isSettingsOpen;

    /// <summary>The launcher knows where to sign in: the account area is shown.</summary>
    public bool IsAccountAvailable => _account is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    private bool _isSignedIn;

    /// <summary>A form has been sent and the launcher waits for the sign-in service's answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccountFormIdle))]
    private bool _isSigningIn;

    public bool IsSignedOut => IsAccountAvailable && !IsSignedIn;

    /// <summary>Which of the account forms is open over the window.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccountFormOpen), nameof(IsSignInForm), nameof(IsSignUpForm), nameof(IsResetForm), nameof(IsResetSent),
        nameof(IsEmailAsked), nameof(IsPasswordAsked), nameof(AccountFormTitle), nameof(AccountFormIntro), nameof(AccountFormSubmitText))]
    private AccountFormKind _accountForm;

    public bool IsAccountFormOpen => AccountForm != AccountFormKind.None;
    public bool IsAccountFormIdle => !IsSigningIn;
    public bool IsSignInForm => AccountForm == AccountFormKind.SignIn;
    public bool IsSignUpForm => AccountForm == AccountFormKind.SignUp;
    public bool IsResetForm => AccountForm == AccountFormKind.Reset;
    public bool IsResetSent => AccountForm == AccountFormKind.ResetSent;
    public bool IsEmailAsked => AccountForm is AccountFormKind.SignIn or AccountFormKind.SignUp or AccountFormKind.Reset;
    public bool IsPasswordAsked => AccountForm is AccountFormKind.SignIn or AccountFormKind.SignUp;

    public string AccountFormTitle => AccountForm switch
    {
        AccountFormKind.SignUp => "Create your account",
        AccountFormKind.Reset => "Reset your password",
        AccountFormKind.ResetSent => "Check your mail",
        _ => "Sign in",
    };

    public string AccountFormIntro => AccountForm switch
    {
        AccountFormKind.SignUp => "One Norse Games account for the launcher and every game.",
        AccountFormKind.Reset => "Enter the e-mail address of your account and we send you a link to choose a new password.",
        AccountFormKind.ResetSent => "If " + FormEmail.Trim() + " has an account, a mail with a link to choose a new password is on its way. It can take a few minutes; look in the junk folder too.",
        _ => "With your Norse Games account.",
    };

    public string AccountFormSubmitText => AccountForm switch
    {
        AccountFormKind.SignUp => "Create account",
        AccountFormKind.Reset => "Send the link",
        AccountFormKind.ResetSent => "Back to sign in",
        _ => "Sign in",
    };

    [ObservableProperty] private string _formFirstName = "";
    [ObservableProperty] private string _formLastName = "";
    [ObservableProperty] private string _formEmail = "";
    [ObservableProperty] private Country? _formCountry;
    [ObservableProperty] private string _formPassword = "";
    [ObservableProperty] private string _formPasswordAgain = "";
    /// <summary>Why the form was not accepted, or empty.</summary>
    [ObservableProperty] private string _formMessage = "";

    public IReadOnlyList<Country> Countries => Country.All;

    /// <summary>Something for the signed-in player to know (a mail to open), or empty.</summary>
    [ObservableProperty] private string _accountNotice = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountLabel), nameof(AccountInitial))]
    private string _accountName = "";

    /// <summary>On the account button: the NorseID, which is what friends see, or the name until that is known.</summary>
    public string AccountLabel => Friends is { NorseId.Length: > 0 } friends ? friends.NorseId : AccountName;
    public string AccountInitial => AccountLabel.Length > 0 ? AccountLabel[..1].ToUpperInvariant() : "";
    [ObservableProperty] private string _accountEmail = "";
    /// <summary>Why signing in did not work, or empty.</summary>
    [ObservableProperty] private string _accountMessage = "";
    [ObservableProperty] private string _updateUrl;
    /// <summary>The tick in the settings; <see cref="ShowsOnDesktop"/> is what is in force.</summary>
    [ObservableProperty] private bool _desktopNotifications;
    /// <summary>The switch in the settings; counts when it is saved.</summary>
    [ObservableProperty] private bool _sounds;

    /// <summary>Others may ask the player to be friends. Kept by the API with their account, not on this computer.</summary>
    [ObservableProperty] private bool _usersCanAdd = true;
    /// <summary>Signed in, and what counts now was known when the settings were opened.</summary>
    [ObservableProperty] private bool _canChooseUsersCanAdd;
    /// <summary>Why the settings could not be saved.</summary>
    [ObservableProperty] private string _settingsMessage = "";

    /// <summary>What is new shows in the corner of the screen when the launcher is not in front.</summary>
    public bool ShowsOnDesktop => _settings.DesktopNotifications;

    /// <summary>The running launcher's version, as major.minor.patch.</summary>
    public static Version LauncherVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    public string LauncherVersionText { get; } = "Launcher " + LauncherVersion;

    partial void OnSelectedGameChanged(GameViewModel? oldValue, GameViewModel newValue)
    {
        // The list clears its selection for a moment when it is rebuilt; the page keeps the game it had.
        if (newValue is null)
        {
            SelectedGame = oldValue ?? Games[0];
            return;
        }
        // Another game was chosen; the same one made anew from the catalog leaves the shop open.
        if (oldValue?.Game.Id != newValue.Game.Id)
            ShowGame();
        if (_settings.SelectedGame == newValue.Game.Id)
            return;
        _settings.SelectedGame = newValue.Game.Id;
        try
        {
            _saveSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Which game was open last is not worth an error.
        }
    }

    /// <summary>Back from the shop to the selected game's page.</summary>
    [RelayCommand]
    private void ShowGame() => Shop.IsOpen = false;

    /// <summary>What the launcher does when it opens: updates itself if a newer launcher is out, then looks at the games.</summary>
    public async Task StartAsync()
    {
        if (await UpdateLauncherAsync())
            return;
        var restore = RestoreAccountAsync();
        // The games it already knows first: the player sees those at once, and a game is only replaced when idle.
        await RefreshAsync();
        var added = await UpdateGamesAsync();
        await Task.WhenAll(added.Select(game => game.RefreshAsync()));
        await restore;
        if (added.Count > 0)
            await LoadStoreAsync();
    }

    /// <summary>Signs in again as whoever was signed in when the launcher closed.</summary>
    public async Task RestoreAccountAsync()
    {
        if (_account is null)
            return;
        try
        {
            Show(await Task.Run(() => _account.RestoreAsync()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A keyring that cannot be read: the player signs in again.
        }
        await LoadStoreAsync();
    }

    private void Show(Account? account)
    {
        AccountName = account?.DisplayName ?? "";
        // Under the name only when it says something the name does not.
        AccountEmail = account is not null && account.Email != account.DisplayName ? account.Email : "";
        IsSignedIn = account is not null;
        if (account is null)
        {
            Order = null;
            ShowStore(null);
            Friends?.Stop();
        }
        else
        {
            Friends?.Start();
        }
    }

    /// <summary>Reads the store as the signed-in player and shows each game its products. Signed out, or unreachable: nothing to buy.</summary>
    public async Task LoadStoreAsync()
    {
        if (_store is null || !IsSignedIn)
        {
            ShowStore(null);
            return;
        }
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            ShowStore(await Task.Run(() => _store.GetAsync(token), token));
        }
        catch (StoreException e) when (e.Code == StoreException.SignedOut)
        {
            ShowStore(null);
        }
        catch (Exception e) when (e is StoreException or OperationCanceledException)
        {
            // What was shown stays: a store that cannot be read for a moment has not changed what the player owns.
            // A shop with nothing shown yet says so, instead of looking as if there were none.
            Shop.ShowUnavailable("The shop cannot be reached right now.");
        }
    }

    private void ShowStore(StoreListing? listing)
    {
        foreach (var game in Games)
        {
            // A purchase the player is in the middle of keeps its row, so the wait is not lost from sight.
            var waiting = game.StoreItems.Where(item => item.IsBuying).ToList();
            game.ShowStore((listing?.Products ?? []).Where(product => product.GameId == game.Game.Id).Select(product =>
                waiting.FirstOrDefault(item => item.Id == product.Id && !product.Owned)
                ?? new StoreItemViewModel(product, listing!.Open, RequiredName(listing, product), BuyAsync, ManageAsync)));
        }
        Shop.Show(closed: listing is { Open: false });
    }

    /// <summary>What the player must own first and does not: "A", "A and B", "A, B and C". Null when nothing is missing.</summary>
    private static string? RequiredName(StoreListing listing, StoreProduct product)
    {
        var missing = product.Requires
            .Select(id => (Id: id, Product: listing.Products.FirstOrDefault(other => other.Id == id)))
            .Where(required => required.Product is not { Owned: true })
            .ToList();
        // Without the game itself, the game is what to buy now; the mysteries it also needs come after.
        if (missing.FirstOrDefault(required => required.Product?.Kind == "Game") is { Product: { } game })
            return game.Name;
        var names = missing.Select(required => required.Product?.Name ?? required.Id).ToList();
        return names.Count switch
        {
            0 => null,
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }

    private bool _isManaging;

    /// <summary>Opens the page where the player cancels their subscription or changes card.</summary>
    private async Task ManageAsync(StoreItemViewModel item)
    {
        if (_store is null || _openBrowser is null)
            return;
        item.Message = "";
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            _openBrowser(await Task.Run(() => _store.OpenSubscriptionPageAsync(token), token));
            _isManaging = true;
        }
        catch (StoreException e)
        {
            item.Message = e.Message;
        }
        catch (OperationCanceledException)
        {
            item.Message = "The store cannot be reached right now.";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            item.Message = "The browser could not be opened.";
        }
    }

    /// <summary>The player came back to the launcher's window: after managing the subscription, shows how it stands now.</summary>
    public Task ReturnedAsync()
    {
        if (!_isManaging)
            return Task.CompletedTask;
        _isManaging = false;
        return LoadStoreAsync();
    }

    /// <summary>The purchase the player is asked to accept the terms for, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOrderOpen))]
    private OrderViewModel? _order;

    public bool IsOrderOpen => Order is not null;

    /// <summary>Shows what is to be bought and the terms of purchase. Accepting them goes on to <see cref="PayAsync"/>.</summary>
    private async Task BuyAsync(StoreItemViewModel item)
    {
        if (_store is null || _openBrowser is null || item.IsBuying)
            return;
        item.Message = "";
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            var terms = await Task.Run(() => _store.GetTermsAsync(token), token);
            if (IsSignedIn)
                Order = new OrderViewModel(item, terms, OfferedMysteries(item), () => Order = null, PayAsync);
        }
        catch (StoreException e)
        {
            item.Message = e.Message;
        }
        catch (OperationCanceledException)
        {
            item.Message = "The store cannot be reached right now.";
        }
    }

    /// <summary>What a subscription brings of the mysteries that are out, with the names and prices the shop shows.</summary>
    private List<OfferedMysteryViewModel> OfferedMysteries(StoreItemViewModel item)
    {
        if (item.Product.Offer is not { } offer)
            return [];
        var shown = Games.SelectMany(game => game.StoreItems).ToList();
        return offer.Mysteries
            .Select(offered => (Offered: offered, Mystery: shown.FirstOrDefault(other => other.Id == offered.ProductId)))
            .Where(pair => pair.Mystery is not null)
            .Select(pair => new OfferedMysteryViewModel(pair.Mystery!, pair.Offered, offer.CatchUpAfterMonths))
            // What is not included comes first: in a long list it must not be out of sight. What is owned matters least.
            .OrderBy(mystery => mystery.State switch { StoreOfferState.NotIncluded or StoreOfferState.Later => 0, StoreOfferState.Included => 1, _ => 2 })
            .ToList();
    }

    /// <summary>Opens the payment page for a product and waits until the store has seen the payment.</summary>
    private async Task PayAsync(StoreItemViewModel item, string acceptedTerms)
    {
        if (_store is null || _openBrowser is null || item.IsBuying)
            return;
        item.Message = "";
        item.IsBuying = true;
        var token = item.BeginWaiting();
        try
        {
            var checkout = await Task.Run(() => _store.StartCheckoutAsync(item.Id, acceptedTerms, token), token);
            _openBrowser(checkout.Url);
            var until = DateTime.UtcNow + PaymentTimeout;
            while (true)
            {
                await Task.Delay(PaymentPollInterval, token);
                PurchaseState state;
                try
                {
                    state = await Task.Run(() => _store.ConfirmAsync(checkout.PurchaseId, token), token);
                }
                catch (StoreException e) when (e.Code is null)
                {
                    // The store could not be reached this once: ask again.
                    state = PurchaseState.Pending;
                }
                if (state == PurchaseState.Paid)
                    break;
                if (state != PurchaseState.Pending)
                {
                    item.Message = "The payment page closed without a payment.";
                    break;
                }
                if (DateTime.UtcNow > until)
                {
                    item.Message = "No payment was seen. If you did pay, it shows here the next time the launcher opens.";
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (StoreException e)
        {
            item.Message = e.Code == StoreException.AlreadyOwned ? "" : e.Message;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            item.Message = "The browser could not be opened.";
        }
        finally
        {
            item.IsBuying = false;
        }
        await LoadStoreAsync();
    }

    [RelayCommand]
    private void ShowSignIn() => OpenAccountForm(AccountFormKind.SignIn);

    [RelayCommand]
    private void ShowSignUp() => OpenAccountForm(AccountFormKind.SignUp);

    [RelayCommand]
    private void ShowReset() => OpenAccountForm(AccountFormKind.Reset);

    /// <summary>Opens a form, or goes from one to another keeping the address typed so far. Passwords never carry over.</summary>
    private void OpenAccountForm(AccountFormKind form)
    {
        if (_account is null || IsSigningIn || IsSignedIn)
            return;
        FormPassword = "";
        FormPasswordAgain = "";
        FormMessage = "";
        AccountMessage = "";
        AccountNotice = "";
        if (form == AccountFormKind.SignUp)
            FormCountry ??= Country.Here;
        AccountForm = form;
    }

    /// <summary>Closes the form, stopping what it was waiting for.</summary>
    [RelayCommand]
    private void CloseAccountForm()
    {
        _signIn?.Cancel();
        FormPassword = "";
        FormPasswordAgain = "";
        FormMessage = "";
        AccountForm = AccountFormKind.None;
    }

    /// <summary>The form's button: signs in, makes the account, or asks for the mail with the link.</summary>
    [RelayCommand]
    private async Task SubmitAccountFormAsync()
    {
        if (_account is null || IsSigningIn || AccountForm is AccountFormKind.None)
            return;
        var form = AccountForm;
        if (form == AccountFormKind.ResetSent)
        {
            OpenAccountForm(AccountFormKind.SignIn);
            return;
        }
        if (form == AccountFormKind.SignUp && FormPassword != FormPasswordAgain)
        {
            FormMessage = "The two passwords are not the same.";
            return;
        }

        FormMessage = "";
        IsSigningIn = true;
        using var work = _signIn = new CancellationTokenSource();
        var token = work.Token;
        var email = FormEmail.Trim();
        var password = FormPassword;
        var details = new NewAccount(FormFirstName, FormLastName, email, FormCountry?.Code ?? "", password);
        try
        {
            switch (form)
            {
                case AccountFormKind.SignIn:
                    Show(await Task.Run(() => _account.SignInWithPasswordAsync(email, password, token), token));
                    break;
                case AccountFormKind.SignUp:
                    Show(await Task.Run(() => _account.SignUpAsync(details, token), token));
                    AccountNotice = "We sent a mail to " + email + ". Open it to confirm your address.";
                    break;
                case AccountFormKind.Reset:
                    await Task.Run(() => _account.RequestPasswordResetAsync(email, token), token);
                    AccountForm = AccountFormKind.ResetSent;
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (SignInException e)
        {
            // Still on the form it was sent from: the player may have closed it meanwhile.
            if (AccountForm == form)
                FormMessage = e.Message;
        }
        finally
        {
            _signIn = null;
            IsSigningIn = false;
        }

        if (!IsSignedIn)
            return;
        FormPassword = "";
        FormPasswordAgain = "";
        FormFirstName = "";
        FormLastName = "";
        AccountForm = AccountFormKind.None;
        await LoadStoreAsync();
    }

    [RelayCommand]
    private async Task SignOutAsync()
    {
        if (_account is null)
            return;
        Show(null);
        AccountMessage = "";
        AccountNotice = "";
        // While the launcher still has the sign-in to say it with.
        if (Friends is not null)
            await Friends.LeaveAsync();
        await Task.Run(() => _account.SignOutAsync());
    }

    /// <summary>The window is closing: friends see the player go at once.</summary>
    public Task CloseAsync()
    {
        if (Friends is not { IsAvailable: true } friends)
            return Task.CompletedTask;
        friends.Stop();
        return friends.LeaveAsync();
    }

    /// <summary>
    /// Reads the catalog and makes the list match it: new games come in, games that are gone leave, and a game whose
    /// entry changed is shown anew. A game that is busy (downloading, running) is left as it is until the launcher
    /// opens next. Gives the games that are new in the list. When the catalog cannot be read the list stays.
    /// </summary>
    public async Task<IReadOnlyList<GameViewModel>> UpdateGamesAsync()
    {
        if (_fetchGames is null)
            return [];
        IReadOnlyList<GameDefinition>? wanted;
        try
        {
            using var work = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = work.Token;
            wanted = await Task.Run(() => _fetchGames(token), token);
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or UriFormatException)
        {
            return [];
        }
        // A catalog without games would leave nothing to show: more likely a mistake on the host than the truth.
        if (wanted is null || wanted.Count == 0)
            return [];

        var added = new List<GameViewModel>();
        var selectedId = SelectedGame.Game.Id;
        var result = new List<GameViewModel>();
        foreach (var definition in wanted)
        {
            var existing = Games.FirstOrDefault(game => game.Game.Id == definition.Id);
            // Where a game stands in the list is the list's business: its page stays as it is.
            if (existing is not null && ((existing.Game with { SortOrder = definition.SortOrder }).Equals(definition) || !existing.IsIdle))
            {
                result.Add(existing);
                continue;
            }
            var created = CreateGame(definition);
            result.Add(created);
            added.Add(created);
        }
        // Busy games that left the catalog stay until they are done.
        result.AddRange(Games.Where(game => !game.IsIdle && result.All(kept => kept.Game.Id != game.Game.Id)));
        if (result.SequenceEqual(Games))
            return [];

        // The selection moves to the list as it will be before the old entries go.
        foreach (var game in result.Where(game => !Games.Contains(game)))
            Games.Add(game);
        SelectedGame = result.FirstOrDefault(game => game.Game.Id == selectedId) ?? result[0];
        foreach (var game in Games.Where(game => !result.Contains(game)).ToList())
            Games.Remove(game);
        for (var index = 0; index < result.Count; index++)
        {
            var at = Games.IndexOf(result[index]);
            if (at != index)
                Games.Move(at, index);
        }
        Shop.Arrange();
        return added;
    }

    /// <summary>Looks at every game again.</summary>
    public Task RefreshAsync() => Task.WhenAll(Games.Select(game => game.RefreshAsync()));

    /// <summary>Replaces the launcher with a newer one and restarts it. False when there was nothing to do or it did not work.</summary>
    private async Task<bool> UpdateLauncherAsync()
    {
        if (_createLauncherUpdater is null || _installAndRestart is null)
            return false;
        using var work = new CancellationTokenSource();
        var token = work.Token;
        try
        {
            var updater = _createLauncherUpdater();
            if (updater is null)
                return false;
            updater.CleanUp();
            var update = await Task.Run(() => updater.CheckAsync(token), token);
            if (update is null)
                return false;

            LauncherStatusText = $"Updating the launcher to {update.Version}…";
            LauncherDetailText = "";
            LauncherProgressPercent = 0;
            IsLauncherProgressIndeterminate = false;
            IsUpdatingLauncher = true;
            var progress = new Progress<UpdateProgress>(p =>
            {
                LauncherProgressPercent = p.BytesTotal == 0 ? 0 : 100.0 * p.BytesDone / p.BytesTotal;
                LauncherDetailText = $"{ByteSize.Format(p.BytesDone)} of {ByteSize.Format(p.BytesTotal)}";
            });
            await Task.Run(() => updater.DownloadAsync(update, progress, token), token);

            LauncherStatusText = "Restarting the launcher…";
            LauncherDetailText = "";
            IsLauncherProgressIndeterminate = true;
            _installAndRestart(updater);
            return true;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException or InvalidDataException
                                      or UnauthorizedAccessException or UriFormatException or InvalidOperationException
                                      or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
        {
            // The launcher that is running still works: carry on with it and try again next time it opens.
            IsUpdatingLauncher = false;
            return false;
        }
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        UpdateUrl = _settings.UpdateUrl;
        DesktopNotifications = _settings.DesktopNotifications;
        Sounds = _settings.Sounds;
        CanChooseUsersCanAdd = Friends is { IsLoaded: true };
        UsersCanAdd = Friends?.UsersCanAdd ?? true;
        SettingsMessage = "";
        IsSettingsOpen = !IsSettingsOpen;
    }

    /// <summary>Saves the launcher's own settings. Games that are busy keep going with the server they started on.</summary>
    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        _settings.UpdateUrl = UpdateUrl.Trim();
        _settings.DesktopNotifications = DesktopNotifications;
        _settings.Sounds = Sounds;
        _saveSettings();
        SettingsMessage = "";
        if (CanChooseUsersCanAdd && Friends is { IsLoaded: true } friends && friends.UsersCanAdd != UsersCanAdd
            && !await friends.SaveUsersCanAddAsync(UsersCanAdd))
        {
            // The rest is saved. The panel stays open, so the player sees this is not and can try again.
            SettingsMessage = friends.Message;
            return;
        }
        IsSettingsOpen = false;
        await Task.WhenAll(Games.Select(game => game.RefreshIfIdleAsync()));
    }
}

/// <summary>The account forms the launcher shows over its window.</summary>
public enum AccountFormKind
{
    None,
    SignIn,
    SignUp,
    /// <summary>Asking for the mail with a link to choose a new password.</summary>
    Reset,
    /// <summary>The mail has been asked for.</summary>
    ResetSent,
}
