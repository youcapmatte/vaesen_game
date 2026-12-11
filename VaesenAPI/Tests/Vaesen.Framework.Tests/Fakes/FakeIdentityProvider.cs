using Vaesen.Framework.Common.Models;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests.Fakes;

/// <summary>A sign-in service with the people the test puts in it. Everyone's password is <see cref="Password"/>.</summary>
public sealed class FakeIdentityProvider : IIdentityProvider
{
    public const string Password = "correct horse";

    public Dictionary<string, IdentityUser> Users { get; } = new(StringComparer.Ordinal);

    public List<string> SignedOut { get; } = [];

    public bool IsConfigured { get; set; } = true;

    public bool HasTwoStep { get; set; } = true;

    /// <summary>When set, the named call fails, as when the service cannot be reached.</summary>
    public string? FailingCall { get; set; }

    public void Add(string subject, string email) => Users[subject] = new IdentityUser(subject, email, EmailVerified: true, TwoStep: false);

    public Task<IdentityUser?> GetUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ThrowIf(nameof(GetUserAsync));
        return Task.FromResult(Users.GetValueOrDefault(userId));
    }

    public Task<bool> IsEmailTakenAsync(string email, string exceptUserId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Users.Values.Any(u => u.Id != exceptUserId && string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

    public Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken cancellationToken = default) =>
        Task.FromResult(password == Password && Users.Values.Any(u => u.Email == email) ? PasswordCheck.Right : PasswordCheck.Wrong);

    public Task<bool> SetEmailAsync(string userId, string email, CancellationToken cancellationToken = default)
    {
        Users[userId] = Users[userId] with { Email = email, EmailVerified = false };
        return Task.FromResult(true);
    }

    public Task SetTwoStepAsync(string userId, bool enabled, CancellationToken cancellationToken = default)
    {
        Users[userId] = Users[userId] with { TwoStep = enabled };
        return Task.CompletedTask;
    }

    public Task SignOutEverywhereAsync(string userId, CancellationToken cancellationToken = default)
    {
        SignedOut.Add(userId);
        return Task.CompletedTask;
    }

    public Task DeleteUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        ThrowIf(nameof(DeleteUserAsync));
        Users.Remove(userId);
        return Task.CompletedTask;
    }

    private void ThrowIf(string call)
    {
        if (FailingCall == call)
        {
            throw new IdentityProviderException("The sign-in service is down.");
        }
    }
}

public sealed class FakeReportStorage : IReportStorage
{
    public Dictionary<string, ProblemReport> Reports { get; } = new(StringComparer.Ordinal);

    public bool IsConfigured { get; set; } = true;

    public Task SaveAsync(ProblemReport report, CancellationToken cancellationToken = default)
    {
        Reports[report.Id] = report;
        return Task.CompletedTask;
    }

    public Task<string> GetLogsUploadUrlAsync(string reportId) => Task.FromResult($"https://reports.test/{reportId}/logs.zip");

    public Task DeleteAsync(string reportId, CancellationToken cancellationToken = default)
    {
        Reports.Remove(reportId);
        return Task.CompletedTask;
    }
}
