using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// The terms for playing. The game asks what the player has yet to accept right after sign-in, and shows it on the
/// login screen. Publishing and looking things up are back-office endpoints (admin scope).
/// </summary>
[ApiController]
[Route("api/play-terms")]
public sealed class PlayTermsController(IPlayTermsService terms, IAccountService accounts) : ControllerBase
{
    /// <summary>What the caller has to accept before playing, in the order to show it. Empty: nothing.</summary>
    [Authorize(Policy = Policies.Player)]
    [HttpGet("pending")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<PlayTermsView>>>> Pending(CancellationToken cancellationToken)
    {
        var ret = new ResultBase<IReadOnlyList<PlayTermsView>>();
        var account = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        return this.ToActionResult(account.Success
            ? ret.Ok(await terms.GetPendingAsync(account.Result!, cancellationToken).ConfigureAwait(false))
            : ret.Fail(account.ErrorMessage, account.ErrorCode));
    }

    /// <summary>
    /// The caller accepts the terms they were shown. Answers with what is still pending, e.g. a version published
    /// while they were reading; empty when they may play.
    /// </summary>
    [Authorize(Policy = Policies.Player)]
    [HttpPost("accept")]
    public async Task<ActionResult<ResultBase<IReadOnlyList<PlayTermsView>>>> Accept([FromBody] AcceptPlayTermsRequest? request, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<IReadOnlyList<PlayTermsView>>();
        var account = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        return this.ToActionResult(account.Success
            ? ret.Ok(await terms.AcceptAsync(account.Result!, request?.TermsIds ?? [], cancellationToken).ConfigureAwait(false))
            : ret.Fail(account.ErrorMessage, account.ErrorCode));
    }

    /// <summary>Every version of every agreement.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpGet]
    public async Task<ActionResult<ResultBase<IReadOnlyList<PlayTermsView>>>> List(CancellationToken cancellationToken) =>
        Ok(new ResultBase<IReadOnlyList<PlayTermsView>>().Ok(await terms.ListAsync(cancellationToken).ConfigureAwait(false)));

    /// <summary>Publishes the next version of an agreement, in force at once. It can't be changed or withdrawn, only followed by another.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost]
    public async Task<ActionResult<ResultBase<PlayTermsView>>> Publish([FromBody] PublishPlayTermsRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await terms.PublishAsync(request ?? new PublishPlayTermsRequest(), cancellationToken).ConfigureAwait(false));

    /// <summary>Which versions an account has accepted and when, and what is pending.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpGet("accounts/{accountId}")]
    public async Task<ActionResult<ResultBase<AccountPlayTerms>>> ForAccount([FromRoute] string accountId, CancellationToken cancellationToken)
    {
        var ret = new ResultBase<AccountPlayTerms>();
        var account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        return this.ToActionResult(account.Success
            ? ret.Ok(await terms.GetForAccountAsync(account.Result!, cancellationToken).ConfigureAwait(false))
            : ret.Fail(account.ErrorMessage, account.ErrorCode));
    }
}
