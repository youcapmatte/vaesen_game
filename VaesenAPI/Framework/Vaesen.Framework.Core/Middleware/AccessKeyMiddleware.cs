using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Vaesen.Framework.Core.Models;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Core.Middleware;

/// <summary>
/// When Access:Key is set, turns away every request that doesn't send it as X-Vaesen-Key (401 "access_key_required").
/// Health checks are let through, for the load balancer, and so is the store (api/store): the launcher calls it
/// with a person's own sign-in, Stripe with its signature, and a browser when it comes back from paying. Friends
/// (api/friends), a person's own account (api/account) and problem reports (api/support) too: only the launcher calls
/// them, always with a person's own sign-in. Whole segments are compared, so the back office's api/accounts is not let
/// through with api/account.
/// See <see cref="AccessOptions"/>.
/// </summary>
public sealed class AccessKeyMiddleware(IOptions<AccessOptions> options) : IMiddleware
{
    public const string HeaderName = "X-Vaesen-Key";
    public const string ErrorCode = "access_key_required";

    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
    };

    private readonly byte[] _key = Encoding.UTF8.GetBytes(options.Value.Key ?? "");

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (_key.Length == 0
            || context.Request.Path.StartsWithSegments("/health")
            || context.Request.Path.StartsWithSegments("/api/store")
            || context.Request.Path.StartsWithSegments("/api/friends")
            || context.Request.Path.StartsWithSegments("/api/account")
            || context.Request.Path.StartsWithSegments("/api/support")
            || CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(context.Request.Headers[HeaderName].ToString()), _key))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var result = new ResultBase().Fail("This API is not open to the public.", ErrorCode);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonConvert.SerializeObject(result, SerializerSettings)).ConfigureAwait(false);
    }
}
