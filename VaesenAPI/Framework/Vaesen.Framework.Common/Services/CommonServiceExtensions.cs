using Amazon.S3;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Data;
using Vaesen.Framework.Core.Security;

namespace Vaesen.Framework.Common.Services;

public static class CommonServiceExtensions
{
    /// <summary>Accounts, guilds, characters and the store. Controllers: AccountController, StoreController, GuildController, CharacterController, GameVersionController, PlayTermsController, FriendController, AccountSettingsController, SupportController, IdentityController, DevController.</summary>
    public static IServiceCollection AddCommonServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<AccountRepository>();
        services.AddSingleton<IAccountStore>(sp => sp.GetRequiredService<AccountRepository>());
        services.AddSingleton<CharacterRepository>();
        services.AddSingleton<ICharacterStore>(sp => sp.GetRequiredService<CharacterRepository>());
        services.AddSingleton<GuildRepository>();
        services.AddSingleton<IGuildStore>(sp => sp.GetRequiredService<GuildRepository>());

        services.AddSingleton<ConfigRepository<GameVersion>>();
        services.AddSingleton<IConfigStore<GameVersion>>(sp => sp.GetRequiredService<ConfigRepository<GameVersion>>());

        services.Configure<CharacterOptions>(configuration.GetSection(CharacterOptions.SectionName));
        services.Configure<GuildOptions>(configuration.GetSection(GuildOptions.SectionName));

        // Who a token belongs to (its e-mail address), asked of Auth0 when a person signs in for the first time.
        services.AddHttpContextAccessor();
        services.AddHttpClient<IPlayerProfileSource, Auth0PlayerProfileSource>(client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IAccountService, AccountService>();
        services.AddSingleton<IGuildService, GuildService>();
        services.AddSingleton<ICharacterService, CharacterService>();
        services.AddSingleton<IGameVersionService, GameVersionService>();

        // The store: products and Stripe's keys from the "Store" section, purchases in the table.
        services.Configure<StoreOptions>(configuration.GetSection(StoreOptions.SectionName));
        services.AddSingleton<PurchaseRepository>();
        services.AddSingleton<IPurchaseStore>(sp => sp.GetRequiredService<PurchaseRepository>());
        services.AddHttpClient<IPaymentProvider, StripePaymentProvider>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<GiftRepository>();
        services.AddSingleton<IGiftStore>(sp => sp.GetRequiredService<GiftRepository>());
        services.AddSingleton<IStoreService, StoreService>();

        // The terms for playing, and who accepted them.
        services.AddSingleton<PlayTermsRepository>();
        services.AddSingleton<IPlayTermsStore>(sp => sp.GetRequiredService<PlayTermsRepository>());
        services.AddSingleton<IPlayTermsService, PlayTermsService>();

        // Friends, their messages and who is online: what the launcher's friends list shows.
        services.AddSingleton<FriendRepository>();
        services.AddSingleton<IFriendStore>(sp => sp.GetRequiredService<FriendRepository>());
        services.AddSingleton<IFriendService, FriendService>();
        services.AddSingleton<IFriendWorlds, NoFriendWorlds>();
        services.AddFriendLimits();

        // A player's own account. Without Auth0:Management what concerns the sign-in is off.
        services.AddHttpClient<IIdentityProvider, Auth0IdentityProvider>(client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<IAccountSettingsService, AccountSettingsService>();
        services.AddAccountLimits();

        // Problems that players report, in the table and in a bucket.
        services.Configure<SupportOptions>(configuration.GetSection(SupportOptions.SectionName));
        services.AddAWSService<IAmazonS3>();
        services.AddSingleton<IReportStorage, S3ReportStorage>();
        services.AddSingleton<ProblemReportRepository>();
        services.AddSingleton<IProblemReportStore>(sp => sp.GetRequiredService<ProblemReportRepository>());
        services.AddSingleton<ISupportService, SupportService>();

        // Subscriptions are not sold: every player counts as subscribed.
        services.AddSingleton<ISubscriptionService, UnrestrictedSubscriptionService>();

        services.Configure<DevOptions>(configuration.GetSection(DevOptions.SectionName));
        services.AddSingleton<IDevLoginService, DevLoginService>();

        return services;
    }

    /// <summary>Picks DevBearer for tokens issued by the dev login and the regular (Auth0) scheme for everything else.</summary>
    private const string DevOrAuth0Scheme = "DevOrAuth0";

    private const string DevBearerScheme = "DevBearer";

    /// <summary>
    /// Development only: accept tokens from the dev login (DevController) next to Auth0 tokens.
    /// Call after AddCoreServices, and only in the Development environment.
    /// </summary>
    public static IServiceCollection AddDevServices(this IServiceCollection services, IConfiguration configuration)
    {
        var dev = configuration.GetSection(DevOptions.SectionName).Get<DevOptions>() ?? new DevOptions();
        var auth0 = configuration.GetSection(Auth0Options.SectionName).Get<Auth0Options>() ?? new Auth0Options();

        services
            .AddAuthentication(DevOrAuth0Scheme)
            .AddJwtBearer(DevBearerScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = DevLoginService.Issuer,
                    ValidAudience = auth0.Audience,
                    IssuerSigningKey = dev.GetSigningKey(),
                };
            })
            .AddPolicyScheme(DevOrAuth0Scheme, DevOrAuth0Scheme, options =>
            {
                options.ForwardDefaultSelector = context => IsDevToken(context)
                    ? DevBearerScheme
                    : JwtBearerDefaults.AuthenticationScheme;
            });

        return services;
    }

    private static bool IsDevToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var handler = new JsonWebTokenHandler();
        var raw = header["Bearer ".Length..].Trim();
        return handler.CanReadToken(raw) && string.Equals(handler.ReadJsonWebToken(raw).Issuer, DevLoginService.Issuer, StringComparison.Ordinal);
    }
}
