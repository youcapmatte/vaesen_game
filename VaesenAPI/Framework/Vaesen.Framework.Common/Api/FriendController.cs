using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Api;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Api;

/// <summary>
/// The signed-in player's friends and messages. What the launcher's friends list calls, which has no access key
/// (<see cref="Core.Middleware.AccessKeyMiddleware"/>): everything here must ask for a sign-in.
/// </summary>
[Authorize(Policy = Policies.Player)]
[ApiController]
[Route("api/friends")]
public sealed class FriendController(IFriendService friends, IAccountService accounts) : ControllerBase
{
    /// <summary>The launcher's version. Only those that know invitations and gifts send it.</summary>
    public const string LauncherHeader = "X-Norse-Launcher";

    /// <summary>The friends list. Calling it also shows the caller as online, playing the game they name.</summary>
    [HttpPost("sync")]
    public Task<ActionResult<ResultBase<FriendsView>>> Sync([FromBody] FriendsSyncRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.SyncAsync(
            caller, request?.Playing, TimeSpan.FromSeconds(double.IsFinite(request?.IdleSeconds ?? 0) ? Math.Clamp(request?.IdleSeconds ?? 0, 0, 1e7) : 0), cancellationToken), cancellationToken);

    /// <summary>The caller closes their launcher or signs out: offline at once.</summary>
    [HttpPost("leave")]
    public Task<ActionResult<ResultBase<bool>>> Leave(CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.LeaveAsync(caller, cancellationToken), cancellationToken);

    /// <summary>Asks the player with a NorseID to be friends. 404 when nobody has it.</summary>
    [EnableRateLimiting(FriendLimits.Requests)]
    [HttpPost("requests")]
    public Task<ActionResult<ResultBase<FriendsView>>> RequestFriend([FromBody] FriendRequestRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.RequestAsync(caller, request?.NorseId ?? "", cancellationToken), cancellationToken);

    /// <summary>The caller chooses whether others may ask them to be friends.</summary>
    [HttpPut("settings")]
    public Task<ActionResult<ResultBase<FriendsView>>> Settings([FromBody] FriendSettingsRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => request?.UsersCanAdd is { } usersCanAdd
            ? friends.SetUsersCanAddAsync(caller, usersCanAdd, cancellationToken)
            : Task.FromResult(new ResultBase<FriendsView>().Fail("Expected usersCanAdd: true or false.", ErrorCodes.Invalid)), cancellationToken);

    /// <summary>The caller chooses how they look to their friends: Online, Away, Busy or Invisible.</summary>
    [HttpPut("status")]
    public Task<ActionResult<ResultBase<FriendsView>>> Status([FromBody] StatusRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => Enum.GetValues<StatusChoice>().Where(choice => string.Equals(choice.ToString(), request?.Status, StringComparison.OrdinalIgnoreCase))
            .Select(choice => friends.SetStatusAsync(caller, choice, cancellationToken))
            .FirstOrDefault(Task.FromResult(new ResultBase<FriendsView>().Fail("Expected status: Online, Away, Busy or Invisible.", ErrorCodes.Invalid))), cancellationToken);

    [HttpPost("{accountId}/accept")]
    public Task<ActionResult<ResultBase<FriendsView>>> Accept([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.AcceptAsync(caller, accountId, cancellationToken), cancellationToken);

    /// <summary>Ends a friendship, declines a request or takes the caller's own back.</summary>
    [HttpDelete("{accountId}")]
    public Task<ActionResult<ResultBase<FriendsView>>> Remove([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.RemoveAsync(caller, accountId, cancellationToken), cancellationToken);

    [HttpPut("{accountId}/block")]
    public Task<ActionResult<ResultBase<FriendsView>>> Block([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.BlockAsync(caller, accountId, cancellationToken), cancellationToken);

    [HttpDelete("{accountId}/block")]
    public Task<ActionResult<ResultBase<FriendsView>>> Unblock([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.UnblockAsync(caller, accountId, cancellationToken), cancellationToken);

    /// <summary>Asks a friend to come and play a game. Holds for an hour.</summary>
    [EnableRateLimiting(FriendLimits.Requests)]
    [HttpPost("{accountId}/invite")]
    public Task<ActionResult<ResultBase<FriendsView>>> Invite(
        [FromRoute] string accountId, [FromBody] GameInviteRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.InviteAsync(caller, accountId, request?.GameId, cancellationToken), cancellationToken);

    /// <summary>The caller says no thanks to this friend's invitation.</summary>
    [HttpDelete("{accountId}/invite")]
    public Task<ActionResult<ResultBase<FriendsView>>> DeclineInvite([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.AnswerInviteAsync(caller, accountId, cancellationToken), cancellationToken);

    /// <summary>The newest messages with a friend, oldest of them first. Pass the first one's sentAt as before for earlier ones.</summary>
    [HttpGet("{accountId}/messages")]
    public Task<ActionResult<ResultBase<IReadOnlyList<ChatMessageView>>>> Messages(
        [FromRoute] string accountId, [FromQuery] DateTimeOffset? before, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.ListMessagesAsync(caller, accountId, before?.UtcDateTime, cancellationToken), cancellationToken);

    [EnableRateLimiting(FriendLimits.Messages)]
    [HttpPost("{accountId}/messages")]
    public Task<ActionResult<ResultBase<ChatMessageView>>> Send(
        [FromRoute] string accountId, [FromBody] SendMessageRequest? request, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.SendAsync(caller, accountId, request?.Text ?? "", cancellationToken), cancellationToken);

    /// <summary>The caller has seen every message from this friend.</summary>
    [HttpPost("{accountId}/messages/read")]
    public Task<ActionResult<ResultBase<FriendsView>>> Read([FromRoute] string accountId, CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.MarkReadAsync(caller, accountId, cancellationToken), cancellationToken);

    /// <summary>The caller has looked at their notifications.</summary>
    [HttpPost("notifications/read")]
    public Task<ActionResult<ResultBase<FriendsView>>> ReadNotifications(CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.ReadNotificationsAsync(caller, cancellationToken), cancellationToken);

    /// <summary>Empties the list of notifications.</summary>
    [HttpDelete("notifications")]
    public Task<ActionResult<ResultBase<FriendsView>>> ClearNotifications(CancellationToken cancellationToken) =>
        AsCallerAsync(caller => friends.ClearNotificationsAsync(caller, cancellationToken), cancellationToken);

    private async Task<ActionResult<ResultBase<T>>> AsCallerAsync<T>(Func<Account, Task<ResultBase<T>>> act, CancellationToken cancellationToken)
    {
        var account = await accounts.SignInAsync(User.GetSubject(), cancellationToken).ConfigureAwait(false);
        var result = account is { Success: true, Result: { } caller }
            ? await act(caller).ConfigureAwait(false)
            : new ResultBase<T>().Fail(account.ErrorMessage, account.ErrorCode);

        // A launcher from before it said its version cannot read a list with a kind of notification it does not know.
        if (result.Result is FriendsView view && string.IsNullOrEmpty(Request.Headers[LauncherHeader].ToString()))
        {
            view.Notifications = view.Notifications.Where(n => n.Kind is NotificationKind.FriendRequest or NotificationKind.FriendAccepted).ToList();
        }

        return this.ToActionResult(result);
    }
}
