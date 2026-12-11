using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// How fast one person may send messages and friend requests, counted per sign-in. Enough for any conversation, too
/// little for flooding someone or trying out names.
/// </summary>
public static class FriendLimits
{
    public const string Messages = "friend-messages";
    public const string Requests = "friend-requests";

    public const int MessagesPerTenSeconds = 20;
    public const int RequestsPerMinute = 20;

    public static IServiceCollection AddFriendLimits(this IServiceCollection services) => services.AddRateLimiter(options =>
    {
        options.AddPolicy(Messages, context => PerPerson(context, MessagesPerTenSeconds, TimeSpan.FromSeconds(10)));
        options.AddPolicy(Requests, context => PerPerson(context, RequestsPerMinute, TimeSpan.FromMinutes(1)));
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, cancellationToken) =>
        {
            var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
            var (message, code) = AccountLimits.Refusal(policy);
            context.HttpContext.Response.ContentType = "application/json";
            await context.HttpContext.Response.WriteAsync(
                JsonConvert.SerializeObject(new ResultBase().Fail(message, code)),
                cancellationToken).ConfigureAwait(false);
        };
    });

    internal static RateLimitPartition<string> PerPerson(HttpContext context, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.GetSubject(),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window });
}
