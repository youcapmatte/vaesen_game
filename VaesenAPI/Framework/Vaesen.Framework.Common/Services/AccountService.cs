using System.Text.RegularExpressions;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

public interface IAccountService
{
    Task<ResultBase<Account>> CreateAsync(CreateAccountRequest request, CancellationToken cancellationToken = default);

    Task<ResultBase<Account>> GetAsync(string accountId, CancellationToken cancellationToken = default);

    Task<ResultBase<Account>> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);

    Task<ResultBase<Account>> GetByAuth0UserIdAsync(string auth0UserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The account of a signed-in person, by the "sub" of their token. On their first sign-in they get the account
    /// their verified e-mail address was set aside for (<see cref="SetEmailAsync"/>), else a new one named after
    /// the address. A dev login's token ("dev|{accountId}") gives that account.
    /// </summary>
    Task<ResultBase<Account>> SignInAsync(string subject, CancellationToken cancellationToken = default);

    /// <summary>
    /// Back office: sets an account's e-mail address, and sets the address aside so that whoever signs in with it
    /// (and has confirmed it) gets this account. How an account from before sign-in is handed to its player.
    /// </summary>
    Task<ResultBase<Account>> SetEmailAsync(string accountId, string? email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records that the account has bought a mystery. What a shop calls once it has been paid; there is no shop yet,
    /// so for now this is how a mystery is given to an account. Giving one twice changes nothing.
    /// </summary>
    Task<ResultBase<Account>> GrantMysteryAsync(string accountId, string mysteryId, CancellationToken cancellationToken = default);
}

public sealed partial class AccountService : IAccountService
{
    private const int MaxEmailLength = 254;
    private const int MaxAuth0UserIdLength = 256;

    private const string DevSubjectPrefix = "dev|";

    /// <summary>The account is being deleted by its owner.</summary>
    public const string AccountDeleted = "account_deleted";

    private readonly IAccountStore _accounts;
    private readonly IPlayerProfileSource _profiles;

    public AccountService(IAccountStore accounts, IPlayerProfileSource profiles)
    {
        _accounts = accounts;
        _profiles = profiles;
    }

    public async Task<ResultBase<Account>> SignInAsync(string subject, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Account>();
        if (subject.StartsWith(DevSubjectPrefix, StringComparison.Ordinal))
        {
            return await GetAsync(subject[DevSubjectPrefix.Length..], cancellationToken).ConfigureAwait(false);
        }

        if (await _accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            // Nothing may be added to an account that is on its way out. Its owner can only finish that.
            return existing.DeletionStartedAt is null
                ? ret.Ok(existing)
                : ret.Fail("This account is being deleted.", AccountDeleted);
        }

        var profile = await _profiles.GetAsync(subject, cancellationToken).ConfigureAwait(false);
        var email = IsEmail(profile?.Email) ? profile!.Email : null;

        // An address anyone could have typed gives nobody's account away: it must be confirmed.
        if (email is not null && profile!.EmailVerified
            && await _accounts.GetByEmailAsync(email, cancellationToken).ConfigureAwait(false) is { Auth0UserId: null } waiting)
        {
            waiting.Auth0UserId = subject;
            var linked = await _accounts.LinkAuth0UserAsync(waiting, cancellationToken).ConfigureAwait(false);
            if (linked.Success)
            {
                return ret.Ok(waiting);
            }
        }
        else
        {
            foreach (var username in UsernamesFor(email))
            {
                var created = await CreateAsync(
                    new CreateAccountRequest { Username = username, Email = email, Auth0UserId = subject }, cancellationToken).ConfigureAwait(false);
                if (created.Success || created.ErrorCode != AccountRepository.UsernameTaken)
                {
                    if (created.Success || created.ErrorCode != AccountRepository.Auth0UserTaken)
                    {
                        return created;
                    }

                    break;
                }
            }
        }

        // Lost a race with this person's other sign-in (launcher and game at once): that one made or linked the account.
        return await _accounts.GetByAuth0UserIdAsync(subject, cancellationToken).ConfigureAwait(false) is { } made
            ? ret.Ok(made)
            : ret.Fail("Could not make an account.", ErrorCodes.Conflict);
    }

    public async Task<ResultBase<Account>> SetEmailAsync(string accountId, string? email, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Account>();
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        if (email is not null && !IsEmail(email))
        {
            return ret.Fail("Not a valid email address.", ErrorCodes.Invalid);
        }

        var found = await GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (!found.Success || found.Result is not { } account)
        {
            return found;
        }

        var previous = account.Email;
        account.Email = email;
        var saved = await _accounts.SetEmailAsync(account, previous, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(account) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    internal static bool IsEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= MaxEmailLength && email.Contains('@', StringComparison.Ordinal);

    /// <summary>
    /// Usernames to try for a new account: the part of the address before the @, then that with digits after it,
    /// then a name nobody chose. The player can choose another afterwards.
    /// </summary>
    private static IEnumerable<string> UsernamesFor(string? email)
    {
        var name = new string((email ?? "").Split('@')[0].Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').Take(20).ToArray());
        if (name.Length >= 3)
        {
            yield return name;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                yield return name + Random.Shared.Next(100, 10000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            yield return "player-" + Guid.NewGuid().ToString("N")[..10];
        }
    }

    public async Task<ResultBase<Account>> CreateAsync(CreateAccountRequest request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Account>();

        var username = (request?.Username ?? "").Trim();
        var email = string.IsNullOrWhiteSpace(request?.Email) ? null : request.Email.Trim();
        var auth0UserId = string.IsNullOrWhiteSpace(request?.Auth0UserId) ? null : request.Auth0UserId.Trim();

        if (!IsUsername(username))
        {
            return ret.Fail("Username must be 3-24 characters: letters, digits, '_' or '-'.", ErrorCodes.Invalid);
        }

        if (email is not null && !IsEmail(email))
        {
            return ret.Fail("Not a valid email address.", ErrorCodes.Invalid);
        }

        if (auth0UserId is not null && (auth0UserId.Length > MaxAuth0UserIdLength || !auth0UserId.Contains('|', StringComparison.Ordinal)))
        {
            return ret.Fail("Expected Auth0's user_id, e.g. 'auth0|65f1c2...'.", ErrorCodes.Invalid);
        }

        var account = new Account
        {
            Username = username,
            Email = email,
            Auth0UserId = auth0UserId,
        };

        var created = await _accounts.CreateAsync(account, cancellationToken).ConfigureAwait(false);
        return created.Success ? ret.Ok(created.Result!) : ret.Fail(created.ErrorMessage, created.ErrorCode);
    }

    public async Task<ResultBase<Account>> GetAsync(string accountId, CancellationToken cancellationToken = default)
    {
        if (!Account.IsValidId<Account>(accountId))
        {
            return new ResultBase<Account>().Fail("Not an account id (expected 'account-{guid}').", ErrorCodes.Invalid);
        }

        return Found(await _accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<ResultBase<Account>> GrantMysteryAsync(string accountId, string mysteryId, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<Account>();
        if (string.IsNullOrWhiteSpace(mysteryId) || !mysteryId.StartsWith("mystery-", StringComparison.Ordinal) || mysteryId.Length > 80)
        {
            return ret.Fail("Not a mystery id (expected 'mystery-{guid}').", ErrorCodes.Invalid);
        }

        var found = await GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (!found.Success || found.Result is not { } account || account.OwnsMystery(mysteryId))
        {
            return found;
        }

        account.OwnedMysteryIds.Add(mysteryId);
        var saved = await _accounts.UpdateAsync(account, cancellationToken).ConfigureAwait(false);
        return saved.Success ? ret.Ok(account) : ret.Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<ResultBase<Account>> GetByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
        Found(await _accounts.GetByUsernameAsync(username, cancellationToken).ConfigureAwait(false));

    public async Task<ResultBase<Account>> GetByAuth0UserIdAsync(string auth0UserId, CancellationToken cancellationToken = default) =>
        Found(await _accounts.GetByAuth0UserIdAsync(auth0UserId, cancellationToken).ConfigureAwait(false));

    private static ResultBase<Account> Found(Account? account) =>
        account is null
            ? new ResultBase<Account>().Fail("Account not found.", ErrorCodes.NotFound)
            : new ResultBase<Account>().Ok(account);

    internal static bool IsUsername(string username) => UsernamePattern().IsMatch(username);

    [GeneratedRegex("^[A-Za-z0-9_-]{3,24}\\z")]
    private static partial Regex UsernamePattern();
}
