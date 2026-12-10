using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Api;

/// <summary>Development-only login with seed guilds and players. Answers 404 in every other environment.</summary>
[DevelopmentOnly]
[AllowAnonymous]
[ApiController]
[Route("api/dev")]
public sealed class DevController : ControllerBase
{
    private readonly IDevLoginService _devLogin;

    public DevController(IDevLoginService devLogin)
    {
        _devLogin = devLogin;
    }

    [HttpGet("guilds")]
    public ActionResult<ResultBase<IReadOnlyList<DevGuild>>> Guilds() =>
        Ok(new ResultBase<IReadOnlyList<DevGuild>>().Ok(_devLogin.GetGuilds()));

    /// <summary>403 "play_terms_required" for an account that wants to play a character with terms left to accept.</summary>
    [HttpPost("login")]
    public async Task<ActionResult<ResultBase<DevLoginResult>>> Login([FromBody] DevLoginRequest? request, CancellationToken cancellationToken)
    {
        var result = await _devLogin.LoginAsync(request ?? new DevLoginRequest(), cancellationToken).ConfigureAwait(false);
        return result.ErrorCode == PlayTermsService.TermsRequired
            ? StatusCode(StatusCodes.Status403Forbidden, result)
            : this.ToActionResult(result);
    }
}
