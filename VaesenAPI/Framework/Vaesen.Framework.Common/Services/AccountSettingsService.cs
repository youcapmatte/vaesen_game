using Microsoft.Extensions.Logging;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// What a player does with their own account: look at it, choose a NorseID, change how they sign in, get everything
/// that is kept about them, delete it. The caller is always the account's owner.
/// </summary>
public interface IAccountSettingsService
{
    Task<ResultBase<AccountView>> GetAsync(Account caller, CancellationToken cancellationToken = default);

    /// <summary>
    /// Once in <see cref="AccountSettingsService.NorseIdEvery"/>. The name the caller has already changes nothing, but
    /// is written again wherever it was copied, in case that was stopped half-way.
    /// </summary>
    Task<ResultBase<AccountView>> SetNorseIdAsync(Account caller, string? norseId, CancellationToken cancellationToken = default);

    Task<ResultBase<AccountView>> SetEmailAsync(Account caller, string? email, string? password, CancellationToken cancellationToken = default);

    Task<ResultBase<AccountView>> SetTwoStepAsync(Account caller, bool enabled, string? password, CancellationToken cancellationToken = default);

    Task<ResultBase<bool>> SignOutEverywhereAsync(Account caller, string? password, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the account and everything that says whose it was. What was paid stays in the purchases, which name
    /// only the account's id. If it stops half-way it goes on when asked again.
    /// </summary>
    Task<ResultBase<bool>> DeleteAsync(Account caller, string? password, string? norseId, CancellationToken cancellationToken = default);

    Task<ResultBase<AccountData>> CollectAsync(Account caller, CancellationToken cancellationToken = default);
}

public sealed class AccountSettingsService(
    IAccountStore accounts,
    IAccountService accountService,
    IIdentityProvider identity,
    IPlayerProfileSource profiles,
    IGuildService guilds,
    ICharacterService characterService,
    ICharacterStore characters,
    IFriendService friends,
    IStoreService store,
    IPlayTermsStore terms,
    IProblemReportStore reports,
    IReportStorage reportStorage,
    TimeProvider timeProvider,
    ILogger<AccountSettingsService> logger) : IAccountSettingsService
{
    public const string WrongPassword = "wrong_password";
    public const string NotConfigured = "not_configured";
    public const string LeadsGuilds = "leads_guilds";
    public const string TooSoon = "too_soon";

    /// <summary>The sign-in service did not answer. Nothing was changed, or it can be asked for again.</summary>
    public const string SignInUnavailable = "sign_in_unavailable";

    public static readonly TimeSpan NorseIdEvery = TimeSpan.FromDays(30);

    private const int Attempts = 8;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>The API can change the sign-in of people with a password in Auth0; not of those who come by way of another service.</summary>
    private bool IsManaged(Account account) =>
        identity.IsConfigured && account.Auth0UserId?.StartsWith("auth0|", StringComparison.Ordinal) == true;

    public async Task<ResultBase<AccountView>> GetAsync(Account caller, CancellationToken cancellationToken = default)
    {
        IdentityUser? user = null;
        if (IsManaged(caller))
        {
            try
            {
                user = await identity.GetUserAsync(caller.Auth0UserId!, cancellationToken).ConfigureAwait(false);
            }
            catch (IdentityProviderException e)
            {
                logger.LogWarning(e, "The account page shows what the API has: the sign-in service did not answer.");
            }
        }

        return await ViewAsync(caller, user, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<AccountView>> SetNorseIdAsync(Account caller, string? norseId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<AccountView>();
        norseId = (norseId ?? "").Trim();
        if (!AccountService.IsUsername(norseId))
        {
            return ret.Fail("A NorseID is 3-24 characters: letters, digits, '_' or '-'.", ErrorCodes.Invalid);
        }

        var account = caller;
        var previous = account.Username;
        if (!string.Equals(norseId, previous, StringComparison.Ordinal))
        {
            if (ChangeableAt(account) is { } from)
            {
                return ret.Fail($"You can choose another NorseID from {from:yyyy-MM-dd}.", TooSoon);
            }

            var saved = new ResultBase();
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                account.Username = norseId;
                account.NorseIdChangedAt = Now;
                account.UpdatedBy = account.Id;
                saved = await accounts.RenameAsync(account, previous, cancellationToken).ConfigureAwait(false);
                if (saved.Success || saved.ErrorCode != ErrorCodes.Conflict
                    || await accounts.GetAsync(caller.Id, cancellationToken).ConfigureAwait(false) is not { } current)
                {
                    break;
                }

                // Something else on the account was changed meanwhile, such as a guild: again, from what it is now.
                account = current;
                previous = current.Username;
            }

            if (!saved.Success)
            {
                return ret.Fail(saved.ErrorCode == AccountRepository.UsernameTaken ? "Someone else has that NorseID." : saved.ErrorMessage, saved.ErrorCode);
            }
        }

        // Guilds and invitations read names from the accounts; friends' lists and notifications have copies.
        await friends.FollowNameAsync(account, cancellationToken).ConfigureAwait(false);
        return await GetAsync(account, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase<AccountView>> SetEmailAsync(Account caller, string? email, string? password, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<AccountView>();
        email = (email ?? "").Trim();
        if (!AccountService.IsEmail(email))
        {
            return ret.Fail("That is not an e-mail address.", ErrorCodes.Invalid);
        }

        return await AsOwnerAsync(caller, password, async user =>
        {
            var isSame = string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase);
            if (isSame && string.Equals(caller.Email, email, StringComparison.OrdinalIgnoreCase))
            {
                return ret.Fail("That is your address already.", ErrorCodes.Invalid);
            }

            if ((await accounts.GetByEmailAsync(email, cancellationToken).ConfigureAwait(false) is { } other && other.Id != caller.Id)
                || (!isSame && await identity.IsEmailTakenAsync(email, user.Id, cancellationToken).ConfigureAwait(false))
                || (!isSame && !await identity.SetEmailAsync(user.Id, email, cancellationToken).ConfigureAwait(false)))
            {
                return ret.Fail("Another account has that e-mail address.", AccountRepository.EmailTaken);
            }

            // The address to sign in with is changed; now the API's copy. If that fails, asking again comes past here.
            var saved = new ResultBase<Account>();
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                saved = await accountService.SetEmailAsync(caller.Id, email, cancellationToken).ConfigureAwait(false);
                if (saved.Success || saved.ErrorCode != ErrorCodes.Conflict)
                {
                    break;
                }
            }

            return saved is { Success: true, Result: { } account }
                ? await ViewAsync(account, user with { Email = email, EmailVerified = isSame && user.EmailVerified }, cancellationToken).ConfigureAwait(false)
                : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<ResultBase<AccountView>> SetTwoStepAsync(Account caller, bool enabled, string? password, CancellationToken cancellationToken = default) =>
        enabled && identity is { IsConfigured: true, HasTwoStep: false }
        ? Task.FromResult(new ResultBase<AccountView>().Fail("Two-step sign-in is not available yet.", NotConfigured))
        : AsOwnerAsync(caller, password, async user =>
        {
            await identity.SetTwoStepAsync(user.Id, enabled, cancellationToken).ConfigureAwait(false);
            var account = await ChangeAsync(caller, a => a.TwoStep = enabled, cancellationToken).ConfigureAwait(false);
            return await ViewAsync(account, user with { TwoStep = enabled }, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<ResultBase<bool>> SignOutEverywhereAsync(Account caller, string? password, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(caller, password, async user =>
        {
            await identity.SignOutEverywhereAsync(user.Id, cancellationToken).ConfigureAwait(false);
            return new ResultBase<bool>().Ok(true);
        }, cancellationToken);

    public async Task<ResultBase<bool>> DeleteAsync(Account caller, string? password, string? norseId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<bool>();
        if (!string.Equals((norseId ?? "").Trim(), caller.Username, StringComparison.OrdinalIgnoreCase))
        {
            return ret.Fail("Type your own NorseID to delete the account.", ErrorCodes.Invalid);
        }

        try
        {
            // Asked again after it stopped when the sign-in was gone already: there is no password to check any more,
            // and the token is the owner's from before.
            if (caller.DeletionStartedAt is not null && IsManaged(caller)
                && await identity.GetUserAsync(caller.Auth0UserId!, cancellationToken).ConfigureAwait(false) is null)
            {
                return await EraseAsync(caller, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IdentityProviderException e)
        {
            return Unavailable<bool>(e);
        }

        return await AsOwnerAsync(caller, password, _ => EraseAsync(caller, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The steps of deleting, in an order where each may be done twice and the account, which is what leads here, goes
    /// last. What can refuse comes first, before anything is gone.
    /// </summary>
    private async Task<ResultBase<bool>> EraseAsync(Account account, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<bool>();
        if ((await LedGuildsAsync(account, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return ret.Fail("You lead a guild with other members. Make one of them guild master first.", LeadsGuilds);
        }

        // 1. Nothing is charged any more.
        var closed = await store.CloseAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        if (!closed.Success)
        {
            return ret.Fail(closed.ErrorMessage, closed.ErrorCode);
        }

        // From here there is no way back, and nothing but this works with the account (AccountService.SignInAsync).
        account = await ChangeAsync(account, a => a.DeletionStartedAt ??= Now, cancellationToken).ConfigureAwait(false);

        // 2. The guilds with nobody else in them, and in the others the characters that are this player's.
        var left = await LeaveGuildsAsync(account, cancellationToken).ConfigureAwait(false);
        if (!left.Success)
        {
            return ret.Fail(left.ErrorMessage, left.ErrorCode);
        }

        // 3. Friends, messages, notifications, accepted terms and problem reports.
        await friends.EraseAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
        await terms.EraseAcceptancesAsync(
            (await terms.ListAcceptancesAsync(account.Id, cancellationToken).ConfigureAwait(false)).Select(a => a.Id).ToList(), cancellationToken).ConfigureAwait(false);
        foreach (var report in await reports.ListReportsAsync(account.Id, cancellationToken).ConfigureAwait(false))
        {
            if (reportStorage.IsConfigured)
            {
                await reportStorage.DeleteAsync(report.Id, cancellationToken).ConfigureAwait(false);
            }

            await reports.EraseReportsAsync([report.Id], cancellationToken).ConfigureAwait(false);
        }

        // 4. The sign-in.
        try
        {
            await identity.DeleteUserAsync(account.Auth0UserId!, cancellationToken).ConfigureAwait(false);
        }
        catch (IdentityProviderException e)
        {
            return Unavailable<bool>(e);
        }

        // 5. The account.
        var erased = new ResultBase();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (await accounts.GetAsync(account.Id, cancellationToken).ConfigureAwait(false) is not { } current)
            {
                return ret.Ok(true);
            }

            erased = await accounts.EraseAsync(current, cancellationToken).ConfigureAwait(false);
            if (erased.Success)
            {
                logger.LogInformation("Account {AccountId} was deleted by its owner.", account.Id);
                return ret.Ok(true);
            }
        }

        return ret.Fail(erased.ErrorMessage, erased.ErrorCode);
    }

    private async Task<ResultBase> LeaveGuildsAsync(Account account, CancellationToken cancellationToken)
    {
        foreach (var guild in (await guilds.ListForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false)).Result ?? [])
        {
            if (guild.IsGuildMaster(account.Id))
            {
                var gone = await AgainAsync(() => guilds.DeleteAsync(guild.Id, account.Id, cancellationToken)).ConfigureAwait(false);
                if (!gone.Success)
                {
                    return new ResultBase().Fail(gone.ErrorMessage, gone.ErrorCode);
                }

                continue;
            }

            foreach (var entry in (await guilds.GetRosterAsync(guild.Id, cancellationToken).ConfigureAwait(false)).Result ?? [])
            {
                // One that another member plays at this moment is not taken from under them: it stays the guild's.
                if (entry.Character.CreatedBy != account.Id || (entry.PlayerAccountId is not null && entry.PlayerAccountId != account.Id))
                {
                    continue;
                }

                var deleted = await AgainAsync(() => characterService.DeleteAsync(entry.Character.Id, cancellationToken)).ConfigureAwait(false);
                if (!deleted.Success && deleted.ErrorCode != ErrorCodes.NotFound)
                {
                    return new ResultBase().Fail(deleted.ErrorMessage, deleted.ErrorCode);
                }
            }

            var left = await AgainAsync(() => guilds.RemoveMemberAsync(guild.Id, account.Id, cancellationToken)).ConfigureAwait(false);
            if (!left.Success && left.ErrorCode != GuildService.NotAMember)
            {
                return new ResultBase().Fail(left.ErrorMessage, left.ErrorCode);
            }
        }

        foreach (var invitation in (await guilds.ListInvitationsAsync(account.Id, cancellationToken).ConfigureAwait(false)).Result ?? [])
        {
            await guilds.RemoveInvitationAsync(invitation.GuildId, account.Id, cancellationToken).ConfigureAwait(false);
        }

        return new ResultBase().Ok();
    }

    public async Task<ResultBase<AccountData>> CollectAsync(Account caller, CancellationToken cancellationToken = default)
    {
        var view = (await GetAsync(caller, cancellationToken).ConfigureAwait(false)).Result!;
        var (people, notifications, presence) = await friends.CollectAsync(caller, cancellationToken).ConfigureAwait(false);
        var memberOf = (await guilds.ListForAccountAsync(caller.Id, cancellationToken).ConfigureAwait(false)).Result ?? [];
        var own = new List<Character>();
        foreach (var guild in memberOf)
        {
            own.AddRange((await characters.ListByGuildAsync(guild.Id, cancellationToken).ConfigureAwait(false))
                .Where(c => c.CreatedBy == caller.Id || guild.GetPlayerOf(c.Id) == caller.Id));
        }

        return new ResultBase<AccountData>().Ok(new AccountData
        {
            CollectedAt = Now,
            Account = caller,
            SignIn = new { email = view.Email, emailVerified = view.EmailVerified, twoStep = view.TwoStep, id = caller.Auth0UserId },
            Guilds =
            [
                .. memberOf.Select(g => new GuildData { Id = g.Id, Name = g.Name, Role = g.IsGuildMaster(caller.Id) ? "Guild master" : "Member" }),
                .. ((await guilds.ListInvitationsAsync(caller.Id, cancellationToken).ConfigureAwait(false)).Result ?? [])
                    .Select(i => new GuildData { Id = i.GuildId, Name = i.GuildName, Role = "Invited" }),
            ],
            Characters = own,
            Friends = people,
            Notifications = notifications,
            Presence = presence,
            Purchases = (await store.ListForAccountAsync(caller.Id, cancellationToken).ConfigureAwait(false)).Result ?? [],
            Gifts = caller.Auth0UserId is null ? [] : (await store.ListGiftsAsync(caller.Auth0UserId, cancellationToken).ConfigureAwait(false)).Result ?? [],
            AcceptedTerms = [.. await terms.ListAcceptancesAsync(caller.Id, cancellationToken).ConfigureAwait(false)],
            ProblemReports = [.. await reports.ListReportsAsync(caller.Id, cancellationToken).ConfigureAwait(false)],
        });
    }

    /// <summary>Does something that takes the owner's password, once it has proved right.</summary>
    private async Task<ResultBase<T>> AsOwnerAsync<T>(Account caller, string? password, Func<IdentityUser, Task<ResultBase<T>>> act, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<T>();
        if (!IsManaged(caller))
        {
            return ret.Fail("This cannot be changed here right now.", NotConfigured);
        }

        if (string.IsNullOrEmpty(password) || password.Length > 256)
        {
            return ret.Fail("That is not your password.", WrongPassword);
        }

        try
        {
            if (await identity.GetUserAsync(caller.Auth0UserId!, cancellationToken).ConfigureAwait(false) is not { Email: { Length: > 0 } email } user)
            {
                return ret.Fail("This sign-in is no longer there.", ErrorCodes.NotFound);
            }

            return await identity.CheckPasswordAsync(email, password, cancellationToken).ConfigureAwait(false) switch
            {
                PasswordCheck.Right => await act(user).ConfigureAwait(false),
                PasswordCheck.TooManyTries => ret.Fail("That was too many tries. Wait a while and try again.", AccountLimits.TooManyTries),
                _ => ret.Fail("That is not your password.", WrongPassword),
            };
        }
        catch (IdentityProviderException e)
        {
            return Unavailable<T>(e);
        }
    }

    private ResultBase<T> Unavailable<T>(IdentityProviderException e)
    {
        logger.LogError(e, "The sign-in service failed while an account was being changed.");
        return new ResultBase<T>().Fail("The sign-in service does not answer. Try again in a moment.", SignInUnavailable);
    }

    /// <summary>Changes the account, again from what it is now when something else on it was changed meanwhile.</summary>
    private async Task<Account> ChangeAsync(Account account, Action<Account> change, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            change(account);
            var saved = await accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
            if (saved.Success)
            {
                return account;
            }

            if (saved.ErrorCode != ErrorCodes.Conflict || await accounts.GetAsync(account.Id, cancellationToken).ConfigureAwait(false) is not { } current)
            {
                break;
            }

            account = current;
        }

        throw new InvalidOperationException($"Account {account.Id} could not be saved.");
    }

    private static async Task<ResultBase<T>> AgainAsync<T>(Func<Task<ResultBase<T>>> act)
    {
        var result = await act().ConfigureAwait(false);
        for (var attempt = 1; attempt < Attempts && !result.Success && result.ErrorCode == ErrorCodes.Conflict; attempt++)
        {
            result = await act().ConfigureAwait(false);
        }

        return result;
    }

    private DateTime? ChangeableAt(Account account) =>
        account.NorseIdChangedAt is { } changed && changed + NorseIdEvery > Now ? changed + NorseIdEvery : null;

    private async Task<List<Guild>> LedGuildsAsync(Account account, CancellationToken cancellationToken) =>
        ((await guilds.ListForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false)).Result ?? [])
        .Where(g => g.IsGuildMaster(account.Id) && g.MemberAccountIds.Count > 1).ToList();

    /// <param name="user">What the sign-in service has; null when the API may not ask it, or it did not answer.</param>
    private async Task<ResultBase<AccountView>> ViewAsync(Account account, IdentityUser? user, CancellationToken cancellationToken)
    {
        // Without rights of its own the API can still ask who the caller's token belongs to.
        var profile = user is null && account.Auth0UserId is { } id ? await profiles.GetAsync(id, cancellationToken).ConfigureAwait(false) : null;
        return new ResultBase<AccountView>().Ok(new AccountView
        {
            NorseId = account.Username,
            Email = user?.Email ?? profile?.Email ?? account.Email,
            EmailVerified = user?.EmailVerified ?? profile?.EmailVerified ?? false,
            CreatedAt = account.CreatedAt,
            TwoStep = user?.TwoStep ?? account.TwoStep,
            Managed = IsManaged(account),
            TwoStepAvailable = IsManaged(account) && identity.HasTwoStep,
            NorseIdChangeableAt = ChangeableAt(account),
            LeadsGuilds = (await LedGuildsAsync(account, cancellationToken).ConfigureAwait(false))
                .Select(g => new LedGuildView { Id = g.Id, Name = g.Name, Members = g.MemberAccountIds.Count }).ToList(),
        });
    }
}
