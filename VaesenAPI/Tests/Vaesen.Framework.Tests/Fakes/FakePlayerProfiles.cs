using System.Collections.Concurrent;
using Vaesen.Framework.Common.Services;

namespace Vaesen.Framework.Tests.Fakes;

public sealed class FakePlayerProfiles : IPlayerProfileSource
{
    private readonly ConcurrentDictionary<string, PlayerProfile> _profiles = new(StringComparer.Ordinal);

    public void Set(string subject, string email, bool verified = true) => _profiles[subject] = new PlayerProfile(email, verified);

    public Task<PlayerProfile?> GetAsync(string subject, CancellationToken cancellationToken = default) =>
        Task.FromResult(_profiles.GetValueOrDefault(subject));
}
