using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// Which client versions are released on each platform (Win64, Mac, Linux): the latest, the oldest still allowed into
/// the game, and the history. Reading is open to everyone (the launcher and the game ask before sign-in);
/// changing it needs the admin scope.
/// </summary>
[ApiController]
[Route("api/game-version")]
public sealed class GameVersionController : ControllerBase
{
    private readonly IGameVersionService _versions;

    public GameVersionController(IGameVersionService versions)
    {
        _versions = versions;
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<ActionResult<ResultBase<GameVersionInfo>>> Get(CancellationToken cancellationToken) =>
        this.ToActionResult(await _versions.GetAsync(cancellationToken).ConfigureAwait(false));

    [AllowAnonymous]
    [HttpGet("{platform}")]
    public async Task<ActionResult<ResultBase<PlatformVersionInfo>>> GetPlatform([FromRoute] string platform, CancellationToken cancellationToken) =>
        this.ToActionResult(await _versions.GetPlatformAsync(platform, cancellationToken).ConfigureAwait(false));

    /// <summary>Records a published build. It becomes the latest at its release date (now, unless one is given).</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPost("{platform}/releases")]
    public async Task<ActionResult<ResultBase<PlatformVersionInfo>>> AddRelease(
        [FromRoute] string platform, [FromBody] AddReleaseRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _versions.AddReleaseAsync(platform, request ?? new AddReleaseRequest(), cancellationToken).ConfigureAwait(false));

    /// <summary>Reschedules a release, withdraws or restores it, or changes whether older clients are turned away.</summary>
    [Authorize(Policy = Policies.Admin)]
    [HttpPut("{platform}/releases/{version}")]
    public async Task<ActionResult<ResultBase<PlatformVersionInfo>>> UpdateRelease(
        [FromRoute] string platform, [FromRoute] string version, [FromBody] UpdateReleaseRequest? request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _versions.UpdateReleaseAsync(platform, version, request ?? new UpdateReleaseRequest(), cancellationToken).ConfigureAwait(false));
}
