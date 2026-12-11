using Amazon.DynamoDBv2;
using Microsoft.Extensions.Options;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Data;

namespace Vaesen.Framework.Common.Repositorys;

/// <summary>Persistence for <see cref="Account"/>, so services can be tested without DynamoDB.</summary>
public interface IAccountStore
{
    Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken = default);

    /// <summary>Case-insensitive.</summary>
    Task<Account?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default);

    Task<Account?> GetByAuth0UserIdAsync(string auth0UserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the account and reserves its username (and Auth0 user id, if set) in one step.
    /// Fails with <see cref="AccountRepository.UsernameTaken"/> or <see cref="AccountRepository.Auth0UserTaken"/>.
    /// </summary>
    Task<ItemAction<Account>> CreateAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>Saves a change to an account whose username and Auth0 user are as they were.</summary>
    Task<ResultBase> UpdateAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>The account an e-mail address was set aside for with <see cref="SetEmailAsync"/>. Case-insensitive.</summary>
    Task<Account?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the account with its new <see cref="Account.Email"/> and sets that address aside for it, so the person
    /// who signs in with it gets this account. <paramref name="previousEmail"/> is what the account had before.
    /// Fails with <see cref="AccountRepository.EmailTaken"/> when another account has the address.
    /// </summary>
    Task<ResultBase> SetEmailAsync(Account account, string? previousEmail, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the account with its new <see cref="Account.Auth0UserId"/> and reserves that Auth0 user for it.
    /// Fails with <see cref="AccountRepository.Auth0UserTaken"/> when the Auth0 user has an account already.
    /// </summary>
    Task<ResultBase> LinkAuth0UserAsync(Account account, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the account with its new <see cref="Account.Username"/>, reserves that name and frees the one it had.
    /// Fails with <see cref="AccountRepository.UsernameTaken"/>.
    /// </summary>
    Task<ResultBase> RenameAsync(Account account, string previousUsername, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the account, and frees its username and e-mail address. Its Auth0 user stays reserved: a token from
    /// before the account went would otherwise make a new, empty one.
    /// </summary>
    Task<ResultBase> EraseAsync(Account account, CancellationToken cancellationToken = default);
}

/// <summary>
/// Accounts in the Vaesen table:
///   {accountId} / ITEM                     the account
///   USERNAME#{lowercase} / USERNAME        username reservation and lookup
///   AUTH0#{auth0UserId} / AUTH0            Auth0 link and lookup
///   EMAIL#{lowercase} / EMAIL              an e-mail address set aside for the account (SetEmailAsync only)
/// </summary>
public sealed class AccountRepository : BaseRepository<Account>, IAccountStore
{
    public const string UsernameTaken = "username_taken";
    public const string Auth0UserTaken = "auth0_user_taken";

    private const string UsernameKind = "USERNAME";
    public const string EmailTaken = "email_taken";

    private const string Auth0Kind = "AUTH0";
    private const string EmailKind = "EMAIL";

    public AccountRepository(IAmazonDynamoDB dynamoDb, IOptions<DataServiceOptions> options, TimeProvider timeProvider)
        : base(dynamoDb, options, timeProvider)
    {
    }

    public static string UsernameKey(string username) => $"USERNAME#{username.Trim().ToLowerInvariant()}";

    public static string Auth0Key(string auth0UserId) => $"AUTH0#{auth0UserId.Trim()}";

    public static string EmailKey(string email) => $"EMAIL#{email.Trim().ToLowerInvariant()}";

    public Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken = default) =>
        GetItemAsync(accountId, cancellationToken);

    public async Task<Account?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        var accountId = await GetReservationOwnerAsync(UsernameKey(username), UsernameKind, cancellationToken).ConfigureAwait(false);
        return accountId is null ? null : await GetItemAsync(accountId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Account?> GetByAuth0UserIdAsync(string auth0UserId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(auth0UserId))
        {
            return null;
        }

        var accountId = await GetReservationOwnerAsync(Auth0Key(auth0UserId), Auth0Kind, cancellationToken).ConfigureAwait(false);
        return accountId is null ? null : await GetItemAsync(accountId, cancellationToken).ConfigureAwait(false);
    }

    public Task<ItemAction<Account>> CreateAsync(Account account, CancellationToken cancellationToken = default)
    {
        var reservations = new List<Reservation>
        {
            UsernameReservation(account.Username),
        };
        if (!string.IsNullOrWhiteSpace(account.Auth0UserId))
        {
            reservations.Add(new(Auth0Key(account.Auth0UserId), Auth0Kind, "This Auth0 user already has an account.", Auth0UserTaken));
        }

        return CreateItemAsync(account, reservations, cancellationToken);
    }

    public async Task<ResultBase> UpdateAsync(Account account, CancellationToken cancellationToken = default)
    {
        var saved = await UpdateItemAsync(account, cancellationToken).ConfigureAwait(false);
        return saved.Success ? new ResultBase().Ok() : new ResultBase().Fail(saved.ErrorMessage, saved.ErrorCode);
    }

    public async Task<Account?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var accountId = await GetReservationOwnerAsync(EmailKey(email), EmailKind, cancellationToken).ConfigureAwait(false);
        return accountId is null ? null : await GetItemAsync(accountId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResultBase> SetEmailAsync(Account account, string? previousEmail, CancellationToken cancellationToken = default)
    {
        var writes = new List<TransactWrite> { PrepareUpdate(account) };
        var newKey = string.IsNullOrWhiteSpace(account.Email) ? null : EmailKey(account.Email);
        var oldKey = string.IsNullOrWhiteSpace(previousEmail) ? null : EmailKey(previousEmail);

        if (!string.Equals(newKey, oldKey, StringComparison.Ordinal))
        {
            // Accounts made before addresses were set aside hold none: release only what this account holds.
            if (oldKey is not null
                && string.Equals(await GetReservationOwnerAsync(oldKey, EmailKind, cancellationToken).ConfigureAwait(false), account.Id, StringComparison.Ordinal))
            {
                writes.Add(PrepareReservationRelease(EmailReservation(oldKey), account.Id));
            }
        }

        if (newKey is not null
            && !string.Equals(await GetReservationOwnerAsync(newKey, EmailKind, cancellationToken).ConfigureAwait(false), account.Id, StringComparison.Ordinal))
        {
            writes.Add(PrepareReservation(EmailReservation(newKey), account.Id));
        }

        return await DataTransaction.ExecuteAsync(DynamoDb, writes, cancellationToken).ConfigureAwait(false);
    }

    public Task<ResultBase> LinkAuth0UserAsync(Account account, CancellationToken cancellationToken = default) =>
        DataTransaction.ExecuteAsync(
            DynamoDb,
            [
                PrepareUpdate(account),
                PrepareReservation(
                    new(Auth0Key(account.Auth0UserId!), Auth0Kind, "This Auth0 user already has an account.", Auth0UserTaken),
                    account.Id),
            ],
            cancellationToken);

    public Task<ResultBase> RenameAsync(Account account, string previousUsername, CancellationToken cancellationToken = default)
    {
        var writes = new List<TransactWrite> { PrepareUpdate(account) };
        if (!string.Equals(UsernameKey(account.Username), UsernameKey(previousUsername), StringComparison.Ordinal))
        {
            writes.Add(PrepareReservation(UsernameReservation(account.Username), account.Id));
            writes.Add(PrepareReservationRelease(UsernameReservation(previousUsername), account.Id));
        }

        return DataTransaction.ExecuteAsync(DynamoDb, writes, cancellationToken);
    }

    public async Task<ResultBase> EraseAsync(Account account, CancellationToken cancellationToken = default)
    {
        var writes = new List<TransactWrite>
        {
            PrepareErase(account),
            PrepareReservationRelease(UsernameReservation(account.Username), account.Id),
        };
        if (!string.IsNullOrWhiteSpace(account.Email)
            && string.Equals(await GetReservationOwnerAsync(EmailKey(account.Email), EmailKind, cancellationToken).ConfigureAwait(false), account.Id, StringComparison.Ordinal))
        {
            writes.Add(PrepareReservationRelease(EmailReservation(EmailKey(account.Email)), account.Id));
        }

        return await DataTransaction.ExecuteAsync(DynamoDb, writes, cancellationToken).ConfigureAwait(false);
    }

    private static Reservation UsernameReservation(string username) =>
        new(UsernameKey(username), UsernameKind, "Username is taken.", UsernameTaken);

    private static Reservation EmailReservation(string key) =>
        new(key, EmailKind, "Another account has this e-mail address.", EmailTaken);
}
