namespace NorseGames.Launcher.Core;

public enum SubscriptionState { Active, Inactive, Unknown }

public sealed record SubscriptionStatus(SubscriptionState State)
{
    public bool CanPlay => State == SubscriptionState.Active;
}

public interface ISubscriptionService
{
    /// <summary>Whether the account may play <paramref name="game"/>.</summary>
    Task<SubscriptionStatus> GetStatusAsync(GameDefinition game, CancellationToken ct = default);
}

/// <summary>
/// Stand-in until the launcher signs in and asks each game's API for the account's subscription: everyone is active.
/// </summary>
public sealed class PlaceholderSubscriptionService : ISubscriptionService
{
    public Task<SubscriptionStatus> GetStatusAsync(GameDefinition game, CancellationToken ct = default) =>
        Task.FromResult(new SubscriptionStatus(SubscriptionState.Active));
}
