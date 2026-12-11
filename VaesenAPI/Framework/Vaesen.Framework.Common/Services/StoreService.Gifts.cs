using Microsoft.Extensions.Logging;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// Gifts: a purchase whose product becomes someone else's. Paid, it makes one <see cref="Gift"/>, either a friend's at
/// once or a code for whoever the buyer hands it to. Every step may be run again: a payment that was recorded without
/// its gift being made is completed when the buyer next confirms it or looks at their gifts.
/// </summary>
public sealed partial class StoreService
{
    /// <summary><see cref="Purchase.Provider"/> of something received as a gift or with a code.</summary>
    public const string GiftProvider = "gift";

    public const string FriendOwnsIt = "friend_owns_it";
    public const string NotGiftable = "not_giftable";
    public const string CodeUnknown = "code_unknown";
    public const string CodeUsed = "code_used";

    private const int GiftAttempts = 4;

    private static bool IsGiftable(StoreProduct product) => product.Kind is StoreProductKind.Game or StoreProductKind.Mystery;

    public async Task<ResultBase<CheckoutView>> StartGiftCheckoutAsync(string subject, GiftCheckoutRequest? request, string publicUrl, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<CheckoutView>();
        var ready = ReadyToSell(request?.ProductId, request?.TermsVersion ?? request?.AcceptedTerms);
        if (ready is not { Success: true, Result: { } product })
        {
            return ret.Fail(ready.ErrorMessage, ready.ErrorCode);
        }

        if (!IsGiftable(product))
        {
            return ret.Fail($"{product.Name} cannot be given away.", NotGiftable);
        }

        var signedIn = await EnsureAccountAsync(subject, cancellationToken).ConfigureAwait(false);
        if (signedIn is not { Success: true, Result: { } buyer })
        {
            return ret.Fail(signedIn.ErrorMessage, signedIn.ErrorCode);
        }

        var friendId = string.IsNullOrWhiteSpace(request!.FriendAccountId) ? null : request.FriendAccountId.Trim();
        if (friendId is not null)
        {
            var link = (await friends.GetLinksAsync([FriendLink.IdFor(buyer.Id, friendId)], cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (link is not { State: FriendState.Friends } || await accounts.GetAsync(friendId, cancellationToken).ConfigureAwait(false) is not { } friend)
            {
                return ret.Fail("You are not friends with this player.", FriendService.NotFriends);
            }

            if (await HasAsync(friend, product.Id, cancellationToken).ConfigureAwait(false))
            {
                return ret.Fail($"{friend.Username} already has {product.Name}.", FriendOwnsIt);
            }
        }

        try
        {
            // The same page while it is open, as for a purchase for oneself. One that was paid is settled on the way,
            // and then this is a second gift.
            foreach (var pending in (await purchases.ListByAccountAsync(buyer.Id, cancellationToken).ConfigureAwait(false))
                .Where(p => p.IsGift && p.ProductId == product.Id && p.GiftTo == friendId && p.Status == PurchaseStatus.Pending))
            {
                if (await SettleAsync(pending, cancellationToken).ConfigureAwait(false) is { Status: PurchaseStatus.Pending, CheckoutUrl: not null } open)
                {
                    return await AcceptAgainAsync(open, cancellationToken).ConfigureAwait(false);
                }
            }

            return await OpenCheckoutAsync(buyer.Id, product, catchUp: false, publicUrl, purchase =>
            {
                purchase.IsGift = true;
                purchase.GiftTo = friendId;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (PaymentException e)
        {
            logger.LogError(e, "Could not open a payment page for {ProductId} as a gift.", product.Id);
            return ret.Fail("The payment page could not be opened. Try again in a moment.", PaymentFailed);
        }
    }

    public async Task<ResultBase<List<GiftView>>> ListGiftsAsync(string subject, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<List<GiftView>>();
        if (await accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return ret.Ok([]);
        }

        foreach (var paid in (await purchases.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false))
            .Where(p => p is { IsGift: true, Status: PurchaseStatus.Paid }))
        {
            await CompleteGiftAsync(paid, cancellationToken).ConfigureAwait(false);
        }

        var gifts = (await giftStore.ListByBuyerAsync(account.Id, cancellationToken).ConfigureAwait(false)).ToList();
        for (var i = 0; i < gifts.Count; i++)
        {
            if (gifts[i].State != GiftState.Unused)
            {
                continue;
            }

            try
            {
                gifts[i] = await CheckRefundAsync(gifts[i], cancellationToken).ConfigureAwait(false);
            }
            catch (PaymentException e)
            {
                // Shown as it is known. Before the code gives anything the question is asked again.
                logger.LogWarning(e, "Could not ask the payment provider about gift {GiftId}.", gifts[i].Id);
            }
        }

        return ret.Ok(await ShowAsync(gifts, cancellationToken).ConfigureAwait(false));
    }

    public async Task<ResultBase<RedeemedView>> RedeemAsync(string subject, string? typed, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<RedeemedView>();
        if (GiftCodes.Normalize(typed) is not { } code)
        {
            return ret.Fail("There is no such code. Check it and try again.", CodeUnknown);
        }

        var signedIn = await EnsureAccountAsync(subject, cancellationToken).ConfigureAwait(false);
        if (signedIn is not { Success: true, Result: { } account })
        {
            return ret.Fail(signedIn.ErrorMessage, signedIn.ErrorCode);
        }

        for (var attempt = 0; attempt < GiftAttempts; attempt++)
        {
            var gift = await giftStore.GetByCodeAsync(code, cancellationToken).ConfigureAwait(false);
            if (gift is null)
            {
                return ret.Fail("There is no such code. Check it and try again.", CodeUnknown);
            }

            var redeemed = new RedeemedView { ProductId = gift.ProductId, ProductName = gift.ProductName };
            if (gift.State == GiftState.Used && gift.ReceivedBy == account.Id)
            {
                // The answer to the first try was lost on the way, or the account did not get the mystery then.
                await DeliverAsync(ReceivedOf(gift, account.Id), cancellationToken).ConfigureAwait(false);
                return ret.Ok(redeemed);
            }

            if (gift.State != GiftState.Unused)
            {
                return ret.Fail(gift.State == GiftState.Refunded ? "That code is no longer valid." : "That code has been used already.", CodeUsed);
            }

            if (await HasAsync(account, gift.ProductId, cancellationToken).ConfigureAwait(false))
            {
                return ret.Fail($"You already own {gift.ProductName}. The code is still good: give it to someone else.", AlreadyOwned);
            }

            try
            {
                gift = await CheckRefundAsync(gift, cancellationToken).ConfigureAwait(false);
            }
            catch (PaymentException e)
            {
                logger.LogError(e, "Could not ask the payment provider about gift {GiftId}.", gift.Id);
                return ret.Fail("The code could not be checked. Try again in a moment.", PaymentFailed);
            }

            if (gift.State != GiftState.Unused)
            {
                continue;
            }

            gift.State = GiftState.Used;
            gift.ReceivedBy = account.Id;
            gift.ReceivedAt = Now;
            gift.UpdatedBy = account.Id;
            var received = ReceivedOf(gift, account.Id);
            var given = await giftStore.GiveAsync(gift, received, cancellationToken).ConfigureAwait(false);
            if (given.Success)
            {
                logger.LogInformation("Account {AccountId} got {ProductId} with the code of gift {GiftId}.", account.Id, gift.ProductId, gift.Id);
                await DeliverAsync(received, cancellationToken).ConfigureAwait(false);
                return ret.Ok(redeemed);
            }

            if (given.ErrorCode != ErrorCodes.Conflict)
            {
                return ret.Fail(given.ErrorMessage, given.ErrorCode);
            }

            // Someone was first, or the same person with another code: the next look says which.
        }

        return ret.Fail("The code could not be used. Try again.", ErrorCodes.Conflict);
    }

    public async Task<ResultBase<GiftCampaignView>> MakeGiftCodesAsync(MakeGiftCodesRequest? request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<GiftCampaignView>();
        var campaign = (request?.Campaign ?? "").Trim();
        if (campaign.Length is < 3 or > 40 || !campaign.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
        {
            return ret.Fail("A campaign's name is 3 to 40 lowercase letters, digits and dashes.", ErrorCodes.Invalid);
        }

        if (request!.Count is < 1 or > MakeGiftCodesRequest.MaxCount)
        {
            return ret.Fail($"Between 1 and {MakeGiftCodesRequest.MaxCount} codes at a time.", ErrorCodes.Invalid);
        }

        if (Products.FirstOrDefault(p => p.Id == request.ProductId) is not { } product)
        {
            return ret.Fail("There is no such product.", ErrorCodes.NotFound);
        }

        if (!IsGiftable(product))
        {
            return ret.Fail($"{product.Name} cannot be given away.", NotGiftable);
        }

        var made = new List<Gift>();
        while (made.Count < request.Count)
        {
            var gift = new Gift { ProductId = product.Id, ProductName = product.Name, Code = GiftCodes.Create(), Campaign = campaign };
            var created = await giftStore.CreateAsync(gift, cancellationToken).ConfigureAwait(false);
            if (!created.Success)
            {
                return ret.Fail($"{created.ErrorMessage} {made.Count} codes were made before that: list the campaign to see them.", created.ErrorCode);
            }

            made.Add(gift);
        }

        logger.LogInformation("{Count} codes for {ProductId} were made for {Campaign}.", made.Count, product.Id, campaign);
        return ret.Ok(new GiftCampaignView { Campaign = campaign, Gifts = await ShowAsync(made, cancellationToken).ConfigureAwait(false) });
    }

    public async Task<ResultBase<GiftCampaignView>> ListGiftCodesAsync(string campaign, CancellationToken cancellationToken = default) =>
        new ResultBase<GiftCampaignView>().Ok(new GiftCampaignView
        {
            Campaign = campaign,
            Gifts = await ShowAsync(await giftStore.ListByCampaignAsync(campaign, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false),
        });

    public async Task<ResultBase> CloseAccountAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase();
        try
        {
            // First the payment pages that are open, so that nothing is bought behind this; one may have been paid.
            foreach (var pending in (await purchases.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false))
                .Where(p => p is { Status: PurchaseStatus.Pending, CheckoutId: not null }))
            {
                if (await SettleAsync(pending, cancellationToken).ConfigureAwait(false) is { Status: PurchaseStatus.Pending } open)
                {
                    await payments.ExpireCheckoutAsync(open.CheckoutId!, cancellationToken).ConfigureAwait(false);
                    await SettleAsync(open, cancellationToken).ConfigureAwait(false);
                }
            }

            foreach (var running in (await purchases.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false))
                .Where(p => p.Subscription is { Running: true }))
            {
                await payments.CancelSubscriptionAsync(running.Subscription!.Id, cancellationToken).ConfigureAwait(false);
                await ReadSubscriptionAsync(running, cancellationToken).ConfigureAwait(false);
                logger.LogInformation("Subscription {PurchaseId} was ended: its account is being deleted.", running.Id);
            }

            return ret.Ok();
        }
        catch (PaymentException e)
        {
            logger.LogError(e, "Could not end what account {AccountId} pays for.", accountId);
            return ret.Fail("What you pay for could not be ended, so nothing was deleted. Try again in a moment.", PaymentFailed);
        }
    }

    /// <summary>The account has the product: bought, given, from a subscription, or put on it by hand (mysteries).</summary>
    private async Task<bool> HasAsync(Account account, string productId, CancellationToken cancellationToken) =>
        (Products.FirstOrDefault(p => p.Id == productId)?.MysteryId is { Length: > 0 } mysteryId && account.OwnsMystery(mysteryId))
        || Owned(await purchases.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false)).Contains(productId);

    /// <summary>Makes the gift of a purchase that is paid, if that is not done: the friend's at once, else a code for the buyer.</summary>
    private async Task CompleteGiftAsync(Purchase paid, CancellationToken cancellationToken)
    {
        var giftId = ObjectCore.FormatId(ObjectCore.GetDefaultPrefix<Gift>(), GuidOf($"gift/{paid.Id}"));
        for (var attempt = 0; attempt < GiftAttempts; attempt++)
        {
            if (await giftStore.GetAsync(giftId, cancellationToken).ConfigureAwait(false) is not null)
            {
                return;
            }

            var gift = new Gift
            {
                Id = giftId,
                ProductId = paid.ProductId,
                ProductName = paid.ProductName,
                BoughtBy = paid.AccountId,
                PurchaseId = paid.Id,
                CreatedBy = paid.AccountId,
            };

            // They may have got it themselves while the buyer was paying, or have deleted their account.
            var friend = paid.GiftTo is null ? null : await accounts.GetAsync(paid.GiftTo, cancellationToken).ConfigureAwait(false);
            if (friend is not { DeletionStartedAt: null } || await HasAsync(friend, paid.ProductId, cancellationToken).ConfigureAwait(false))
            {
                gift.Code = GiftCodes.Create();
                if ((await giftStore.CreateAsync(gift, cancellationToken).ConfigureAwait(false)).Success)
                {
                    return;
                }

                continue;
            }

            gift.State = GiftState.Given;
            gift.ReceivedBy = friend.Id;
            gift.ReceivedAt = Now;
            var received = ReceivedOf(gift, friend.Id);
            if (!(await giftStore.GiveAsync(gift, received, cancellationToken).ConfigureAwait(false)).Success)
            {
                continue;
            }

            logger.LogInformation("Account {FriendId} got {ProductId} from {AccountId} (purchase {PurchaseId}).", friend.Id, paid.ProductId, paid.AccountId, paid.Id);
            await DeliverAsync(received, cancellationToken).ConfigureAwait(false);
            if (await accounts.GetAsync(paid.AccountId, cancellationToken).ConfigureAwait(false) is { } buyer)
            {
                await friendService.NotifyGiftAsync(friend.Id, buyer, paid.ProductName, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        logger.LogError("Purchase {PurchaseId} is paid, but its gift could not be made. It is tried again when the buyer looks at their gifts.", paid.Id);
    }

    /// <summary>A gift whose buyer got their money back gives nothing any more. Asked of the payment provider while the code is unused.</summary>
    private async Task<Gift> CheckRefundAsync(Gift gift, CancellationToken cancellationToken)
    {
        if (gift.PurchaseId is null
            || await purchases.GetAsync(gift.PurchaseId, cancellationToken).ConfigureAwait(false) is not { PaymentId: { Length: > 0 } paymentId } purchase
            || !await payments.IsRefundedAsync(paymentId, cancellationToken).ConfigureAwait(false))
        {
            return gift;
        }

        gift.State = GiftState.Refunded;
        var saved = await giftStore.UpdateAsync(gift, cancellationToken).ConfigureAwait(false);
        if (!saved.Success)
        {
            return await giftStore.GetAsync(gift.Id, cancellationToken).ConfigureAwait(false) ?? gift;
        }

        purchase.Status = PurchaseStatus.Refunded;
        await purchases.UpdateAsync(purchase, cancellationToken).ConfigureAwait(false);
        logger.LogInformation("Gift {GiftId} was refunded: its code is dead.", gift.Id);
        return gift;
    }

    /// <summary>
    /// The purchase that makes a gift's product the receiver's. The same id for every gift of that product to that
    /// account: two codes at once cannot both be spent on it.
    /// </summary>
    private Purchase ReceivedOf(Gift gift, string accountId) => new()
    {
        Id = ObjectCore.FormatId(ObjectCore.GetDefaultPrefix<Purchase>(), GuidOf($"received/{accountId}/{gift.ProductId}")),
        AccountId = accountId,
        ProductId = gift.ProductId,
        ProductName = gift.ProductName,
        Provider = GiftProvider,
        Status = PurchaseStatus.Paid,
        PaidAt = Now,
        Currency = "eur",
    };

    private async Task<List<GiftView>> ShowAsync(IReadOnlyList<Gift> gifts, CancellationToken cancellationToken)
    {
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var id in gifts.Select(g => g.ReceivedBy).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            names[id] = (await accounts.GetAsync(id, cancellationToken).ConfigureAwait(false))?.Username;
        }

        return gifts.OrderByDescending(g => g.CreatedAt).Select(gift =>
        {
            var receiver = gift.ReceivedBy is null ? null : names[gift.ReceivedBy] ?? "(deleted account)";
            return new GiftView
            {
                Id = gift.Id,
                ProductId = gift.ProductId,
                ProductName = gift.ProductName,
                Code = gift.Code is null ? null : GiftCodes.Show(gift.Code),
                To = gift.State == GiftState.Given ? receiver : null,
                State = gift.State,
                Bought = gift.CreatedAt,
                UsedBy = gift.State == GiftState.Used ? receiver : null,
            };
        }).ToList();
    }
}
