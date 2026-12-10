using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Vaesen.Framework.Common.Services;
using Vaesen.Framework.Core.Middleware;
using Vaesen.Framework.Core.Services;
using Vaesen.Framework.GameLift.Services;
using Vaesen.Framework.Mystery.Services;
using Vaesen.Framework.Voice.Services;

var builder = WebApplication.CreateBuilder(args);

// The appearance presets the game offers ("Characters:Appearance"), exported from the game's DT_AppearancePresets.
// Optional: without it the API uses its placeholder defaults (AppearanceOptions).
builder.Configuration.AddJsonFile("appearance-presets.json", optional: true, reloadOnChange: false);

builder.Services.AddControllers()
    .AddNewtonsoftJson()
    .AddApplicationPart(typeof(Vaesen.Framework.Common.Api.AccountController).Assembly)
    .AddApplicationPart(typeof(Vaesen.Framework.GameLift.Api.SessionController).Assembly)
    .AddApplicationPart(typeof(Vaesen.Framework.Voice.Api.VoiceController).Assembly)
    .AddApplicationPart(typeof(Vaesen.Framework.Mystery.Api.NpcController).Assembly);

builder.Services.AddCoreServices(builder.Configuration, builder.Environment);
builder.Services.AddCommonServices(builder.Configuration);
builder.Services.AddGameLiftServices(builder.Configuration);
builder.Services.AddVoiceServices(builder.Configuration);

// The mystery engine, for what NPCs of a case know and may say (api/npc). Cases are generated elsewhere (Nexus Table, CaseLab).
// A Society's run of a case (its clock, what the players have learned, what people think of them and remember) is kept
// in the database with its guild and characters. Mystery:RunStore = "File" keeps runs as files on disk instead, for
// running without AWS.
if (!string.Equals(builder.Configuration["Mystery:RunStore"], "File", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<Vaesen.Framework.Mystery.Data.ICaseRunStore, Vaesen.Framework.Mystery.Data.CaseRunRepository>();
}

builder.Services.AddMysteryServices(builder.Configuration);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDevServices(builder.Configuration);
}

// The API serializes with Newtonsoft (enums as strings); describe enums the same way in the OpenAPI document.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new OpenApiInfo
        {
            Title = "Vaesen API",
            Version = "v1",
            Description = "Accounts, characters, subscriptions and GameLift worlds for Vaesen. "
                + "Every response is { success, result, errorMessage, errorCode }.",
        };

        // Lets the docs UI send a token. In Development: POST /api/dev/login, then paste result.accessToken.
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Auth0 access token, or in Development a dev login token (POST /api/dev/login).",
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] });
        return Task.CompletedTask;
    });
});

var app = builder.Build();

app.UseMiddleware<ResultExceptionMiddleware>();
app.UseMiddleware<AccessKeyMiddleware>();

if (app.Environment.IsDevelopment())
{
    // OpenAPI document at /openapi/v1.json, interactive docs at /docs (Scalar, as in Redkeep).
    app.MapOpenApi();
    app.MapScalarApiReference("docs", options =>
    {
        options.Title = "Vaesen API";
        options.Theme = ScalarTheme.DeepSpace;
        options.ShowDeveloperTools = DeveloperToolsVisibility.Always;
    });
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

// After authentication: how fast someone may send is counted per person (FriendLimits).
app.UseRateLimiter();

// Liveness: the process is up. Readiness: its dependencies (DynamoDB, ...) are reachable too.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = check => !check.Tags.Contains(CoreServiceExtensions.ReadyHealthTag) });
app.MapHealthChecks("/health/ready");

app.MapControllers();

app.Run();

// Exposes Program to WebApplicationFactory in the integration tests.
public partial class Program;
