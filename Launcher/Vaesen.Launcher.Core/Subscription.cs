namespace Vaesen.Launcher.Core;

public enum SubscriptionState { Active, Inactive, Unknown }

public sealed record SubscriptionStatus(SubscriptionState State)
{
    public bool CanPlay => State == SubscriptionState.Active;
}

public interface ISubscriptionService
{
    Task<SubscriptionStatus> GetStatusAsync(CancellationToken ct = default);
}

/// <summary>
/// Stand-in until the launcher signs in and asks VaesenAPI for the account's subscription: everyone is active.
/// </summary>
public sealed class PlaceholderSubscriptionService : ISubscriptionService
{
    public Task<SubscriptionStatus> GetStatusAsync(CancellationToken ct = default) =>
        Task.FromResult(new SubscriptionStatus(SubscriptionState.Active));
}
