using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher;

/// <summary>
/// The steps between Buy and the payment page. For a subscription, first what it includes and what it does not. Then
/// the price and the terms of purchase, which have to be accepted every time. The API stores the version that was
/// accepted with the purchase.
/// </summary>
/// <param name="mysteries">What a subscription says about each mystery that is out. Empty for everything else.</param>
/// <param name="pay">Opens the payment page for the product, with the accepted version of the terms.</param>
public partial class OrderViewModel(StoreItemViewModel item, StoreTerms terms, IReadOnlyList<OfferedMysteryViewModel> mysteries,
    Action close, Func<StoreItemViewModel, string, Task> pay) : ObservableObject
{
    private readonly long? _catchUp = item.Product.Offer?.CatchUpAmount;

    public StoreItemViewModel Item => item;
    public string Terms => terms.Text;
    public IReadOnlyList<OfferedMysteryViewModel> Mysteries => mysteries;

    /// <summary>What is paid now.</summary>
    public string PriceText => _catchUp is { } fee && item.Product.Amount is { } year
        ? StoreProduct.Money(year + fee, item.Product.Currency) + " today"
        : item.PriceText;

    /// <summary>For the subscription: that it renews, and at what price, said again right where it is agreed to.</summary>
    public string Note => !item.IsSubscription ? "You pay this once."
        : _catchUp is null ? "You pay this every year until you cancel."
        : $"then {item.PriceText} until you cancel";

    /// <summary>What today's price is made of, when it is not simply the yearly one.</summary>
    public string PriceParts => _catchUp is { } fee
        ? $"{StoreProduct.Money(item.Product.Amount, item.Product.Currency)} for the first year, and {StoreProduct.Money(fee, item.Product.Currency)} once to catch up on the mysteries you are missing."
        : "";

    /// <summary>When everything the player lacks is too new, catching up gives nothing at once: buying it is the better deal.</summary>
    public string Hint
    {
        get
        {
            if (_catchUp is not { } fee || mysteries.Any(m => m.State == StoreOfferState.Included))
                return "";
            var missing = mysteries.Where(m => m.State == StoreOfferState.Later).Select(m => m.Name).ToList();
            return missing.Count == 0 ? ""
                : $"If you buy {(missing.Count == 1 ? missing[0] : "the mysteries you are missing")} first, you do not pay the {StoreProduct.Money(fee, item.Product.Currency)}.";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTermsStep))]
    private bool _isIncludedStep = mysteries.Count > 0;

    public bool IsTermsStep => !IsIncludedStep;
    public bool HasIncludedStep => mysteries.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    private bool _isAccepted;

    [RelayCommand]
    private void ShowTerms() => IsIncludedStep = false;

    [RelayCommand]
    private void ShowIncluded() => IsIncludedStep = HasIncludedStep;

    [RelayCommand(CanExecute = nameof(IsAccepted))]
    private Task ContinueAsync()
    {
        close();
        return pay(item, terms.Version);
    }

    [RelayCommand]
    private void Cancel() => close();
}

/// <summary>A mystery in the subscription's list: a tick or a cross, and why.</summary>
/// <param name="afterMonths">How long after its release a mystery from before the subscription joins it.</param>
public sealed class OfferedMysteryViewModel(StoreItemViewModel mystery, StoreOfferedMystery offered, int afterMonths)
{
    public string Name => mystery.Name;
    public string Initial => mystery.Initial;
    public Avalonia.Media.Imaging.Bitmap? Picture => mystery.Picture;
    public StoreOfferState State => offered.State;

    /// <summary>The player has it, or gets it as soon as they subscribe.</summary>
    public bool IsIncluded => State is StoreOfferState.Owned or StoreOfferState.Included;

    public string StateText => State switch
    {
        StoreOfferState.Owned => "You own it",
        StoreOfferState.Included => "Included",
        StoreOfferState.Later => "Not included yet",
        _ => "Not included",
    };

    public string Why
    {
        get
        {
            var price = mystery.Product.PriceText;
            return State switch
            {
                StoreOfferState.Owned => "It is yours already.",
                StoreOfferState.Included => "You get it as soon as you subscribe.",
                StoreOfferState.Later => (offered.ReleasedAt is { } released ? $"Released {Day(released)}. " : "")
                    + $"New ones join after {afterMonths} months"
                    + (offered.IncludedFrom is { } from ? $": you get it on {Day(from)}" : "")
                    + (price.Length > 0 ? $", or buy it now for {price}." : "."),
                _ => price.Length > 0 ? $"It can be bought on its own for {price}." : "The subscription does not bring it.",
            };
        }
    }

    private static string Day(DateTimeOffset date) => date.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
}
