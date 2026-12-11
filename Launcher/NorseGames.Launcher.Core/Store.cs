using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>Where the store is: the API that knows what can be bought and who has bought what.</summary>
public sealed record StoreSettings
{
    public const string DefaultApiUrl = "https://vaesen-api.norsegamingstudio.com/";
    public const string ApiUrlVariable = "NORSEGAMES_API_URL";

    public required Uri ApiUrl { get; init; }

    /// <summary>The built-in address, or what the environment says instead (an API on this machine).</summary>
    public static StoreSettings FromEnvironment()
    {
        var address = Environment.GetEnvironmentVariable(ApiUrlVariable) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : DefaultApiUrl;
        return new StoreSettings { ApiUrl = new Uri(address.EndsWith('/') ? address : address + "/") };
    }
}

/// <summary>One thing the store sells, as it stands for the signed-in player.</summary>
/// <param name="Kind">"Game", "Mystery", "Adventure" or "Subscription".</param>
/// <param name="GameId">The game it is, or belongs to: the game's id in the catalog.</param>
/// <param name="Requires">The ids of the products the player must own first.</param>
/// <param name="Amount">The price in the currency's smallest unit (2999 = 29.99), or null when it has none.</param>
/// <param name="Interval">How often the price is charged, e.g. "year"; null when once.</param>
/// <param name="Subscription">The player's own subscription, when the product is one and they have it.</param>
/// <param name="Offer">For a subscription the player does not have: what it would bring them.</param>
/// <param name="IncludedFrom">For a mystery the player lacks: when their subscription brings it.</param>
/// <param name="ComingSoon">Announced but not out: it has a price and cannot be bought yet.</param>
public sealed record StoreProduct(string Id, string Name, string Description, string Kind, string GameId, IReadOnlyList<string> Requires, long? Amount, string? Currency, bool Owned,
    string? Interval = null, StoreSubscription? Subscription = null, StoreOffer? Offer = null, DateTimeOffset? IncludedFrom = null, bool ComingSoon = false)
{
    /// <summary>It can be bought for somebody else: anything with a price that is paid once.</summary>
    public bool IsGiftable => Amount is not null && Interval is null && !ComingSoon && Kind != "Subscription";

    /// <summary>The price as the player reads it, e.g. "€29.99" or "€59.00 / year". Empty without a price.</summary>
    public string PriceText => MoneyText.Length > 0 && Interval is { Length: > 0 } ? $"{MoneyText} / {Texts.T(Interval)}" : MoneyText;

    private string MoneyText => Money(Amount, Currency);

    /// <summary>An amount in the currency's smallest unit as the player reads it. Empty without one.</summary>
    public static string Money(long? smallest, string? currency)
    {
        if (smallest is not { } amount || string.IsNullOrEmpty(currency))
            return "";
        var code = currency.ToUpperInvariant();
        // Currencies without a smaller unit are counted whole.
        var decimals = code is "JPY" or "KRW" or "ISK" or "HUF" ? 0 : 2;
        var number = (amount / (decimal)Math.Pow(10, decimals)).ToString("N" + decimals, CultureInfo.InvariantCulture);
        return code switch
        {
            "EUR" => "€" + number,
            "USD" => "$" + number,
            "GBP" => "£" + number,
            _ => number + " " + code,
        };
    }
}

/// <summary>What subscribing would bring the player, mystery by mystery.</summary>
/// <param name="CatchUpAmount">Paid once on top, with the first payment, for the mysteries they lack. Null when they lack none.</param>
/// <param name="CatchUpAfterMonths">How long after its release an earlier mystery joins the subscription.</param>
public sealed record StoreOffer(long? CatchUpAmount, int CatchUpAfterMonths, IReadOnlyList<StoreOfferedMystery> Mysteries);

public enum StoreOfferState
{
    NotIncluded,
    Owned,
    /// <summary>The player gets it as soon as they subscribe.</summary>
    Included,
    /// <summary>It is too new: the player gets it on <see cref="StoreOfferedMystery.IncludedFrom"/>.</summary>
    Later,
}

public sealed record StoreOfferedMystery(string ProductId, StoreOfferState State, DateTimeOffset? ReleasedAt = null, DateTimeOffset? IncludedFrom = null);

public enum StoreSubscriptionState
{
    Active,
    /// <summary>The renewal was not paid.</summary>
    PastDue,
    Ended,
}

/// <param name="Renews">It is charged again when the paid time is up.</param>
/// <param name="PaidUntil">When the paid time is up.</param>
public sealed record StoreSubscription(StoreSubscriptionState State, bool Renews, DateTimeOffset? PaidUntil);

/// <param name="Open">False when nothing can be bought right now.</param>
public sealed record StoreListing(bool Open, IReadOnlyList<StoreProduct> Products);

/// <summary>The terms of purchase. The version goes back with the purchase as what the player accepted.</summary>
public sealed record StoreTerms(string Version, string Text);

public enum StoreGiftState
{
    /// <summary>Bought, and its code has not been used.</summary>
    Unused,
    /// <summary>Somebody used the code.</summary>
    Used,
    /// <summary>It went straight to a friend.</summary>
    Given,
    Refunded,
}

/// <summary>Something the player has bought for somebody else.</summary>
/// <param name="Code">What the receiver types in, or null when it went straight to a friend.</param>
/// <param name="To">The friend's NorseID.</param>
/// <param name="UsedBy">The NorseID of whoever used the code.</param>
public sealed record StoreGift(string Id, string ProductId, string ProductName, string? Code, string? To, StoreGiftState State, DateTimeOffset Bought, string? UsedBy);

/// <summary>What a code gave.</summary>
public sealed record StoreRedeemed(string ProductId, string ProductName);

/// <summary>A payment page opened for a purchase.</summary>
public sealed record StoreCheckout(string PurchaseId, Uri Url);

public enum PurchaseState
{
    Pending,
    Paid,
    Expired,
    Refunded,
}

/// <summary>The store said no, or could not be reached. <see cref="Code"/> is the store's own word for why, when it gave one.</summary>
public sealed class StoreException(string message, string? code = null, Exception? inner = null) : Exception(message, inner)
{
    public const string SignedOut = "signed_out";
    public const string AlreadyOwned = "already_owned";

    public string? Code { get; } = code;
}

public interface IStoreClient
{
    Task<StoreListing> GetAsync(CancellationToken ct = default);

    /// <summary>The terms the player has to accept before paying.</summary>
    Task<StoreTerms> GetTermsAsync(CancellationToken ct = default);

    /// <summary>Opens a payment page for a product.</summary>
    /// <param name="acceptedTerms">The version of the terms the player accepted.</param>
    Task<StoreCheckout> StartCheckoutAsync(string productId, string acceptedTerms, CancellationToken ct = default);

    /// <summary>Opens a payment page for a gift, confirmed like any purchase.</summary>
    /// <param name="friendAccountId">Who gets it, or null for a code to give away.</param>
    Task<StoreCheckout> StartGiftCheckoutAsync(string productId, string acceptedTerms, string? friendAccountId, CancellationToken ct = default);

    /// <summary>What the player has bought for others, the latest first.</summary>
    Task<IReadOnlyList<StoreGift>> GetGiftsAsync(CancellationToken ct = default);

    /// <summary>Uses a code: what it is for is the player's from now on.</summary>
    Task<StoreRedeemed> RedeemAsync(string code, CancellationToken ct = default);

    /// <summary>How a purchase stands now.</summary>
    Task<PurchaseState> ConfirmAsync(string purchaseId, CancellationToken ct = default);

    /// <summary>Opens a page where the player cancels their subscription, changes card or sees receipts. Gives its address.</summary>
    Task<Uri> OpenSubscriptionPageAsync(CancellationToken ct = default);
}

/// <summary>The store over HTTP, as the signed-in player.</summary>
/// <param name="accessToken">A token that shows the API who the player is; null when nobody is signed in.</param>
public sealed class StoreClient(StoreSettings settings, HttpClient http, Func<CancellationToken, Task<string?>> accessToken) : IStoreClient
{
    public async Task<StoreListing> GetAsync(CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Get, "api/store", null, ct);
        var products = new List<StoreProduct>();
        foreach (var p in result.GetProperty("products").EnumerateArray())
        {
            products.Add(new StoreProduct(
                Text(p, "id") ?? throw Unreadable(),
                Text(p, "name") ?? "",
                Text(p, "description") ?? "",
                Text(p, "kind") ?? "",
                Text(p, "gameId") ?? "",
                p.TryGetProperty("requires", out var requires) && requires.ValueKind == JsonValueKind.Array
                    ? requires.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String).Select(id => id.GetString()!).ToList()
                    : [],
                p.TryGetProperty("amount", out var amount) && amount.ValueKind == JsonValueKind.Number ? amount.GetInt64() : null,
                Text(p, "currency"),
                p.TryGetProperty("owned", out var owned) && owned.ValueKind == JsonValueKind.True,
                Text(p, "interval"),
                p.TryGetProperty("subscription", out var subscription) && subscription.ValueKind == JsonValueKind.Object ? Subscription(subscription) : null,
                p.TryGetProperty("offer", out var offer) && offer.ValueKind == JsonValueKind.Object ? Offer(offer) : null,
                Date(p, "includedFrom"),
                p.TryGetProperty("comingSoon", out var coming) && coming.ValueKind == JsonValueKind.True));
        }
        return new StoreListing(result.TryGetProperty("open", out var open) && open.ValueKind == JsonValueKind.True, products);
    }

    public async Task<StoreTerms> GetTermsAsync(CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Get, "api/store/terms", null, ct);
        return Text(result, "version") is { Length: > 0 } version && Text(result, "text") is { Length: > 0 } text
            ? new StoreTerms(version, text)
            : throw Unreadable();
    }

    public async Task<StoreCheckout> StartCheckoutAsync(string productId, string acceptedTerms, CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Post, "api/store/checkout", new { productId, acceptedTerms }, ct);
        return Text(result, "purchaseId") is { } purchaseId ? new StoreCheckout(purchaseId, Page(result)) : throw Unreadable();
    }

    public async Task<StoreCheckout> StartGiftCheckoutAsync(string productId, string acceptedTerms, string? friendAccountId, CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Post, "api/store/gifts/checkout", new { productId, termsVersion = acceptedTerms, friendAccountId }, ct);
        return Text(result, "purchaseId") is { } purchaseId ? new StoreCheckout(purchaseId, Page(result)) : throw Unreadable();
    }

    public async Task<IReadOnlyList<StoreGift>> GetGiftsAsync(CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Get, "api/store/gifts", null, ct, JsonValueKind.Array);
        return [.. result.EnumerateArray().Select(gift => new StoreGift(
            Text(gift, "id") ?? throw Unreadable(),
            Text(gift, "productId") ?? "",
            Text(gift, "productName") ?? "",
            Text(gift, "code"),
            Text(gift, "to"),
            Enum.TryParse<StoreGiftState>(Text(gift, "state"), ignoreCase: true, out var state) ? state : throw Unreadable(),
            Date(gift, "bought") ?? DateTimeOffset.UnixEpoch,
            Text(gift, "usedBy")))];
    }

    public async Task<StoreRedeemed> RedeemAsync(string code, CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Post, "api/store/codes/redeem", new { code }, ct);
        return new StoreRedeemed(Text(result, "productId") ?? throw Unreadable(), Text(result, "productName") ?? "");
    }

    public async Task<Uri> OpenSubscriptionPageAsync(CancellationToken ct = default) =>
        Page(await SendAsync(HttpMethod.Post, "api/store/subscription/portal", null, ct));

    /// <summary>The "url" of an answer, to open in the browser: a secure web address, or one on this machine.</summary>
    private static Uri Page(JsonElement result) =>
        Uri.TryCreate(Text(result, "url"), UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
            ? url
            : throw Unreadable();

    private static StoreSubscription Subscription(JsonElement s) => new(
        Enum.TryParse<StoreSubscriptionState>(Text(s, "state"), ignoreCase: true, out var state) ? state : throw Unreadable(),
        s.TryGetProperty("renews", out var renews) && renews.ValueKind == JsonValueKind.True,
        Date(s, "paidUntil"));

    private static StoreOffer Offer(JsonElement o) => new(
        o.TryGetProperty("catchUpAmount", out var fee) && fee.ValueKind == JsonValueKind.Number ? fee.GetInt64() : null,
        o.TryGetProperty("catchUpAfterMonths", out var months) && months.ValueKind == JsonValueKind.Number ? months.GetInt32() : 0,
        o.TryGetProperty("mysteries", out var mysteries) && mysteries.ValueKind == JsonValueKind.Array
            ? mysteries.EnumerateArray().Select(m => new StoreOfferedMystery(
                Text(m, "productId") ?? throw Unreadable(),
                // A state this launcher does not know promises nothing.
                Enum.TryParse<StoreOfferState>(Text(m, "state"), ignoreCase: true, out var state) ? state : StoreOfferState.NotIncluded,
                Date(m, "releasedAt"),
                Date(m, "includedFrom"))).ToList()
            : []);

    private static DateTimeOffset? Date(JsonElement element, string name) =>
        DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;

    public async Task<PurchaseState> ConfirmAsync(string purchaseId, CancellationToken ct = default)
    {
        var result = await SendAsync(HttpMethod.Post, $"api/store/purchases/{Uri.EscapeDataString(purchaseId)}/confirm", null, ct);
        return Enum.TryParse<PurchaseState>(Text(result, "status"), ignoreCase: true, out var state) ? state : throw Unreadable();
    }

    /// <summary>Every answer of the API is { success, result, errorMessage, errorCode }: gives the result, or throws what it says.</summary>
    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct, JsonValueKind expected = JsonValueKind.Object)
    {
        var token = await accessToken(ct) ?? throw new StoreException(Texts.T("Sign in to use the store."), StoreException.SignedOut);
        using var request = new HttpRequestMessage(method, new Uri(settings.ApiUrl, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new StoreException(Texts.T("The store does not know this sign-in. Sign out and sign in again."), StoreException.SignedOut);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw Unreadable();
            if (!response.IsSuccessStatusCode || !root.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True)
                throw new StoreException(Text(root, "errorMessage") is { Length: > 0 } message ? Texts.T(message) : Texts.T("The store could not do that right now."), Text(root, "errorCode"));
            return root.TryGetProperty("result", out var result) && result.ValueKind == expected ? result.Clone() : throw Unreadable();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new StoreException(Texts.T("The store cannot be reached right now."), null, e);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static StoreException Unreadable() => new(Texts.T("The store gave an answer the launcher does not understand."));
}
