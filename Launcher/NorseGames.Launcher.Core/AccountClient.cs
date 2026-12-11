using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>A guild the player leads: it stops their account from being deleted while it has others in it.</summary>
public sealed record LedGuild(string Id, string Name, int Members);

/// <summary>The player's account as the API has it.</summary>
/// <param name="TwoStep">Signing in asks for a code from an authenticator app too.</param>
/// <param name="Managed">False: the API cannot change the sign-in itself (address, two steps, deletion).</param>
/// <param name="TwoStepAvailable">Two steps can be turned on.</param>
/// <param name="NorseIdChangeableAt">When the NorseID can be changed again, or null for now.</param>
public sealed record AccountDetails(string NorseId, string Email, bool EmailVerified, DateTimeOffset CreatedAt, bool TwoStep, bool Managed,
    DateTimeOffset? NorseIdChangeableAt = null, IReadOnlyList<LedGuild>? LeadsGuilds = null, bool TwoStepAvailable = false);

/// <summary>The player's account at the API.</summary>
public interface IAccountClient
{
    Task<AccountDetails> GetAsync(CancellationToken ct = default);
    Task<AccountDetails> ChangeNorseIdAsync(string norseId, CancellationToken ct = default);
    Task<AccountDetails> ChangeEmailAsync(string email, string password, CancellationToken ct = default);
    Task<AccountDetails> SetTwoStepAsync(bool enabled, string password, CancellationToken ct = default);
    Task SignOutEverywhereAsync(string password, CancellationToken ct = default);
    /// <summary>Cannot be undone.</summary>
    Task DeleteAsync(string password, string norseId, CancellationToken ct = default);
    /// <summary>Everything kept about the account, as readable JSON.</summary>
    Task<string> GetDataAsync(CancellationToken ct = default);
}

public sealed class AccountClient(ApiClient api) : IAccountClient
{
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public Task<AccountDetails> GetAsync(CancellationToken ct = default) => api.SendAsync<AccountDetails>(HttpMethod.Get, "api/account", null, ct);

    public Task<AccountDetails> ChangeNorseIdAsync(string norseId, CancellationToken ct = default) =>
        api.SendAsync<AccountDetails>(HttpMethod.Put, "api/account/norse-id", new { norseId }, ct);

    public Task<AccountDetails> ChangeEmailAsync(string email, string password, CancellationToken ct = default) =>
        api.SendAsync<AccountDetails>(HttpMethod.Put, "api/account/email", new { email, password }, ct);

    public Task<AccountDetails> SetTwoStepAsync(bool enabled, string password, CancellationToken ct = default) =>
        api.SendAsync<AccountDetails>(HttpMethod.Put, "api/account/two-step", new { enabled, password }, ct);

    public Task SignOutEverywhereAsync(string password, CancellationToken ct = default) =>
        api.SendAsync<bool>(HttpMethod.Post, "api/account/sign-out-everywhere", new { password }, ct);

    public Task DeleteAsync(string password, string norseId, CancellationToken ct = default) =>
        api.SendAsync<bool>(HttpMethod.Post, "api/account/delete", new { password, norseId }, ct);

    public async Task<string> GetDataAsync(CancellationToken ct = default) =>
        JsonSerializer.Serialize(await api.SendAsync<JsonElement>(HttpMethod.Get, "api/account/data", null, ct), Readable);
}
