using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>One product of the store on a game's page: its name and price, and the button that buys it.</summary>
/// <param name="requiredName">What the player must own first and does not ("Vaesen", "The Dance of Dreams and ..."), or null.</param>
/// <param name="buy">Starts buying this product: shows the terms, then opens the payment page and waits for the payment.</param>
/// <param name="give">Starts buying it for somebody else.</param>
/// <param name="manage">For a subscription: opens the page where it is cancelled or its card changed.</param>
public partial class StoreItemViewModel(StoreProduct product, bool storeOpen, string? requiredName, Func<StoreItemViewModel, Task> buy,
    Func<StoreItemViewModel, Task>? manage = null, Func<StoreItemViewModel, Task>? give = null) : ObservableObject
{
    private CancellationTokenSource? _waiting;

    public StoreProduct Product => product;
    public string Id => product.Id;
    public string Name => product.Name;
    public bool IsOwned => product.Owned;

    /// <summary>Under the name: what it is, or what it needs first.</summary>
    public string Note { get; } = product.Owned ? Texts.T("In your library")
        : product.ComingSoon ? Texts.T("Coming soon")
        : requiredName is not null ? Texts.T("Needs {0}", requiredName)
        : Texts.T(product.Kind);

    public string Description => Texts.T(product.Description);
    public string PriceText => product.PriceText;
    public bool IsGame => product.Kind == "Game";
    public bool IsSubscription => product.Kind == "Subscription";

    /// <summary>The subscription's renewal was not paid.</summary>
    public bool IsPaymentNeeded => product.Subscription?.State == StoreSubscriptionState.PastDue;
    public bool IsSubscriptionActive => product is { Owned: true, Subscription.State: StoreSubscriptionState.Active };

    /// <summary>A subscriber's next date: when it renews, or when it ends.</summary>
    public string SubscriptionText
    {
        get
        {
            if (product.Subscription is not { } own)
                return "";
            if (IsPaymentNeeded)
                return Texts.T("The last payment did not go through. Change your card to go on.");
            if (own.PaidUntil is not { } until)
                return "";
            return Texts.T(own.Renews ? "Renews {0}" : "Ends {0}", Texts.Day(until));
        }
    }

    /// <summary>For a subscription: what is paid on top the first time. Empty when nothing is.</summary>
    public string CatchUpText => product.Offer?.CatchUpAmount is { } fee
        ? Texts.T("+ {0} once, to catch up on earlier mysteries", StoreProduct.Money(fee, product.Currency))
        : "";

    /// <summary>For a mystery a subscriber waits for: when they get it, so that nobody buys it without knowing.</summary>
    public string IncludedText => product is { Owned: false, IncludedFrom: { } from }
        ? Texts.T("In your subscription from {0}", Texts.Day(from))
        : "";

    /// <summary>Over the name on its card in the shop.</summary>
    public string KindText => Texts.Capitals(IsGame ? Texts.T("Base game") : IsSubscription ? Texts.T("Yearly subscription") : Texts.T(product.Kind));

    public Avalonia.Media.Imaging.Bitmap? Picture => ProductPicture.For(product.Id);

    /// <summary>Announced but not out: shown with its price, and cannot be bought.</summary>
    public bool IsComingSoon => product is { ComingSoon: true, Owned: false };

    /// <summary>The first letter of the name, for a product without a picture.</summary>
    public string Initial => product.Name.TrimStart().StartsWith("The ", StringComparison.OrdinalIgnoreCase) && product.Name.Trim().Length > 4
        ? product.Name.Trim()[4..5].ToUpperInvariant()
        : product.Name.Trim()[..Math.Min(1, product.Name.Trim().Length)].ToUpperInvariant();

    /// <summary>
    /// Something else has to be bought first. Also a mystery that is owned: a subscription can bring a follow-up to
    /// a mystery the player does not have.
    /// </summary>
    public bool IsLocked => requiredName is not null && !IsComingSoon;
    public string LockText => requiredName is null ? "" : product.Owned ? Texts.T("Needs {0} to play", requiredName) : Texts.T("Needs {0}", requiredName);

    public string BuyText { get; } = product.PriceText.Length > 0 ? Texts.T("Buy") + "  " + product.PriceText : Texts.T("Buy");

    /// <summary>The payment page is open in the browser and the launcher waits for the payment.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBuyVisible), nameof(CanGive))]
    [NotifyCanExecuteChangedFor(nameof(BuyCommand), nameof(GiveCommand))]
    private bool _isBuying;

    /// <summary>What is being paid for is a gift.</summary>
    public bool IsGiving { get; set; }

    /// <summary>Something good to know after buying ("Elsa has it now"), or empty.</summary>
    [ObservableProperty] private string _notice = "";

    /// <summary>It can be bought for somebody else, also by those who have it.</summary>
    public bool CanGive => give is not null && storeOpen && product.IsGiftable && !IsBuying;

    [RelayCommand(CanExecute = nameof(CanGive))]
    private Task GiveAsync() => give?.Invoke(this) ?? Task.CompletedTask;

    /// <summary>Why buying did not work, or empty.</summary>
    [ObservableProperty] private string _message = "";

    public bool CanBuy => !product.Owned && !product.ComingSoon && storeOpen && product.Amount is not null && requiredName is null && !IsBuying;

    public bool IsBuyVisible => !product.Owned && !product.ComingSoon && !IsBuying && requiredName is null;

    /// <summary>Cancelled when the player stops waiting.</summary>
    public CancellationToken BeginWaiting()
    {
        _waiting?.Dispose();
        _waiting = new CancellationTokenSource();
        return _waiting.Token;
    }

    [RelayCommand]
    private Task ManageAsync() => manage?.Invoke(this) ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanBuy))]
    private Task BuyAsync() => buy(this);

    /// <summary>Stops waiting for the payment. A payment made anyway is found the next time the store is read.</summary>
    [RelayCommand]
    private void CancelBuy() => _waiting?.Cancel();
}
