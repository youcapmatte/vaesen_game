using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// The signed-in player's own account. What the launcher's account page calls, which has no access key
/// (<see cref="Core.Middleware.AccessKeyMiddleware"/>): everything here must ask for a sign-in, and is about nobody but
/// the caller. The back office's routes for any account are <see cref="AccountController"/>'s, under api/accounts.
/// </summary>
[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/account")]
public sealed class AccountSettingsController(IAccountSettingsService settings, IAccountService accounts, IAccountStore store) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<ResultBase<AccountView>>> Get(CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.GetAsync(caller, cancellationToken), cancellationToken, alsoWhileDeleting: true);

    /// <summary>Another NorseID, once in thirty days. Error codes: invalid, username_taken, too_soon.</summary>
    [HttpPut("norse-id")]
    [EnableRateLimiting(FriendLimits.Requests)]
    public Task<ActionResult<ResultBase<AccountView>>> NorseId([FromBody] ChangeNorseIdRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.SetNorseIdAsync(caller, request?.NorseId, cancellationToken), cancellationToken);

    /// <summary>Another e-mail address to sign in with, which gets a link to confirm it. Error codes: invalid, email_taken, wrong_password, not_configured.</summary>
    [HttpPut("email")]
    [EnableRateLimiting(AccountLimits.Passwords)]
    public Task<ActionResult<ResultBase<AccountView>>> Email([FromBody] ChangeEmailRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.SetEmailAsync(caller, request?.Email, request?.Password, cancellationToken), cancellationToken);

    /// <summary>A code from an authenticator app at every sign-in, or not. Turning it off forgets the authenticators.</summary>
    [HttpPut("two-step")]
    [EnableRateLimiting(AccountLimits.Passwords)]
    public Task<ActionResult<ResultBase<AccountView>>> TwoStep([FromBody] TwoStepRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => request?.Enabled is { } enabled
            ? settings.SetTwoStepAsync(caller, enabled, request.Password, cancellationToken)
            : Task.FromResult(new ResultBase<AccountView>().Fail("Expected enabled: true or false.", ErrorCodes.Invalid)), cancellationToken);

    /// <summary>Every launcher and game has to sign in again, the caller's too, at the latest when the token it has runs out.</summary>
    [HttpPost("sign-out-everywhere")]
    [EnableRateLimiting(AccountLimits.Passwords)]
    public Task<ActionResult<ResultBase<bool>>> SignOutEverywhere([FromBody] PasswordRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.SignOutEverywhereAsync(caller, request?.Password, cancellationToken), cancellationToken);

    /// <summary>Deletes the account for good. Error codes: wrong_password, invalid (not the own NorseID), leads_guilds, not_configured, payment_failed.</summary>
    [HttpPost("delete")]
    [EnableRateLimiting(AccountLimits.Passwords)]
    public Task<ActionResult<ResultBase<bool>>> Delete([FromBody] DeleteAccountRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.DeleteAsync(caller, request?.Password, request?.NorseId, cancellationToken), cancellationToken, alsoWhileDeleting: true);

    /// <summary>Everything that is kept about the caller.</summary>
    [HttpGet("data")]
    [EnableRateLimiting(AccountLimits.Reports)]
    public Task<ActionResult<ResultBase<AccountData>>> Data(CancellationToken cancellationToken) =>
        AsCallerAsync(caller => settings.CollectAsync(caller, cancellationToken), cancellationToken);

    /// <param name="alsoWhileDeleting">For the routes that finish a deletion that stopped half-way: signing in refuses the account then.</param>
    private async Task<ActionResult<ResultBase<T>>> AsCallerAsync<T>(
        Func<Account, Task<ResultBase<T>>> act, CancellationToken cancellationToken, bool alsoWhileDeleting = false)
    {
        if (alsoWhileDeleting && await store.GetByAuth0UserIdAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false) is { DeletionStartedAt: not null } leaving)
        {
            return this.ToActionResult(await act(leaving).ConfigureAwait(false));
        }

        var account = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        return this.ToActionResult(account is { Success: true, Result: { } caller }
            ? await act(caller).ConfigureAwait(false)
            : new ResultBase<T>().Fail(account.ErrorMessage, account.ErrorCode));
    }
}
