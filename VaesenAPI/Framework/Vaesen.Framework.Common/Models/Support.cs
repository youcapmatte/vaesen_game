using Newtonsoft.Json;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Models;

/// <summary>The "Support" configuration section: where problem reports go.</summary>
public sealed class SupportOptions
{
    public const string SectionName = "Support";

    /// <summary>The bucket reports and their logs are put in, under <see cref="ReportsPrefix"/>. Empty: only the table has them, and no logs are taken.</summary>
    public string? ReportsBucket { get; set; }

    /// <summary>Not readable from outside: the update host keeps everything under "launcher/" to itself.</summary>
    public string ReportsPrefix { get; set; } = "launcher/reports/";
}

/// <summary>
/// A problem a player has told about. Id: "problemreport-{guid}". In the table by account, for the player's own data,
/// and as report.json next to its logs in the bucket, for whoever looks into it.
/// </summary>
public sealed class ProblemReport : BaseCore
{
    public const int MaxDescriptionLength = 4000;

    [JsonProperty("accountId")]
    public string AccountId { get; set; } = "";

    [JsonProperty("gameId")]
    public string GameId { get; set; } = "";

    [JsonProperty("gameVersion")]
    public string GameVersion { get; set; } = "";

    [JsonProperty("launcherVersion")]
    public string LauncherVersion { get; set; } = "";

    [JsonProperty("platform")]
    public string Platform { get; set; } = "";

    [JsonProperty("description")]
    public string Description { get; set; } = "";

    /// <summary>The launcher was given an address to send logs to. Whether they came is seen in the bucket.</summary>
    [JsonProperty("hasLogs")]
    public bool HasLogs { get; set; }
}

public sealed class ProblemReportRequest
{
    [JsonProperty("gameId")]
    public string? GameId { get; set; }

    [JsonProperty("gameVersion")]
    public string? GameVersion { get; set; }

    [JsonProperty("launcherVersion")]
    public string? LauncherVersion { get; set; }

    [JsonProperty("platform")]
    public string? Platform { get; set; }

    [JsonProperty("description")]
    public string? Description { get; set; }

    [JsonProperty("hasLogs")]
    public bool HasLogs { get; set; }
}

public sealed class ProblemReportView
{
    [JsonProperty("id")]
    public string Id { get; set; } = "";

    /// <summary>Where to PUT the logs, as application/zip, within fifteen minutes. Null: there are none to send, or nowhere to.</summary>
    [JsonProperty("uploadUrl")]
    public string? UploadUrl { get; set; }
}
