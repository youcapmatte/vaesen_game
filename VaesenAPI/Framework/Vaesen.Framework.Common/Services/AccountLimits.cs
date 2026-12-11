using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Vaesen.Framework.Common.Services;

/// <summary>
/// How often one person may try something where trying is the attack: their password, a gift code. Counted per
/// sign-in, right and wrong alike, in the memory of this task (as <see cref="FriendLimits"/>).
/// </summary>
public static class AccountLimits
{
    public const string Passwords = "account-passwords";
    public const string Codes = "gift-codes";
    public const string Reports = "problem-reports";

    /// <summary>What the answer's error code is for the two that are tried.</summary>
    public const string TooManyTries = "too_many_tries";

    public const int PasswordsPerWindow = 10;
    public const int CodesPerWindow = 10;
    public const int ReportsPerHour = 10;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    public static IServiceCollection AddAccountLimits(this IServiceCollection services) => services.Configure<RateLimiterOptions>(options =>
    {
        options.AddPolicy(Passwords, context => FriendLimits.PerPerson(context, PasswordsPerWindow, Window));
        options.AddPolicy(Codes, context => FriendLimits.PerPerson(context, CodesPerWindow, Window));
        options.AddPolicy(Reports, context => FriendLimits.PerPerson(context, ReportsPerHour, TimeSpan.FromHours(1)));
    });

    /// <summary>What someone turned away by a policy is told.</summary>
    internal static (string Message, string Code) Refusal(string? policy) => policy switch
    {
        Passwords or Codes => ("That was too many tries. Wait a quarter of an hour and try again.", TooManyTries),
        Reports => ("You have sent many reports. Wait an hour and try again.", "too_fast"),
        _ => ("That was a lot at once. Wait a moment and try again.", "too_fast"),
    };
}
