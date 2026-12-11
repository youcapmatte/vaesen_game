using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NorseGames.Launcher.Core;

/// <summary>The API said no, or could not be reached. The message can be shown.</summary>
public sealed class ApiException(string message, string? code = null, Exception? inner = null) : Exception(message, inner)
{
    public const string SignedOut = "signed_out";
    public const string Unreachable = "unreachable";
    public const string WrongPassword = "wrong_password";

    public string? Code { get; } = code;
}

/// <summary>The API over HTTP, as the signed-in player: every answer is { success, result, errorMessage, errorCode }.</summary>
/// <param name="accessToken">A token that shows the API who the player is; null when nobody is signed in.</param>
public sealed class ApiClient(StoreSettings settings, HttpClient http, Func<CancellationToken, Task<string?>> accessToken)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private sealed record Envelope<T>(bool Success, T? Result, string? ErrorMessage, string? ErrorCode);

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body = null, CancellationToken ct = default)
    {
        var token = await accessToken(ct) ?? throw new ApiException(Texts.T("Sign in first."), ApiException.SignedOut);
        using var request = new HttpRequestMessage(method, new Uri(settings.ApiUrl, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: JsonOptions);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new ApiException(Texts.T("This sign-in is no longer valid. Sign out and sign in again."), ApiException.SignedOut);
            var answer = JsonSerializer.Deserialize<Envelope<T>>(await response.Content.ReadAsStringAsync(ct), JsonOptions);
            if (!response.IsSuccessStatusCode || answer is not { Success: true, Result: not null })
                throw new ApiException(answer?.ErrorMessage is { Length: > 0 } message ? Texts.T(message) : Texts.T("That could not be done right now."), answer?.ErrorCode);
            return answer.Result;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ApiException(Texts.T("The servers cannot be reached right now."), ApiException.Unreachable, e);
        }
    }

    /// <summary>Whether the API answers at all. Needs nobody signed in.</summary>
    public async Task<bool> IsThereAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await http.GetAsync(new Uri(settings.ApiUrl, "health"), timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }
}
