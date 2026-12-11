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
/// <param name="receivers">Who a gift can be for. Empty when the player buys for themself.</param>
/// <param name="pay">Opens the payment page for the product, with the accepted version of the terms and who a gift is for.</param>
public partial class OrderViewModel(StoreItemViewModel item, StoreTerms terms, IReadOnlyList<OfferedMysteryViewModel> mysteries,
    IReadOnlyList<GiftReceiver> receivers, Action close, Func<StoreItemViewModel, string, GiftReceiver?, Task> pay) : ObservableObject
{
    public bool IsGift => receivers.Count > 0;
    public IReadOnlyList<GiftReceiver> Receivers => receivers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReceiverNote))]
    private GiftReceiver? _receiver = receivers.Count > 0 ? receivers[0] : null;

    public string ReceiverNote => Receiver?.AccountId is null
        ? Texts.T("You get a code to give away. It is under Codes and gifts in the shop, until somebody has used it.")
        : Texts.T("It is in their library as soon as you have paid, and the launcher tells them it is from you.");

    private readonly long? _catchUp = item.Product.Offer?.CatchUpAmount;

    public StoreItemViewModel Item => item;
    public string Terms => terms.Text;
    public IReadOnlyList<OfferedMysteryViewModel> Mysteries => mysteries;

    /// <summary>Who it is for takes its room from the terms.</summary>
    public double TermsHeight => IsGift ? 160 : 230;

    public string KindText => IsGift ? Texts.Capitals(Texts.T("Gift")) + "  ·  " + item.KindText : item.KindText;

    /// <summary>What is paid now.</summary>
    public string PriceText => _catchUp is { } fee && item.Product.Amount is { } year
        ? Texts.T("{0} today", StoreProduct.Money(year + fee, item.Product.Currency))
        : item.PriceText;

    /// <summary>For the subscription: that it renews, and at what price, said again right where it is agreed to.</summary>
    public string Note => !item.IsSubscription ? Texts.T("You pay this once.")
        : _catchUp is null ? Texts.T("You pay this every year until you cancel.")
        : Texts.T("then {0} until you cancel", item.PriceText);

    /// <summary>What today's price is made of, when it is not simply the yearly one.</summary>
    public string PriceParts => _catchUp is { } fee
        ? Texts.T("{0} for the first year, and {1} once to catch up on the mysteries you are missing.", StoreProduct.Money(item.Product.Amount, item.Product.Currency), StoreProduct.Money(fee, item.Product.Currency))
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
                : Texts.T("If you buy {0} first, you do not pay the {1}.", missing.Count == 1 ? missing[0] : Texts.T("the mysteries you are missing"), StoreProduct.Money(fee, item.Product.Currency));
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
        return pay(item, terms.Version, IsGift ? Receiver : null);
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
        StoreOfferState.Owned => Texts.T("You own it"),
        StoreOfferState.Included => Texts.T("Included"),
        StoreOfferState.Later => Texts.T("Not included yet"),
        _ => Texts.T("Not included"),
    };

    public string Why
    {
        get
        {
            var price = mystery.Product.PriceText;
            return State switch
            {
                StoreOfferState.Owned => Texts.T("It is yours already."),
                StoreOfferState.Included => Texts.T("You get it as soon as you subscribe."),
                StoreOfferState.Later => string.Join(" ", new[]
                {
                    offered.ReleasedAt is { } released ? Texts.T("Released {0}.", Texts.Day(released)) : "",
                    offered.IncludedFrom is { } from
                        ? Texts.T("New ones join after {0} months: you get it on {1}", afterMonths, Texts.Day(from)) + (price.Length > 0 ? Texts.T(", or buy it now for {0}.", price) : ".")
                        : Texts.T("New ones join after {0} months", afterMonths) + (price.Length > 0 ? Texts.T(", or buy it now for {0}.", price) : "."),
                }.Where(part => part.Length > 0)),
                _ => price.Length > 0 ? Texts.T("It can be bought on its own for {0}.", price) : Texts.T("The subscription does not bring it."),
            };
        }
    }

}
