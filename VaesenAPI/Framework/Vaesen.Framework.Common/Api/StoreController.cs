using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// The store, for the launcher: what can be bought, buying it, and what the signed-in person owns.
/// Everything under api/store is outside the access key (<see cref="Core.Middleware.AccessKeyMiddleware"/>):
/// its callers are a signed-in person, the payment provider (by signature) or a browser coming back from paying.
/// </summary>
[ApiController]
public sealed class StoreController(IStoreService store, IOptions<StoreOptions> options) : ControllerBase
{
    private const string SignatureHeader = "Stripe-Signature";

    private string PublicUrl => string.IsNullOrWhiteSpace(options.Value.PublicUrl) ? $"{Request.Scheme}://{Request.Host}" : options.Value.PublicUrl;

    [Authorize(Policy = Policies.Player)]
    [HttpGet("api/store")]
    public async Task<ActionResult<ResultBase<StoreView>>> Get(CancellationToken cancellationToken) =>
        this.ToActionResult(await store.GetStoreAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false));

    /// <summary>The terms of purchase, for anyone to read.</summary>
    [AllowAnonymous]
    [HttpGet("api/store/terms")]
    public ActionResult<ResultBase<StoreTermsView>> Terms() => this.ToActionResult(store.GetTerms());

    /// <summary>One version of the terms of purchase as a web page: what the payment page links to.</summary>
    [AllowAnonymous]
    [HttpGet("api/store/terms/{version}")]
    public IActionResult TermsPage([FromRoute] string version)
    {
        if (PurchaseTerms.Find(version) is not { } text)
        {
            return NotFound();
        }

        return Content(Page("Terms of purchase", text, "terms"), "text/html", Encoding.UTF8);
    }

    /// <summary>
    /// Opens a payment page for a product, for a buyer who has accepted the terms of purchase. The launcher shows
    /// <see cref="CheckoutView.Url"/> in the browser.
    /// </summary>
    [Authorize(Policy = Policies.Player)]
    [HttpPost("api/store/checkout")]
    public async Task<ActionResult<ResultBase<CheckoutView>>> Checkout([FromBody] StartCheckoutRequest? request, CancellationToken cancellationToken)
    {
        var result = await store.StartCheckoutAsync(User.GetSubject(), request?.ProductId, request?.AcceptedTerms, PublicUrl, cancellationToken).ConfigureAwait(false);
        return result.Success || result.ErrorCode is not (StoreService.AlreadyOwned or StoreService.ProductRequired)
            ? this.ToActionResult(result)
            : StatusCode(StatusCodes.Status409Conflict, result);
    }

    /// <summary>
    /// As checkout, for someone else: a friend, or without one a code. Error codes: those of checkout, and
    /// not_friends, friend_owns_it, not_giftable.
    /// </summary>
    [Authorize(Policy = Policies.Player)]
    [HttpPost("api/store/gifts/checkout")]
    public async Task<ActionResult<ResultBase<CheckoutView>>> GiftCheckout([FromBody] GiftCheckoutRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.StartGiftCheckoutAsync(User.GetSubject(), request, PublicUrl, cancellationToken).ConfigureAwait(false));

    /// <summary>What the caller has bought for others, with the codes.</summary>
    [Authorize(Policy = Policies.Player)]
    [HttpGet("api/store/gifts")]
    public async Task<ActionResult<ResultBase<List<GiftView>>>> Gifts(CancellationToken cancellationToken) =>
        this.ToActionResult(await store.ListGiftsAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false));

    /// <summary>Uses a code. Error codes: code_unknown, code_used, already_owned, too_many_tries.</summary>
    [Authorize(Policy = Policies.Player)]
    [EnableRateLimiting(AccountLimits.Codes)]
    [HttpPost("api/store/codes/redeem")]
    public async Task<ActionResult<ResultBase<RedeemedView>>> Redeem([FromBody] RedeemCodeRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.RedeemAsync(User.GetSubject(), request?.Code, cancellationToken).ConfigureAwait(false));

    /// <summary>Back office: makes codes for testers or a campaign (Scripts/MakeGiftCodes.ps1). Not under api/store, so inside the access key.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("api/gift-codes")]
    public async Task<ActionResult<ResultBase<GiftCampaignView>>> MakeCodes([FromBody] MakeGiftCodesRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.MakeGiftCodesAsync(request, cancellationToken).ConfigureAwait(false));

    /// <summary>Back office: a campaign's codes, and which are used.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpGet("api/gift-codes/{campaign}")]
    public async Task<ActionResult<ResultBase<GiftCampaignView>>> Codes([FromRoute] string campaign, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.ListGiftCodesAsync(campaign, cancellationToken).ConfigureAwait(false));

    /// <summary>How a purchase stands. The launcher asks this while the buyer is on the payment page.</summary>
    [Authorize(Policy = Policies.Player)]
    [HttpPost("api/store/purchases/{purchaseId}/confirm")]
    public async Task<ActionResult<ResultBase<PurchaseView>>> Confirm([FromRoute] string purchaseId, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.ConfirmAsync(User.GetSubject(), purchaseId, cancellationToken).ConfigureAwait(false));

    [Authorize(Policy = Policies.Player)]
    [HttpGet("api/store/purchases")]
    public async Task<ActionResult<ResultBase<List<PurchaseView>>>> Purchases(CancellationToken cancellationToken) =>
        this.ToActionResult(await store.ListAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false));

    /// <summary>Opens Stripe's page where the caller cancels their subscription, changes card or sees receipts.</summary>
    [Authorize(Policy = Policies.Player)]
    [HttpPost("api/store/subscription/portal")]
    public async Task<ActionResult<ResultBase<SubscriptionPortalView>>> Portal(CancellationToken cancellationToken) =>
        this.ToActionResult(await store.OpenPortalAsync(User.GetSubject(), PublicUrl, cancellationToken).ConfigureAwait(false));

    /// <summary>Back office: every purchase of an account. Under api/accounts, so inside the access key.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpGet("api/accounts/{accountId}/purchases")]
    public async Task<ActionResult<ResultBase<List<PurchaseView>>>> PurchasesOfAccount([FromRoute] string accountId, CancellationToken cancellationToken) =>
        this.ToActionResult(await store.ListForAccountAsync(accountId, cancellationToken).ConfigureAwait(false));

    /// <summary>Stripe's webhook. Anyone can call it; only calls with Stripe's signature do anything.</summary>
    [AllowAnonymous]
    [HttpPost("api/store/stripe/webhook")]
    public async Task<ActionResult<ResultBase>> Webhook(CancellationToken cancellationToken)
    {
        // The signature is over the body as it was sent, byte for byte: read it raw, not as a model.
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var payload = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        var result = await store.HandleEventAsync(payload, Request.Headers[SignatureHeader].ToString(), cancellationToken).ConfigureAwait(false);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>Where the payment page sends the buyer afterwards: a page that says to go back to the launcher.</summary>
    [AllowAnonymous]
    [HttpGet("api/store/checkout/return")]
    public ContentResult Return([FromQuery] string? result)
    {
        var (title, text) = result switch
        {
            "paid" => ("Thank you", "Your payment is done. You can close this page and go back to the Norse Launcher."),
            "managed" => ("All done", "You can close this page and go back to the Norse Launcher."),
            _ => ("Nothing was bought", "The payment was cancelled. You can close this page and go back to the Norse Launcher."),
        };
        return Content(Page(title, text), "text/html", Encoding.UTF8);
    }

    private static string Page(string title, string text, string kind = "message") => $$"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{WebUtility.HtmlEncode(title)}} - Norse Games</title>
        <style>
        body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #14161a; color: #e8e4da; font: 16px/1.5 system-ui, sans-serif; }
        main { max-width: 28rem; padding: 2rem; text-align: center; }
        h1 { font-size: 1.6rem; margin: 0 0 .75rem; }
        p { margin: 0; color: #b9b4a8; }
        .terms { max-width: 42rem; text-align: left; }
        .terms p { white-space: pre-line; }
        </style>
        </head>
        <body><main class="{{kind}}"><h1>{{WebUtility.HtmlEncode(title)}}</h1><p>{{WebUtility.HtmlEncode(text)}}</p></main></body>
        </html>
        """;
}
