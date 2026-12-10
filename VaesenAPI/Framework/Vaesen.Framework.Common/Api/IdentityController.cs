using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/identity")]
public sealed class IdentityController(IAccountService accounts, IStoreService store) : ControllerBase
{
    /// <summary>
    /// The caller's account, made or handed over on their first sign-in. What the game calls once Auth0 has
    /// accepted the e-mail address and password typed on its login screen. A subscriber's account gets the mysteries
    /// released since they last looked.
    /// </summary>
    [HttpPost("sign-in")]
    public async Task<ActionResult<ResultBase<Account>>> SignIn(CancellationToken cancellationToken)
    {
        var signedIn = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        if (signedIn is { Success: true, Result: { } account })
        {
            await store.DeliverSubscriptionsAsync(account.Id, cancellationToken).ConfigureAwait(false);

            // Read again: a mystery may have been added to it just now.
            signedIn = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        }

        return this.ToActionResult(signedIn);
    }

    /// <summary>Lets the game client confirm its token works and learn its own subject.</summary>
    [HttpGet("me")]
    public ActionResult<ResultBase<MeResult>> Me() =>
        Ok(new ResultBase<MeResult>().Ok(new MeResult { PlayerId = User.GetSubject() }));
}

public sealed class MeResult
{
    [JsonProperty("playerId")]
    public string PlayerId { get; set; } = "";
}
