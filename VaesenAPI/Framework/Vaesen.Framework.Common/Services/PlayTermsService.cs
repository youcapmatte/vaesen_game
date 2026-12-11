using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// The terms for playing: agreements in the database, each for a group of players (<see cref="PlayTerms.Key"/>), and
/// who accepted which version when. The game shows what is pending on its login screen; nobody gets into the game
/// with something pending. Nothing is pending as long as nothing has been published.
/// (The terms of purchase are something else: <see cref="PurchaseTerms"/>.)
/// </summary>
public interface IPlayTermsService
{
    /// <summary>The version in force of each agreement that is for the account and not accepted by it, the game's first.</summary>
    Task<IReadOnlyList<PlayTermsView>> GetPendingAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the account accepts these, as far as they are in force and for it, and returns what is still
    /// pending: a version published while the player was reading is not accepted with the one they read.
    /// </summary>
    Task<IReadOnlyList<PlayTermsView>> AcceptAsync(Account account, IReadOnlyCollection<string> termsIds, CancellationToken cancellationToken = default);

    /// <summary>Back office: what the account has accepted and when, and what is pending.</summary>
    Task<AccountPlayTerms> GetForAccountAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>Back office: every version of every agreement.</summary>
    Task<IReadOnlyList<PlayTermsView>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Back office: publishes the next version of an agreement. Everyone it is for has to accept it.</summary>
    Task<ResultBase<PlayTermsView>> PublishAsync(PublishPlayTermsRequest request, CancellationToken cancellationToken = default);
}

public sealed class PlayTermsService(
    IPlayTermsStore terms, IPurchaseStore purchases, IOptions<StoreOptions> store, TimeProvider timeProvider) : IPlayTermsService
{
    /// <summary>The error code when someone with pending terms tries to get into the game.</summary>
    public const string TermsRequired = "play_terms_required";

    public const string TermsRequiredMessage = "There are new terms for playing. Log out and sign in again to read and accept them.";

    private const int MaxTitleLength = 120;

    /// <summary>A table item holds 400 KB.</summary>
    private const int MaxTextLength = 100_000;

    private const int UnknownKey = -1;

    public async Task<IReadOnlyList<PlayTermsView>> GetPendingAsync(Account account, CancellationToken cancellationToken = default)
    {
        var pending = await FindPendingAsync(account, cancellationToken).ConfigureAwait(false);
        if (pending.Count == 0)
        {
            return [];
        }

        var before = (await terms.ListAcceptancesAsync(account.Id, cancellationToken).ConfigureAwait(false))
            .Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        return [.. pending.Select(t => PlayTermsView.Of(t, before.Contains(t.Key)))];
    }

    public async Task<IReadOnlyList<PlayTermsView>> AcceptAsync(
        Account account, IReadOnlyCollection<string> termsIds, CancellationToken cancellationToken = default)
    {
        var pending = await FindPendingAsync(account, cancellationToken).ConfigureAwait(false);
        foreach (var accepted in pending.Where(t => termsIds.Contains(t.Id, StringComparer.Ordinal)))
        {
            var saved = await terms.AcceptAsync(PlayTermsAcceptance.Of(account.Id, accepted), cancellationToken).ConfigureAwait(false);
            if (!saved.Success && saved.ErrorCode != ErrorCodes.Conflict)
            {
                throw new InvalidOperationException($"Could not store that {account.Id} accepted {accepted.Id}: {saved.ErrorMessage}");
            }
        }

        return await GetPendingAsync(account, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AccountPlayTerms> GetForAccountAsync(Account account, CancellationToken cancellationToken = default) => new()
    {
        Accepted = await terms.ListAcceptancesAsync(account.Id, cancellationToken).ConfigureAwait(false),
        Pending = await GetPendingAsync(account, cancellationToken).ConfigureAwait(false),
    };

    public async Task<IReadOnlyList<PlayTermsView>> ListAsync(CancellationToken cancellationToken = default) =>
        [.. (await terms.ListTermsAsync(cancellationToken).ConfigureAwait(false)).Select(t => PlayTermsView.Of(t))];

    public async Task<ResultBase<PlayTermsView>> PublishAsync(PublishPlayTermsRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<PlayTermsView>();
        var key = (request.Key ?? "").Trim();
        var title = (request.Title ?? "").Trim();
        var text = (request.Text ?? "").ReplaceLineEndings("\n").Trim();

        if (OrderOf(key) == UnknownKey)
        {
            return ret.Fail(
                $"Unknown terms '{key}'. Expected '{PlayTerms.Game}', '{PlayTerms.Mysteries}', '{PlayTerms.Subscription}' or a product's id in the store.",
                ErrorCodes.Invalid);
        }

        if (title.Length is 0 or > MaxTitleLength)
        {
            return ret.Fail($"Give the terms a title of at most {MaxTitleLength} characters.", ErrorCodes.Invalid);
        }

        if (text.Length is 0 or > MaxTextLength)
        {
            return ret.Fail($"Give the terms a text of at most {MaxTextLength} characters.", ErrorCodes.Invalid);
        }

        var current = (await ListInForceAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(t => t.Key == key);
        if (current is not null && current.Title == title && current.Text == text)
        {
            return ret.Fail($"This is what version {current.Number} already says. Nothing was published.", ErrorCodes.Conflict);
        }

        var next = new PlayTerms { Key = key, Number = (current?.Number ?? 0) + 1, Title = title, Text = text };
        var saved = await terms.PublishAsync(next, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(PlayTermsView.Of(next)) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    private async Task<IReadOnlyList<PlayTerms>> FindPendingAsync(Account account, CancellationToken cancellationToken)
    {
        var inForce = await ListInForceAsync(cancellationToken).ConfigureAwait(false);
        if (inForce.Count == 0)
        {
            return [];
        }

        var ids = inForce.Select(t => PlayTermsAcceptance.IdFor(account.Id, t.Id)).ToList();
        var accepted = (await terms.GetAcceptancesAsync(ids, cancellationToken).ConfigureAwait(false))
            .Select(a => a.TermsId).ToHashSet(StringComparer.Ordinal);
        var open = inForce.Where(t => !accepted.Contains(t.Id)).ToList();

        // What the account has is only looked up when it matters: the game's own terms are for everyone.
        if (open.All(t => t.Key == PlayTerms.Game))
        {
            return open;
        }

        var keys = await KeysOfAsync(account, cancellationToken).ConfigureAwait(false);
        return [.. open.Where(t => keys.Contains(t.Key)).OrderBy(t => OrderOf(t.Key)).ThenBy(t => t.Key, StringComparer.Ordinal)];
    }

    /// <summary>The highest version of each agreement.</summary>
    private async Task<IReadOnlyList<PlayTerms>> ListInForceAsync(CancellationToken cancellationToken) =>
        [.. (await terms.ListTermsAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(t => t.Key, StringComparer.Ordinal)
            .Select(g => g.MaxBy(t => t.Number)!)];

    /// <summary>The agreements that are for this account.</summary>
    private async Task<HashSet<string>> KeysOfAsync(Account account, CancellationToken cancellationToken)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { PlayTerms.Game };
        if (account.OwnedMysteryIds.Count > 0)
        {
            keys.Add(PlayTerms.Mysteries);
        }

        // A mystery can also have been given by hand, without a purchase.
        keys.UnionWith(store.Value.Products.Where(p => p.MysteryId is not null && account.OwnsMystery(p.MysteryId)).Select(p => p.Id));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var bought in await purchases.ListByAccountAsync(account.Id, cancellationToken).ConfigureAwait(false))
        {
            if (bought.Status != PurchaseStatus.Paid || bought.IsGift || bought.Subscription?.StateAt(now) == SubscriptionState.Ended)
            {
                continue;
            }

            keys.Add(bought.ProductId);
            if (bought.Subscription is not null)
            {
                keys.Add(PlayTerms.Subscription);
            }
        }

        return keys;
    }

    /// <summary>Where an agreement comes in the list: the game's, the subscription's, the mysteries', single products'.</summary>
    private int OrderOf(string key) => key switch
    {
        PlayTerms.Game => 0,
        PlayTerms.Subscription => 1,
        PlayTerms.Mysteries => 2,
        _ when store.Value.Products.Any(p => p.Id == key) => 3,
        _ => UnknownKey,
    };
}
