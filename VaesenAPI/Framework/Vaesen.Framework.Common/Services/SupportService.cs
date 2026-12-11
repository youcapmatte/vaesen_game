using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Repositorys;
using Vaesen.Framework.Core.Models;

namespace Vaesen.Framework.Common.Services;

/// <summary>Where a report and its logs lie for whoever looks into it.</summary>
public interface IReportStorage
{
    /// <summary>False: no bucket is configured, and reports are only in the table.</summary>
    bool IsConfigured { get; }

    Task SaveAsync(ProblemReport report, CancellationToken cancellationToken = default);

    /// <summary>An address the launcher may PUT the logs to once, as application/zip, for a quarter of an hour.</summary>
    Task<string> GetLogsUploadUrlAsync(string reportId);

    /// <summary>Removes a report and its logs, when the account of whoever sent it is deleted. Gone already is fine.</summary>
    Task DeleteAsync(string reportId, CancellationToken cancellationToken = default);
}

/// <summary>{prefix}{reportId}/report.json and logs.zip in the bucket of <see cref="SupportOptions"/>.</summary>
public sealed class S3ReportStorage(IAmazonS3 s3, IOptions<SupportOptions> options, TimeProvider timeProvider) : IReportStorage
{
    private static readonly TimeSpan UploadWithin = TimeSpan.FromMinutes(15);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ReportsBucket);

    public Task SaveAsync(ProblemReport report, CancellationToken cancellationToken = default) => s3.PutObjectAsync(new PutObjectRequest
    {
        BucketName = options.Value.ReportsBucket,
        Key = KeyOf(report.Id, "report.json"),
        ContentType = "application/json",
        ContentBody = JsonConvert.SerializeObject(report, Formatting.Indented),
    }, cancellationToken);

    public Task<string> GetLogsUploadUrlAsync(string reportId) => s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
    {
        BucketName = options.Value.ReportsBucket,
        Key = KeyOf(reportId, "logs.zip"),
        Verb = HttpVerb.PUT,
        ContentType = "application/zip",
        Expires = timeProvider.GetUtcNow().UtcDateTime + UploadWithin,
    });

    public async Task DeleteAsync(string reportId, CancellationToken cancellationToken = default)
    {
        await s3.DeleteObjectAsync(options.Value.ReportsBucket, KeyOf(reportId, "report.json"), cancellationToken).ConfigureAwait(false);
        await s3.DeleteObjectAsync(options.Value.ReportsBucket, KeyOf(reportId, "logs.zip"), cancellationToken).ConfigureAwait(false);
    }

    private string KeyOf(string reportId, string file) => $"{options.Value.ReportsPrefix}{reportId}/{file}";
}

public interface ISupportService
{
    Task<ResultBase<ProblemReportView>> ReportAsync(Account caller, ProblemReportRequest? request, CancellationToken cancellationToken = default);
}

public sealed class SupportService(IProblemReportStore reports, IReportStorage storage, ILogger<SupportService> logger) : ISupportService
{
    public async Task<ResultBase<ProblemReportView>> ReportAsync(Account caller, ProblemReportRequest? request, CancellationToken cancellationToken = default)
    {
        var ret = new ResultBase<ProblemReportView>();
        var description = (request?.Description ?? "").Trim();
        if (description.Length is 0 or > ProblemReport.MaxDescriptionLength)
        {
            return ret.Fail(
                description.Length == 0 ? "Tell what happened." : $"A report can be {ProblemReport.MaxDescriptionLength} characters long.", ErrorCodes.Invalid);
        }

        var report = new ProblemReport
        {
            AccountId = caller.Id,
            CreatedBy = caller.Id,
            GameId = Short(request!.GameId),
            GameVersion = Short(request.GameVersion),
            LauncherVersion = Short(request.LauncherVersion),
            Platform = Short(request.Platform),
            Description = description,
            HasLogs = request.HasLogs && storage.IsConfigured,
        };
        var saved = await reports.CreateAsync(report, cancellationToken).ConfigureAwait(false);
        if (!saved.Success)
        {
            return ret.Fail(saved.ErrorMessage, saved.ErrorCode);
        }

        string? uploadUrl = null;
        if (storage.IsConfigured)
        {
            try
            {
                await storage.SaveAsync(report, cancellationToken).ConfigureAwait(false);
                uploadUrl = report.HasLogs ? await storage.GetLogsUploadUrlAsync(report.Id).ConfigureAwait(false) : null;
            }
            catch (Exception e) when (e is Amazon.Runtime.AmazonClientException or Amazon.Runtime.AmazonServiceException)
            {
                // What the player wrote is in the table; only the copy next to the logs, and the logs, are missing.
                logger.LogError(e, "Problem report {ReportId} could not be put in the bucket.", report.Id);
            }
        }

        logger.LogInformation("Problem report {ReportId} on {GameId} {GameVersion} ({Platform}).", report.Id, report.GameId, report.GameVersion, report.Platform);
        return ret.Ok(new ProblemReportView { Id = report.Id, UploadUrl = uploadUrl });
    }

    private static string Short(string? text) => (text ?? "").Trim() is var trimmed && trimmed.Length > 64 ? trimmed[..64] : trimmed;
}
