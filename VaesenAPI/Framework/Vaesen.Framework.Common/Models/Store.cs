using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>
/// The "Store" configuration section: what can be bought, and the payment provider's keys.
/// The price of a product is not here: it is the payment provider's price with the product's lookup key.
/// </summary>
public sealed class StoreOptions
{
    public const string SectionName = "Store";

    public List<StoreProduct> Products { get; set; } = [];

    /// <summary>
    /// Where the API is reached from a browser, e.g. "https://vaesen-api.norsegamingstudio.com". The payment page
    /// sends the buyer back to a page under it. Empty: taken from the request that starts the checkout.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>The terms of purchase in force: a version that <see cref="Services.PurchaseTerms"/> has the text of.</summary>
    public string TermsVersion { get; set; } = "";

    public StripeOptions Stripe { get; set; } = new();
}

public sealed class StripeOptions
{
    /// <summary>The secret key of the Stripe account or sandbox ("sk_test_..." or "sk_live_..."). Empty: nothing can be bought.</summary>
    public string? SecretKey { get; set; }

    /// <summary>The signing secret of the webhook endpoint ("whsec_..."). Empty: webhook calls are refused.</summary>
    public string? WebhookSecret { get; set; }

    public string ApiUrl { get; set; } = "https://api.stripe.com";

    /// <summary>The customer portal configuration to use ("bpc_..."). Empty: the account's default one.</summary>
    public string? PortalConfiguration { get; set; }
}

public enum StoreProductKind
{
    /// <summary>A game itself.</summary>
    Game,

    /// <summary>A mystery for a game. Buying it gives the account the mystery (<see cref="Account.OwnedMysteryIds"/>).</summary>
    Mystery,

    /// <summary>Something added to a game that is not a mystery: the adventures of Valhalla.</summary>
    Adventure,

    /// <summary>
    /// A yearly subscription to a game: every mystery released while it is paid for becomes the subscriber's to keep
    /// (<see cref="StoreProduct.ReleasedAt"/>), and those from before it against a catch-up fee
    /// (<see cref="StoreProduct.CatchUpLookupKey"/>). Its price at the payment provider is a recurring one.
    /// </summary>
    Subscription,
}

/// <summary>One thing the store sells.</summary>
public sealed class StoreProduct
{
    /// <summary>The store's own id of the product, e.g. "vaesen" or "vaesen-thursday-wolf". Never changes once sold.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public StoreProductKind Kind { get; set; }

    /// <summary>The game the product is, or belongs to: the game's id in the launcher's catalog.</summary>
    public string GameId { get; set; } = "";

    /// <summary>For a mystery: its id ("mystery-{guid}").</summary>
    public string? MysteryId { get; set; }

    /// <summary>The lookup key of the product's price at the payment provider.</summary>
    public string PriceLookupKey { get; set; } = "";

    /// <summary>
    /// The ids of the products the account must own first: the base game, and for a follow-up the mysteries it
    /// continues. All of them; empty: none.
    /// </summary>
    public List<string> Requires { get; set; } = [];

    /// <summary>
    /// For a mystery: when it is released, e.g. "2027-02-01T12:00:00Z". Before that the store does not show or sell
    /// it; from then on subscribers have it. Empty: it came with the game's launch. Such a mystery counts as released
    /// before every subscription, so a new mystery always needs a date.
    /// </summary>
    public DateTimeOffset? ReleasedAt { get; set; }

    /// <summary>
    /// For a subscription: the lookup key of the one-time price that a subscriber who lacks earlier mysteries pays on
    /// top, with the first payment. Empty: earlier mysteries are not included and nothing is added.
    /// </summary>
    public string? CatchUpLookupKey { get; set; }

    /// <summary>
    /// For a subscription: how many months after its release a mystery from before the subscription is included.
    /// Those who bought it when it was new thereby had it that much earlier.
    /// </summary>
    public int CatchUpAfterMonths { get; set; }

    /// <summary>
    /// Announced but not out: the store shows it, with <see cref="AnnouncedAmount"/> as its price, and refuses to sell
    /// it. It needs no price at the payment provider until this is taken away.
    /// </summary>
    public bool ComingSoon { get; set; }

    /// <summary>For something that is coming: the price it is announced at, in the currency's smallest unit (2900 = 29.00).</summary>
    public long? AnnouncedAmount { get; set; }

    /// <summary>The currency of <see cref="AnnouncedAmount"/>: an ISO code in lowercase.</summary>
    public string AnnouncedCurrency { get; set; } = "eur";
}

public enum PurchaseStatus
{
    /// <summary>The payment page was opened; no payment has been seen yet.</summary>
    Pending,

    /// <summary>Paid: the account owns the product.</summary>
    Paid,

    /// <summary>The payment page was closed or timed out without a payment.</summary>
    Expired,

    /// <summary>Paid and paid back: the account no longer owns the product.</summary>
    Refunded,
}

public enum SubscriptionState
{
    /// <summary>Paid for, whether or not it renews.</summary>
    Active,

    /// <summary>The renewal was not paid. The payment provider is trying again, or waiting for another card.</summary>
    PastDue,

    /// <summary>Over: it can be bought anew.</summary>
    Ended,
}

/// <summary>A stretch of time a subscriber has paid for: from <see cref="Start"/> up to, not including, <see cref="End"/>.</summary>
public sealed class SubscriptionPeriod
{
    [JsonProperty("start")]
    public DateTime Start { get; set; }

    [JsonProperty("end")]
    public DateTime End { get; set; }
}

/// <summary>How a bought subscription stands, as last read from the payment provider.</summary>
public sealed class PurchaseSubscription
{
    /// <summary>The payment provider's id ("sub_...").</summary>
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>The payment provider's id of the subscriber ("cus_..."), for the page where they cancel or change card.</summary>
    [JsonProperty("customerId")]
    public string? CustomerId { get; set; }

    /// <summary>The payment provider still has it running: it has not been ended there.</summary>
    [JsonProperty("running")]
    public bool Running { get; set; } = true;

    /// <summary>A renewal was not paid.</summary>
    [JsonProperty("pastDue")]
    public bool PastDue { get; set; }

    /// <summary>It will be charged again when the paid time is up.</summary>
    [JsonProperty("renews")]
    public bool Renews { get; set; }

    /// <summary>Every period that was paid for, oldest first. What was released in one is the subscriber's, also years later.</summary>
    [JsonProperty("periods")]
    public List<SubscriptionPeriod> Periods { get; set; } = [];

    [JsonIgnore]
    public DateTime? PaidUntil => Periods.Count == 0 ? null : Periods.Max(p => p.End);

    public bool Covers(DateTime moment) => Periods.Exists(p => p.Start <= moment && moment < p.End);

    /// <summary>
    /// Paid time that is left counts even when the subscription was ended at the provider. A running one whose period
    /// just passed is still active: the provider takes the payment for the next an hour or so into it.
    /// </summary>
    public SubscriptionState StateAt(DateTime moment) =>
        Covers(moment) ? SubscriptionState.Active
        : !Running ? SubscriptionState.Ended
        : PastDue ? SubscriptionState.PastDue
        : SubscriptionState.Active;
}

/// <summary>
/// One purchase of one product by one account: the record of who has bought what. Id: "purchase-{guid}".
/// An account owns a product when it has a purchase of it that is <see cref="PurchaseStatus.Paid"/>.
/// Stored by <see cref="Repositorys.PurchaseRepository"/>, apart from the account.
/// </summary>
public sealed class Purchase : BaseCore
{
    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    /// <summary><see cref="StoreProduct.Id"/>.</summary>
    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    /// <summary>The product's name when it was bought.</summary>
    [JsonProperty("productName")]
    public string ProductName { get; set; } = "";

    [JsonProperty("status")]
    [JsonConverter(typeof(StringEnumConverter))]
    public PurchaseStatus Status { get; set; } = PurchaseStatus.Pending;

    /// <summary>"stripe", "subscription" for a mystery a subscription gave, "gift" for something received, or "grant" for a purchase recorded by hand.</summary>
    [JsonProperty("provider")]
    public string Provider { get; set; } = "";

    /// <summary>The payment provider's id of the checkout ("cs_...").</summary>
    [JsonProperty("checkoutId")]
    public string? CheckoutId { get; set; }

    /// <summary>The payment provider's id of the payment ("pi_..."), once paid.</summary>
    [JsonProperty("paymentId")]
    public string? PaymentId { get; set; }

    /// <summary>What was charged, in the currency's smallest unit (2999 = 29.99).</summary>
    [JsonProperty("amount")]
    public long Amount { get; set; }

    /// <summary>ISO code in lowercase, e.g. "eur".</summary>
    [JsonProperty("currency")]
    public string Currency { get; set; } = "";

    [JsonProperty("paidAt")]
    public DateTime? PaidAt { get; set; }

    /// <summary>The payment page of a pending purchase. Not sent to clients with the purchase.</summary>
    [JsonProperty("checkoutUrl")]
    public string? CheckoutUrl { get; set; }

    /// <summary>
    /// The version of the terms of purchase the buyer accepted for this purchase, and when. Null when there was
    /// nothing to accept: a mystery that came with a subscription.
    /// </summary>
    [JsonProperty("termsVersion")]
    public string? TermsVersion { get; set; }

    [JsonProperty("termsAcceptedAt")]
    public DateTime? TermsAcceptedAt { get; set; }

    /// <summary>For a subscription: the catch-up fee is part of it, so the mysteries from before it are included too.</summary>
    [JsonProperty("catchUp")]
    public bool CatchUp { get; set; }

    /// <summary>For a paid subscription: how it stands. Null for everything else.</summary>
    [JsonProperty("subscription")]
    public PurchaseSubscription? Subscription { get; set; }

    /// <summary>
    /// Bought for someone else: it does not make the product this account's. What became of it is in the
    /// <see cref="Gift"/> made from it.
    /// </summary>
    [JsonProperty("isGift")]
    public bool IsGift { get; set; }

    /// <summary>For a gift: the friend it is for. Null: the buyer gets a code.</summary>
    [JsonProperty("giftTo")]
    public string? GiftTo { get; set; }
}

/// <summary>What the launcher shows: every product with its price, and whether the caller owns it.</summary>
public sealed class StoreView
{
    /// <summary>False when no payment provider is configured: products are listed, nothing can be bought.</summary>
    [JsonProperty("open")]
    public bool Open { get; set; }

    [JsonProperty("products")]
    public List<StoreProductView> Products { get; set; } = [];
}

public sealed class StoreProductView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("name")]
    public string Name { get; set; } = "";

    [JsonProperty("description")]
    public string? Description { get; set; }

    [JsonProperty("kind")]
    [JsonConverter(typeof(StringEnumConverter))]
    public StoreProductKind Kind { get; set; }

    [JsonProperty("gameId")]
    public string GameId { get; set; } = "";

    /// <summary>Ids of the products that must be owned first.</summary>
    [JsonProperty("requires")]
    public List<string> Requires { get; set; } = [];

    /// <summary>In the currency's smallest unit. Null when the payment provider has no price for the product.</summary>
    [JsonProperty("amount")]
    public long? Amount { get; set; }

    [JsonProperty("currency")]
    public string? Currency { get; set; }

    /// <summary>How often the price is charged, e.g. "year". Null for something bought once.</summary>
    [JsonProperty("interval")]
    public string? Interval { get; set; }

    /// <summary>Announced but not out: it cannot be bought yet.</summary>
    [JsonProperty("comingSoon")]
    public bool ComingSoon { get; set; }

    /// <summary>For a subscription: the caller has one that is not over.</summary>
    [JsonProperty("owned")]
    public bool Owned { get; set; }

    /// <summary>The caller's subscription, when the product is one and they have it.</summary>
    [JsonProperty("subscription")]
    public SubscriptionView? Subscription { get; set; }

    /// <summary>For a subscription the caller does not have: what they would get, and what it costs on top.</summary>
    [JsonProperty("offer")]
    public SubscriptionOfferView? Offer { get; set; }

    /// <summary>For a mystery the caller lacks: when their subscription brings it. Null when it does not.</summary>
    [JsonProperty("includedFrom")]
    public DateTime? IncludedFrom { get; set; }
}

/// <summary>A subscription as offered to one caller: every mystery that is out, and whether it is included.</summary>
public sealed class SubscriptionOfferView
{
    /// <summary>The catch-up fee, paid once with the first payment. Null when the caller lacks nothing.</summary>
    [JsonProperty("catchUpAmount")]
    public long? CatchUpAmount { get; set; }

    /// <summary>How many months after its release an earlier mystery is included.</summary>
    [JsonProperty("catchUpAfterMonths")]
    public int CatchUpAfterMonths { get; set; }

    [JsonProperty("mysteries")]
    public List<OfferedMysteryView> Mysteries { get; set; } = [];
}

public enum OfferedMysteryState
{
    /// <summary>The caller has it already.</summary>
    Owned,

    /// <summary>They get it as soon as they subscribe.</summary>
    Included,

    /// <summary>It is too new: they get it on <see cref="OfferedMysteryView.IncludedFrom"/>.</summary>
    Later,

    /// <summary>The subscription does not bring it.</summary>
    NotIncluded,
}

public sealed class OfferedMysteryView
{
    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    [JsonProperty("state")]
    [JsonConverter(typeof(StringEnumConverter))]
    public OfferedMysteryState State { get; set; }

    [JsonProperty("releasedAt")]
    public DateTime? ReleasedAt { get; set; }

    [JsonProperty("includedFrom")]
    public DateTime? IncludedFrom { get; set; }
}

public sealed class SubscriptionView
{
    [JsonProperty("state")]
    [JsonConverter(typeof(StringEnumConverter))]
    public SubscriptionState State { get; set; }

    [JsonProperty("renews")]
    public bool Renews { get; set; }

    /// <summary>When the paid time is up: the next payment, or the end.</summary>
    [JsonProperty("paidUntil")]
    public DateTime? PaidUntil { get; set; }
}

/// <summary>A page of the payment provider where the subscriber cancels, changes card or sees receipts.</summary>
public sealed class SubscriptionPortalView
{
    [JsonProperty("url")]
    public string Url { get; set; } = "";
}

public sealed class StartCheckoutRequest
{
    [JsonProperty("productId")]
    public string? ProductId { get; set; }

    /// <summary>The version of the terms the buyer was shown and accepted (<see cref="StoreTermsView.Version"/>).</summary>
    [JsonProperty("acceptedTerms")]
    public string? AcceptedTerms { get; set; }
}

/// <summary>The terms of purchase, to show and have accepted before each payment.</summary>
public sealed class StoreTermsView
{
    [JsonProperty("version")]
    public string Version { get; set; } = "";

    /// <summary>Plain text, paragraphs apart by an empty line.</summary>
    [JsonProperty("text")]
    public string Text { get; set; } = "";
}

public sealed class CheckoutView
{
    [JsonProperty("purchaseId")]
    public string PurchaseId { get; set; } = "";

    /// <summary>The payment page, to open in the buyer's browser.</summary>
    [JsonProperty("url")]
    public string Url { get; set; } = "";
}

/// <summary>A purchase as clients see it.</summary>
public sealed class PurchaseView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    [JsonProperty("productId")]
    public string ProductId { get; set; } = "";

    [JsonProperty("productName")]
    public string ProductName { get; set; } = "";

    [JsonProperty("status")]
    [JsonConverter(typeof(StringEnumConverter))]
    public PurchaseStatus Status { get; set; }

    [JsonProperty("provider")]
    public string Provider { get; set; } = "";

    [JsonProperty("paymentId")]
    public string? PaymentId { get; set; }

    [JsonProperty("amount")]
    public long Amount { get; set; }

    [JsonProperty("currency")]
    public string Currency { get; set; } = "";

    [JsonProperty("createdAt")]
    public DateTime CreatedAt { get; set; }

    [JsonProperty("paidAt")]
    public DateTime? PaidAt { get; set; }

    [JsonProperty("termsVersion")]
    public string? TermsVersion { get; set; }

    [JsonProperty("termsAcceptedAt")]
    public DateTime? TermsAcceptedAt { get; set; }

    /// <summary>For a subscription: with the catch-up fee.</summary>
    [JsonProperty("catchUp")]
    public bool CatchUp { get; set; }

    /// <summary>Bought for someone else.</summary>
    [JsonProperty("isGift")]
    public bool IsGift { get; set; }

    public static PurchaseView From(Purchase purchase) => new()
    {
        Id = purchase.Id,
        AccountId = purchase.AccountId,
        ProductId = purchase.ProductId,
        ProductName = purchase.ProductName,
        Status = purchase.Status,
        Provider = purchase.Provider,
        PaymentId = purchase.PaymentId,
        Amount = purchase.Amount,
        Currency = purchase.Currency,
        CreatedAt = purchase.CreatedAt,
        PaidAt = purchase.PaidAt,
        TermsVersion = purchase.TermsVersion,
        TermsAcceptedAt = purchase.TermsAcceptedAt,
        CatchUp = purchase.CatchUp,
        IsGift = purchase.IsGift,
    };
}
