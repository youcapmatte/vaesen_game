using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>Problems that players report from the launcher, which has no access key: it must ask for a sign-in.</summary>
[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/support")]
public sealed class SupportController(ISupportService support, IAccountService accounts) : ControllerBase
{
    /// <summary>Stores a report. With logs to send, the answer has the address to PUT them to.</summary>
    [HttpPost("reports")]
    [EnableRateLimiting(AccountLimits.Reports)]
    public async Task<ActionResult<ResultBase<ProblemReportView>>> Report([FromBody] ProblemReportRequest? request, CancellationToken cancellationToken)
    {
        var account = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        return this.ToActionResult(account is { Success: true, Result: { } caller }
            ? await support.ReportAsync(caller, request, cancellationToken).ConfigureAwait(false)
            : new ResultBase<ProblemReportView>().Fail(account.ErrorMessage, account.ErrorCode));
    }
}
