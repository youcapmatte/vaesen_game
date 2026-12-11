using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

public interface IStoreService
{
    /// <summary>Every product with its price, and whether the caller owns it.</summary>
    /// <param name="subject">The caller's token subject ("sub").</param>
    Task<ResultBase<StoreView>> GetStoreAsync(string subject, CancellationToken cancellationToken = default);

    /// <summary>The terms of purchase in force.</summary>
    ResultBase<StoreTermsView> GetTerms();

    /// <summary>
    /// Opens a payment page for one product. The caller gets an account if they had none. Asking again while the
    /// page is still open gives the same page.
    /// </summary>
    /// <param name="acceptedTerms">The version of the terms of purchase the buyer accepted. Any but the one in force is refused.</param>
    /// <param name="publicUrl">Where a browser reaches the API, for the page the buyer is sent back to.</param>
    Task<ResultBase<CheckoutView>> StartCheckoutAsync(string subject, string? productId, string? acceptedTerms, string publicUrl, CancellationToken cancellationToken = default);

    /// <summary>Asks the payment provider how a purchase of the caller's stands, and records a payment it has seen.</summary>
    Task<ResultBase<PurchaseView>> ConfirmAsync(string subject, string purchaseId, CancellationToken cancellationToken = default);

    /// <summary>The caller's purchases that were paid, or paid and refunded.</summary>
    Task<ResultBase<List<PurchaseView>>> ListAsync(string subject, CancellationToken cancellationToken = default);

    /// <summary>Back office: every purchase of an account, the unpaid ones too.</summary>
    Task<ResultBase<List<PurchaseView>>> ListForAccountAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens the payment provider's page where the caller cancels their subscription, changes card or sees receipts.
    /// Fails with <see cref="ErrorCodes.NotFound"/> when they have no subscription.
    /// </summary>
    Task<ResultBase<SubscriptionPortalView>> OpenPortalAsync(string subject, string publicUrl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives an account the mysteries its subscriptions include and it does not have yet. Runs when the person signs
    /// in to the game or opens the store, so a mystery needs nothing done for it on the day it is released.
    /// </summary>
    Task DeliverSubscriptionsAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// As <see cref="StartCheckoutAsync"/>, for someone else: a friend, whose it is once paid, or a code to hand on.
    /// Only games and mysteries.
    /// </summary>
    Task<ResultBase<CheckoutView>> StartGiftCheckoutAsync(string subject, GiftCheckoutRequest? request, string publicUrl, CancellationToken cancellationToken = default);

    /// <summary>What the caller has bought for others, the latest first, with the codes.</summary>
    Task<ResultBase<List<GiftView>>> ListGiftsAsync(string subject, CancellationToken cancellationToken = default);

    /// <summary>Makes a code's product the caller's. A code gives once, however many use it at the same moment.</summary>
    Task<ResultBase<RedeemedView>> RedeemAsync(string subject, string? typed, CancellationToken cancellationToken = default);

    /// <summary>Back office: makes codes to hand out, for testers or a campaign.</summary>
    Task<ResultBase<GiftCampaignView>> MakeGiftCodesAsync(MakeGiftCodesRequest? request, CancellationToken cancellationToken = default);

    /// <summary>Back office: the codes of a campaign, and which are used.</summary>
    Task<ResultBase<GiftCampaignView>> ListGiftCodesAsync(string campaign, CancellationToken cancellationToken = default);

    /// <summary>
    /// Before an account is deleted: closes its open payment pages and ends its subscriptions at once. Its purchases
    /// stay, for the books. Fails with <see cref="StoreService.PaymentFailed"/>; may be run again.
    /// </summary>
    Task<ResultBase> CloseAccountAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>The payment provider's webhook. Fails with <see cref="ErrorCodes.Invalid"/> when the call is not the provider's.</summary>
    Task<ResultBase> HandleEventAsync(string payload, string? signature, CancellationToken cancellationToken = default);
}

/// <summary>
/// The store: products from configuration, prices from the payment provider, and a <see cref="Purchase"/> for every
/// payment. A payment reaches the store two ways, the provider's webhook and the launcher asking after the buyer
/// comes back; both end in <see cref="RecordAsync"/>, which may run any number of times for one purchase.
/// </summary>
public sealed partial class StoreService(
    IOptions<StoreOptions> options,
    IPaymentProvider payments,
    IPurchaseStore purchases,
    IAccountStore accounts,
    IAccountService accountService,
    IGiftStore giftStore,
    IFriendStore friends,
    IFriendService friendService,
    TimeProvider timeProvider,
    ILogger<StoreService> logger) : IStoreService
{
    public const string StoreClosed = "store_closed";
    public const string AlreadyOwned = "already_owned";
    public const string ProductRequired = "product_required";
    public const string PaymentFailed = "payment_failed";

    /// <summary>The product is announced but not out (<see cref="StoreProduct.ComingSoon"/>).</summary>
    public const string NotOutYet = "not_out_yet";

    /// <summary>The terms of purchase in force were not accepted.</summary>
    public const string TermsRequired = "terms_required";

    /// <summary><see cref="Purchase.Provider"/> of a mystery that came with a subscription.</summary>
    public const string SubscriptionProvider = "subscription";

    private IReadOnlyList<StoreProduct> Products => options.Value.Products;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>A mystery with a release date ahead of it is not in the store yet.</summary>
    private bool IsReleased(StoreProduct product) => product.ReleasedAt is not { } date || date <= timeProvider.GetUtcNow();

    public async Task<ResultBase<StoreView>> GetStoreAsync(string subject, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<StoreView>();
        var account = await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false);
        var bought = account is null ? [] : await RefreshAsync(account.Id, always: true, cancellationToken).ConfigureAwait(false);
        var owned = Owned(bought);

        IReadOnlyDictionary<string, ProductPrice> prices = new Dictionary<string, ProductPrice>();
        var open = payments.IsConfigured;
        if (open)
        {
            try
            {
                prices = await payments.GetPricesAsync(Products.Where(p => !p.ComingSoon).SelectMany(LookupKeys).ToList(), cancellationToken).ConfigureAwait(false);
            }
            catch (PaymentException e)
            {
                logger.LogWarning(e, "Could not read prices from the payment provider.");
                open = false;
            }
        }

        var arriving = Arriving(bought, owned);
        return ret.Ok(new StoreView
        {
            Open = open,
            Products = Products.Where(IsReleased).Select(product =>
            {
                prices.TryGetValue(product.PriceLookupKey, out var price);
                return new StoreProductView
                {
                    Id = product.Id,
                    Name = product.Name,
                    Description = product.Description,
                    Kind = product.Kind,
                    GameId = product.GameId,
                    Requires = product.Requires,
                    Amount = product.ComingSoon ? product.AnnouncedAmount : price?.Amount,
                    Currency = product.ComingSoon ? product.AnnouncedCurrency : price?.Currency,
                    ComingSoon = product.ComingSoon,
                    Interval = price?.Interval,
                    Owned = owned.Contains(product.Id),
                    Subscription = ToView(OngoingSubscription(bought, product.Id)),
                    Offer = product.Kind == StoreProductKind.Subscription && !owned.Contains(product.Id) ? OfferOf(product, owned, prices) : null,
                    IncludedFrom = arriving.TryGetValue(product.Id, out var from) ? from : null,
                };
            }).ToList(),
        });
    }

    public ResultBase<StoreTermsView> GetTerms()
    {
        var ret = new ResultBase<StoreTermsView>();
        var version = options.Value.TermsVersion;
        if (PurchaseTerms.Find(version) is { } text)
        {
            return ret.Ok(new StoreTermsView { Version = version, Text = text });
        }

        logger.LogError("There are no terms of purchase \"{Version}\" (Store:TermsVersion): nothing can be bought.", version);
        return ret.Fail("The store is closed.", StoreClosed);
    }

    public async Task<ResultBase<CheckoutView>> StartCheckoutAsync(string subject, string? productId, string? acceptedTerms, string publicUrl, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CheckoutView>();
        var ready = ReadyToSell(productId, acceptedTerms);
        if (ready is not { Success: true, Result: { } product })
        {
            return ret.Fail(ready.ErrorMessage, ready.ErrorCode);
        }

        var account = await EnsureAccountAsync(subject, cancellationToken).ConfigureAwait(false);
        if (!account.Success || account.Result is null)
        {
            return ret.Fail(account.ErrorMessage, account.ErrorCode);
        }

        var accountId = account.Result.Id;
        try
        {
            // A payment page opened earlier may have been paid since, or still be open: settle that before opening another.
            var earlier = (await purchases.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false))
                .Where(p => p.ProductId == product.Id && p.Status == PurchaseStatus.Pending && !p.IsGift)
                .ToList();
            Purchase? open = null;
            foreach (var pending in earlier)
            {
                var settled = await SettleAsync(pending, cancellationToken).ConfigureAwait(false);
                if (settled.Status == PurchaseStatus.Pending && settled.CheckoutUrl is not null)
                {
                    open = settled;
                }
            }

            var isSubscription = product.Kind == StoreProductKind.Subscription;
            var bought = await RefreshAsync(accountId, always: isSubscription, cancellationToken).ConfigureAwait(false);
            var owned = Owned(bought);
            if (owned.Contains(product.Id))
            {
                var message = OngoingSubscription(bought, product.Id)?.StateAt(Now) == SubscriptionState.PastDue
                    ? $"{product.Name} is waiting for a payment. Choose Manage to change your card."
                    : $"You already {(isSubscription ? "have" : "own")} {product.Name}.";
                return ret.Fail(message, AlreadyOwned);
            }

            var missing = product.Requires.Where(id => !owned.Contains(id)).Select(id => Products.FirstOrDefault(p => p.Id == id)?.Name ?? id).ToList();
            if (missing.Count > 0)
            {
                return ret.Fail($"{product.Name} needs {Sentence(missing)}. Buy {(missing.Count == 1 ? "that" : "those")} first.", ProductRequired);
            }

            var catchUp = isSubscription && NeedsCatchUp(product, owned);
            if (open is not null && open.CatchUp != catchUp)
            {
                // Since that page was opened the buyer got the mysteries they lacked, or a new one came out: the price is another.
                await payments.ExpireCheckoutAsync(open.CheckoutId!, cancellationToken).ConfigureAwait(false);
                await SettleAsync(open, cancellationToken).ConfigureAwait(false);
                open = null;
            }

            if (open is not null)
            {
                return await AcceptAgainAsync(open, cancellationToken).ConfigureAwait(false);
            }

            return await OpenCheckoutAsync(accountId, product, catchUp, publicUrl, null, cancellationToken).ConfigureAwait(false);
        }
        catch (PaymentException e)
        {
            logger.LogError(e, "Could not open a payment page for {ProductId}.", product.Id);
            return ret.Fail("The payment page could not be opened. Try again in a moment.", PaymentFailed);
        }
    }

    public async Task<ResultBase<PurchaseView>> ConfirmAsync(string subject, string purchaseId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PurchaseView>();
        var account = await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false);
        var purchase = ObjectCore.IsValidId<Purchase>(purchaseId)
            ? await purchases.GetAsync(purchaseId, cancellationToken).ConfigureAwait(false)
            : null;

        // Someone else's purchase is as much "not found" as one that does not exist.
        if (account is null || purchase is null || purchase.AccountId != account.Id)
        {
            return ret.Fail("Purchase not found.", ErrorCodes.NotFound);
        }

        try
        {
            var settled = await SettleAsync(purchase, cancellationToken).ConfigureAwait(false);
            if (settled is { IsGift: true, Status: PurchaseStatus.Paid })
            {
                // Recorded earlier, perhaps without its gift being made.
                await CompleteGiftAsync(settled, cancellationToken).ConfigureAwait(false);
            }

            return ret.Ok(PurchaseView.From(settled));
        }
        catch (PaymentException e)
        {
            logger.LogError(e, "Could not ask the payment provider about purchase {PurchaseId}.", purchase.Id);
            return ret.Fail("The payment could not be checked. Try again in a moment.", PaymentFailed);
        }
    }

    public async Task<ResultBase<List<PurchaseView>>> ListAsync(string subject, CancellationToken cancellationToken = default)
    {
        var account = await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false);
        var list = account is null ? [] : await purchases.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        return new ResultBase<List<PurchaseView>>().Ok(list
            .Where(p => p.Status is PurchaseStatus.Paid or PurchaseStatus.Refunded)
            .OrderBy(p => p.PaidAt)
            .Select(PurchaseView.From)
            .ToList());
    }

    public async Task<ResultBase<List<PurchaseView>>> ListForAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<List<PurchaseView>>();
        if (!ObjectCore.IsValidId<Account>(accountId))
        {
            return ret.Fail("Not an account id (expected 'account-{guid}').", ErrorCodes.Invalid);
        }

        var list = await purchases.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        return ret.Ok(list.OrderBy(p => p.CreatedAt).Select(PurchaseView.From).ToList());
    }

    public async Task<ResultBase<SubscriptionPortalView>> OpenPortalAsync(string subject, string publicUrl, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<SubscriptionPortalView>();
        var account = await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false);
        var bought = account is null ? [] : await purchases.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var customerId = bought.Where(p => p.Subscription?.CustomerId is not null).MaxBy(p => p.PaidAt)?.Subscription!.CustomerId;
        if (customerId is null)
        {
            return ret.Fail("You have no subscription.", ErrorCodes.NotFound);
        }

        try
        {
            var url = await payments.CreatePortalAsync(customerId, publicUrl.TrimEnd('/') + "/api/store/checkout/return?result=managed", cancellationToken).ConfigureAwait(false);
            return ret.Ok(new SubscriptionPortalView { Url = url });
        }
        catch (PaymentException e)
        {
            logger.LogError(e, "Could not open the customer portal for account {AccountId}.", account!.Id);
            return ret.Fail("The page could not be opened. Try again in a moment.", PaymentFailed);
        }
    }

    public Task DeliverSubscriptionsAsync(string accountId, CancellationToken cancellationToken = default) =>
        RefreshAsync(accountId, always: false, cancellationToken);

    public async Task<ResultBase> HandleEventAsync(string payload, string? signature, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase();
        PaymentEvent? paymentEvent;
        try
        {
            paymentEvent = payments.ReadEvent(payload, signature);
        }
        catch (Newtonsoft.Json.JsonException)
        {
            paymentEvent = null;
        }

        if (paymentEvent is null)
        {
            return ret.Fail("Not a signed event of the payment provider.", ErrorCodes.Invalid);
        }

        if (paymentEvent.SubscriptionPurchaseId is { } subscribed)
        {
            // Renewed, cancelled or not paid: the event only says that something happened, the provider says how it
            // stands. Events can arrive late or in the wrong order.
            if (ObjectCore.IsValidId<Purchase>(subscribed)
                && await purchases.GetAsync(subscribed, cancellationToken).ConfigureAwait(false) is { Subscription: not null } subscription)
            {
                await ReadSubscriptionAsync(subscription, cancellationToken).ConfigureAwait(false);
                await RefreshAsync(subscription.AccountId, always: false, cancellationToken).ConfigureAwait(false);
            }

            return ret.Ok();
        }

        if (paymentEvent.Checkout is not { PurchaseId: { } purchaseId } checkout || !ObjectCore.IsValidId<Purchase>(purchaseId))
        {
            return ret.Ok();
        }

        var purchase = await purchases.GetAsync(purchaseId, cancellationToken).ConfigureAwait(false);
        if (purchase is null || purchase.CheckoutId != checkout.Id)
        {
            // Not ours, or not the page this purchase was opened with: nothing to record, and no reason for a retry.
            logger.LogWarning("Payment event {Type} names purchase {PurchaseId}, which this store did not open with checkout {CheckoutId}.", paymentEvent.Type, purchaseId, checkout.Id);
            return ret.Ok();
        }

        await RecordAsync(purchase, checkout, cancellationToken).ConfigureAwait(false);
        return ret.Ok();
    }

    /// <summary>The product, if it can be sold now to someone who accepted these terms.</summary>
    private ResultBase<StoreProduct> ReadyToSell(string? productId, string? acceptedTerms)
    {
        var ret = new ResultBase<StoreProduct>();
        var product = Products.FirstOrDefault(p => string.Equals(p.Id, productId, StringComparison.Ordinal));
        if (product is null || !IsReleased(product))
        {
            return ret.Fail("There is no such product.", ErrorCodes.NotFound);
        }

        if (product.ComingSoon)
        {
            return ret.Fail($"{product.Name} is not out yet.", NotOutYet);
        }

        if (!payments.IsConfigured)
        {
            return ret.Fail("The store is closed.", StoreClosed);
        }

        var terms = GetTerms();
        if (!terms.Success)
        {
            return ret.Fail(terms.ErrorMessage, terms.ErrorCode);
        }

        if (!string.Equals(acceptedTerms, terms.Result!.Version, StringComparison.Ordinal))
        {
            return ret.Fail(
                string.IsNullOrEmpty(acceptedTerms) ? "Accept the terms of purchase first." : "The terms of purchase have changed. Read and accept the new ones.",
                TermsRequired);
        }

        return ret.Ok(product);
    }

    /// <summary>The same page, accepted anew: the latest acceptance is the one the purchase was made under.</summary>
    private async Task<ResultBase<CheckoutView>> AcceptAgainAsync(Purchase open, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<CheckoutView>();
        open.TermsVersion = options.Value.TermsVersion;
        open.TermsAcceptedAt = Now;
        var accepted = await purchases.UpdateAsync(open, cancellationToken).ConfigureAwait(false);
        return accepted.Success
            ? ret.Ok(new CheckoutView { PurchaseId = open.Id, Url = open.CheckoutUrl! })
            : ret.Fail(accepted.ErrorMessage, accepted.ErrorCode);
    }

    /// <summary>Opens a new payment page, and stores the purchase that waits for it.</summary>
    private async Task<ResultBase<CheckoutView>> OpenCheckoutAsync(
        string accountId, StoreProduct product, bool catchUp, string publicUrl, Action<Purchase>? change, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<CheckoutView>();
        var isSubscription = product.Kind == StoreProductKind.Subscription;
        var termsVersion = options.Value.TermsVersion;
        var prices = await payments.GetPricesAsync(LookupKeys(product).ToList(), cancellationToken).ConfigureAwait(false);
        if (!prices.TryGetValue(product.PriceLookupKey, out var price))
        {
            logger.LogError("The payment provider has no price with lookup key {LookupKey} for product {ProductId}.", product.PriceLookupKey, product.Id);
            return ret.Fail($"{product.Name} cannot be bought right now.", StoreClosed);
        }

        ProductPrice? fee = null;
        if (catchUp && !prices.TryGetValue(product.CatchUpLookupKey!, out fee))
        {
            logger.LogError("The payment provider has no price with lookup key {LookupKey} for catching up with {ProductId}.", product.CatchUpLookupKey, product.Id);
            return ret.Fail($"{product.Name} cannot be bought right now.", StoreClosed);
        }

        var purchase = new Purchase
        {
            AccountId = accountId,
            ProductId = product.Id,
            ProductName = product.Name,
            Provider = payments.Name,
            Amount = price.Amount + (fee?.Amount ?? 0),
            Currency = price.Currency,
            CatchUp = catchUp,
            TermsVersion = termsVersion,
            TermsAcceptedAt = Now,
        };
        change?.Invoke(purchase);

        var returnUrl = publicUrl.TrimEnd('/') + "/api/store/checkout/return";
        var checkout = await payments.CreateCheckoutAsync(
            new CheckoutOrder(purchase.Id, accountId, product.Id, price.PriceId, returnUrl + "?result=paid", returnUrl + "?result=cancelled", isSubscription,
                $"{publicUrl.TrimEnd('/')}/api/store/terms/{Uri.EscapeDataString(termsVersion)}", fee?.PriceId),
            cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(checkout.Url))
        {
            return ret.Fail("The payment page could not be opened.", PaymentFailed);
        }

        purchase.CheckoutId = checkout.Id;
        purchase.CheckoutUrl = checkout.Url;
        var created = await purchases.CreateAsync(purchase, cancellationToken).ConfigureAwait(false);
        return created.Success
            ? ret.Ok(new CheckoutView { PurchaseId = purchase.Id, Url = checkout.Url })
            : ret.Fail(created.ErrorMessage, created.ErrorCode);
    }

    /// <summary>Brings a pending purchase up to date with its payment page. A purchase that is not pending is left as it is.</summary>
    private async Task<Purchase> SettleAsync(Purchase purchase, CancellationToken cancellationToken)
    {
        if (purchase.Status != PurchaseStatus.Pending || purchase.CheckoutId is null)
        {
            return purchase;
        }

        var checkout = await payments.GetCheckoutAsync(purchase.CheckoutId, cancellationToken).ConfigureAwait(false);
        return checkout is null ? purchase : await RecordAsync(purchase, checkout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Records what the payment page says about a pending purchase: paid (the account then owns the product) or
    /// expired. Safe to run twice and from two places at once: the second finds the purchase already settled.
    /// </summary>
    private async Task<Purchase> RecordAsync(Purchase purchase, Checkout checkout, CancellationToken cancellationToken)
    {
        if (purchase.Status != PurchaseStatus.Pending || (!checkout.IsPaid && !checkout.IsExpired))
        {
            return purchase;
        }

        if (checkout.IsPaid)
        {
            purchase.Status = PurchaseStatus.Paid;
            purchase.PaidAt = timeProvider.GetUtcNow().UtcDateTime;
            purchase.PaymentId = checkout.PaymentId;
            if (checkout.Amount > 0)
            {
                purchase.Amount = checkout.Amount;
                purchase.Currency = checkout.Currency;
            }

            if (checkout.SubscriptionId is not null)
            {
                // Its paid period is read below, or when it is next looked at; until then it is simply running.
                purchase.Subscription = new PurchaseSubscription { Id = checkout.SubscriptionId, Renews = true };
            }
        }
        else
        {
            purchase.Status = PurchaseStatus.Expired;
        }

        purchase.CheckoutUrl = null;
        var saved = await purchases.UpdateAsync(purchase, cancellationToken).ConfigureAwait(false);
        if (!saved.Success)
        {
            // The webhook and the launcher got here together: the other one has recorded it.
            return await purchases.GetAsync(purchase.Id, cancellationToken).ConfigureAwait(false) ?? purchase;
        }

        if (purchase.Status == PurchaseStatus.Paid)
        {
            logger.LogInformation("Account {AccountId} bought {ProductId} (purchase {PurchaseId}).", purchase.AccountId, purchase.ProductId, purchase.Id);
            if (purchase.IsGift)
            {
                await CompleteGiftAsync(purchase, cancellationToken).ConfigureAwait(false);
                return purchase;
            }

            await DeliverAsync(purchase, cancellationToken).ConfigureAwait(false);
            if (purchase.Subscription is not null)
            {
                await RefreshAsync(purchase.AccountId, always: true, cancellationToken).ConfigureAwait(false);
            }
        }

        return purchase;
    }

    /// <summary>
    /// An account's purchases, after asking the payment provider about its subscriptions and giving it the mysteries
    /// they include. The webhook is thereby a shortcut and not something the store depends on.
    /// </summary>
    /// <param name="always">Ask about every subscription that runs; otherwise only when what is known has run out.</param>
    private async Task<IReadOnlyList<Purchase>> RefreshAsync(string accountId, bool always, CancellationToken cancellationToken)
    {
        var list = (await purchases.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false)).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not { Status: PurchaseStatus.Paid, Subscription: { Running: true } known } || (!always && known.Covers(Now)))
            {
                continue;
            }

            try
            {
                list[i] = await ReadSubscriptionAsync(list[i], cancellationToken).ConfigureAwait(false);
            }
            catch (PaymentException e)
            {
                // What is known still holds. It is asked again the next time.
                logger.LogWarning(e, "Could not ask the payment provider about subscription {SubscriptionId}.", known.Id);
            }
        }

        // A mystery that was received is put on the account right after; here for the time that did not come about.
        foreach (var received in list.Where(p => p is { Provider: GiftProvider, Status: PurchaseStatus.Paid }))
        {
            await DeliverAsync(received, cancellationToken).ConfigureAwait(false);
        }

        var owned = Owned(list);
        foreach (var subscribed in list.Where(p => p is { Status: PurchaseStatus.Paid, Subscription: not null }).ToList())
        {
            var arrivals = Arrivals(subscribed);
            foreach (var mystery in Products.Where(p => arrivals.TryGetValue(p.Id, out var at) && at <= Now && !owned.Contains(p.Id)).ToList())
            {
                var given = new Purchase
                {
                    // The same id every time, so that two readings at once give the mystery once.
                    Id = ObjectCore.FormatId(ObjectCore.GetDefaultPrefix<Purchase>(), GuidOf($"{subscribed.Id}/{mystery.Id}")),
                    AccountId = accountId,
                    ProductId = mystery.Id,
                    ProductName = mystery.Name,
                    Provider = SubscriptionProvider,
                    Status = PurchaseStatus.Paid,
                    PaidAt = Now,
                    Currency = subscribed.Currency,
                };
                owned.Add(mystery.Id);
                list.Add(given);
                var created = await purchases.CreateAsync(given, cancellationToken).ConfigureAwait(false);
                if (created.Success)
                {
                    logger.LogInformation("Account {AccountId} has {ProductId} with its subscription {PurchaseId}.", accountId, mystery.Id, subscribed.Id);
                    await DeliverAsync(given, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return list;
    }

    /// <summary>The prices a product may be sold at: its own, and for a subscription the catch-up fee.</summary>
    private static IEnumerable<string> LookupKeys(StoreProduct product) =>
        string.IsNullOrEmpty(product.CatchUpLookupKey) ? [product.PriceLookupKey] : [product.PriceLookupKey, product.CatchUpLookupKey];

    /// <summary>The mysteries a subscription is about that are out.</summary>
    private IEnumerable<StoreProduct> MysteriesOf(StoreProduct subscription) =>
        Products.Where(p => p.Kind == StoreProductKind.Mystery && p.GameId == subscription.GameId && IsReleased(p));

    /// <summary>The buyer lacks a mystery that is out already, and pays the catch-up fee for those.</summary>
    private bool NeedsCatchUp(StoreProduct subscription, HashSet<string> owned) =>
        !string.IsNullOrEmpty(subscription.CatchUpLookupKey) && MysteriesOf(subscription).Any(p => !owned.Contains(p.Id));

    /// <summary>
    /// When a subscription brings each mystery that is out, by product id; some of it may lie ahead. A mystery that
    /// came out during a paid year: that day. One from before it, with the catch-up fee: at once, or when it is old enough.
    /// A mystery that another one needs comes with that one at the latest: nobody gets what they cannot play.
    /// </summary>
    private Dictionary<string, DateTime> Arrivals(StoreProduct product, DateTime start, bool catchUp, Func<DateTime, bool> covers)
    {
        var mysteries = MysteriesOf(product).ToDictionary(p => p.Id, StringComparer.Ordinal);
        var arrivals = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var mystery in mysteries.Values)
        {
            var released = mystery.ReleasedAt?.UtcDateTime;
            if (released is { } day && covers(day))
            {
                Arrive(mystery, day);
            }
            else if (catchUp && (released is null || released < start))
            {
                var oldEnough = released?.AddMonths(product.CatchUpAfterMonths) ?? start;
                Arrive(mystery, oldEnough > start ? oldEnough : start);
            }
        }

        return arrivals;

        void Arrive(StoreProduct mystery, DateTime at)
        {
            if (arrivals.TryGetValue(mystery.Id, out var known) && known <= at)
            {
                return;
            }

            arrivals[mystery.Id] = at;
            foreach (var id in mystery.Requires)
            {
                if (mysteries.TryGetValue(id, out var needed))
                {
                    Arrive(needed, at);
                }
            }
        }
    }

    /// <summary><see cref="Arrivals(StoreProduct, DateTime, bool, Func{DateTime, bool})"/> for a subscription that was bought.</summary>
    private Dictionary<string, DateTime> Arrivals(Purchase subscribed)
    {
        var product = Products.FirstOrDefault(p => p.Id == subscribed.ProductId);
        var subscription = subscribed.Subscription!;
        if (product is null || subscription.Periods.Count == 0)
        {
            return [];
        }

        // What came out while the buyer was on the payment page is theirs as well: they were shown a store without it.
        var start = subscription.Periods.Min(p => p.Start);
        return Arrivals(product, start, subscribed.CatchUp, day => subscription.Covers(day) || (day >= subscribed.CreatedAt && day < start));
    }

    /// <summary>What an account's subscriptions still bring of the mysteries that are out, by product id.</summary>
    private Dictionary<string, DateTime> Arriving(IEnumerable<Purchase> bought, HashSet<string> owned)
    {
        var arriving = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var (id, at) in bought.Where(p => p is { Status: PurchaseStatus.Paid, Subscription: not null }).SelectMany(Arrivals))
        {
            if (!owned.Contains(id) && at > Now && (!arriving.TryGetValue(id, out var known) || at < known))
            {
                arriving[id] = at;
            }
        }

        return arriving;
    }

    /// <summary>What someone who owns these products would get by subscribing now.</summary>
    private SubscriptionOfferView OfferOf(StoreProduct product, HashSet<string> owned, IReadOnlyDictionary<string, ProductPrice> prices)
    {
        var catchUp = NeedsCatchUp(product, owned);
        var arrivals = Arrivals(product, Now, catchUp, _ => false);
        return new SubscriptionOfferView
        {
            CatchUpAmount = catchUp && prices.TryGetValue(product.CatchUpLookupKey!, out var fee) ? fee.Amount : null,
            CatchUpAfterMonths = product.CatchUpAfterMonths,
            Mysteries = MysteriesOf(product).Select(mystery =>
            {
                DateTime? from = arrivals.TryGetValue(mystery.Id, out var at) ? at : null;
                var state = owned.Contains(mystery.Id) ? OfferedMysteryState.Owned
                    : from is null ? OfferedMysteryState.NotIncluded
                    : from <= Now ? OfferedMysteryState.Included
                    : OfferedMysteryState.Later;
                return new OfferedMysteryView
                {
                    ProductId = mystery.Id,
                    State = state,
                    ReleasedAt = mystery.ReleasedAt?.UtcDateTime,
                    IncludedFrom = state == OfferedMysteryState.Later ? from : null,
                };
            }).ToList(),
        };
    }

    /// <summary>Reads how a subscription stands at the payment provider, and stores it when that has changed.</summary>
    private async Task<Purchase> ReadSubscriptionAsync(Purchase purchase, CancellationToken cancellationToken)
    {
        var known = purchase.Subscription!;
        var now = await payments.GetSubscriptionAsync(known.Id, cancellationToken).ConfigureAwait(false);
        var read = now is null
            ? new PurchaseSubscription { Id = known.Id, CustomerId = known.CustomerId, Running = false, Periods = known.Periods }
            : new PurchaseSubscription
            {
                Id = known.Id,
                CustomerId = now.CustomerId ?? known.CustomerId,
                Running = now.Running,
                PastDue = now.PastDue,
                Renews = now.Renews,
                Periods = now.PaidPeriods.ToList(),
            };
        if ((read.CustomerId, read.Running, read.PastDue, read.Renews) == (known.CustomerId, known.Running, known.PastDue, known.Renews)
            && read.Periods.Select(p => (p.Start, p.End)).SequenceEqual(known.Periods.Select(p => (p.Start, p.End))))
        {
            return purchase;
        }

        purchase.Subscription = read;
        var saved = await purchases.UpdateAsync(purchase, cancellationToken).ConfigureAwait(false);
        return saved.Success
            ? purchase
            : await purchases.GetAsync(purchase.Id, cancellationToken).ConfigureAwait(false) ?? purchase;
    }

    /// <summary>What owning a product gives beyond the purchase itself: a mystery goes on the account, where the game looks for it.</summary>
    private async Task DeliverAsync(Purchase purchase, CancellationToken cancellationToken)
    {
        var product = Products.FirstOrDefault(p => p.Id == purchase.ProductId);
        if (product is not { Kind: StoreProductKind.Mystery, MysteryId: { Length: > 0 } mysteryId })
        {
            return;
        }

        // The account may be changed by something else at the same moment (a guild invitation): try again on a clash.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var granted = await accountService.GrantMysteryAsync(purchase.AccountId, mysteryId, cancellationToken).ConfigureAwait(false);
            if (granted.Success)
            {
                return;
            }

            if (granted.ErrorCode != ErrorCodes.Conflict)
            {
                logger.LogError("Purchase {PurchaseId} is paid, but mystery {MysteryId} could not be given to {AccountId}: {Error}", purchase.Id, mysteryId, purchase.AccountId, granted.ErrorMessage);
                return;
            }
        }

        logger.LogError("Purchase {PurchaseId} is paid, but mystery {MysteryId} could not be given to {AccountId} after three tries.", purchase.Id, mysteryId, purchase.AccountId);
    }

    /// <summary>The products these purchases give: what was paid for, and a subscription for as long as it is not over.</summary>
    private HashSet<string> Owned(IEnumerable<Purchase> bought) => bought
        .Where(p => p.Status == PurchaseStatus.Paid && !p.IsGift && p.Subscription?.StateAt(Now) != SubscriptionState.Ended)
        .Select(p => p.ProductId)
        .ToHashSet(StringComparer.Ordinal);

    private PurchaseSubscription? OngoingSubscription(IEnumerable<Purchase> bought, string productId) => bought
        .Where(p => p.ProductId == productId && p.Status == PurchaseStatus.Paid)
        .Select(p => p.Subscription)
        .FirstOrDefault(s => s is not null && s.StateAt(Now) != SubscriptionState.Ended);

    private SubscriptionView? ToView(PurchaseSubscription? subscription) => subscription is null
        ? null
        : new SubscriptionView { State = subscription.StateAt(Now), Renews = subscription.Renews, PaidUntil = subscription.PaidUntil };

    /// <summary>"A", "A and B", "A, B and C".</summary>
    private static string Sentence(IReadOnlyList<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    private static Guid GuidOf(string text) => new(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    /// <summary>The account of the signed-in person, made on their first purchase if they have none.</summary>
    private Task<ResultBase<Account>> EnsureAccountAsync(string subject, CancellationToken cancellationToken) =>
        accountService.SignInAsync(subject, cancellationToken);
}
