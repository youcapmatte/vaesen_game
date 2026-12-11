using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NorseGames.Launcher.Core;

/// <summary>
/// Where players sign in: the Auth0 tenant and the launcher's application in it. Not secrets: a native application
/// has none, which is what PKCE is for.
/// </summary>
public sealed record AccountSettings
{
    /// <summary>The tenant every launcher uses unless overridden.</summary>
    public const string DefaultAuthority = "https://dev-re8bixoo5abz4icf.us.auth0.com/";

    /// <summary>
    /// The client id of the "Norse Games Launcher" application (type Native) in the tenant. With it empty
    /// the launcher has no account area at all.
    /// </summary>
    public const string DefaultClientId = "c5JRYy66NGkt9yNiEZ4T3Zj9QPmLJbYg";

    /// <summary>The identifier of the "Vaesen API" in the tenant: the store only takes tokens made for it.</summary>
    public const string DefaultAudience = "https://api.vaesen.game";

    public const string AuthorityVariable = "NORSEGAMES_AUTH_AUTHORITY";
    public const string AudienceVariable = "NORSEGAMES_AUTH_AUDIENCE";
    public const string ClientIdVariable = "NORSEGAMES_AUTH_CLIENT_ID";
    public const string ConnectionVariable = "NORSEGAMES_AUTH_CONNECTION";

    /// <summary>Auth0's database of e-mail addresses and passwords: where the launcher's own forms sign in and up.</summary>
    public const string DefaultConnection = "Username-Password-Authentication";

    /// <summary>The issuer, with the slash at the end: https://{tenant}/.</summary>
    public required Uri Authority { get; init; }
    public required string ClientId { get; init; }
    /// <summary>The API the access token is for. Empty asks for none: the token then only says who the player is.</summary>
    public string Audience { get; init; } = "";
    /// <summary>The connection (Auth0's word) that holds the accounts made with an e-mail address and a password.</summary>
    public string Connection { get; init; } = DefaultConnection;

    /// <summary>
    /// The browser comes back to http://127.0.0.1:{port}/callback on the first of these that is free. Each one is
    /// listed under "Allowed Callback URLs" of the application: Auth0 compares the whole address.
    /// </summary>
    public IReadOnlyList<int> CallbackPorts { get; init; } = [51789, 51790, 51791];

    public bool IsConfigured => ClientId.Length > 0;

    public string CallbackUrl(int port) => $"http://127.0.0.1:{port}/callback";

    /// <summary>The built-in settings, or what the environment says instead (for a development tenant).</summary>
    public static AccountSettings FromEnvironment()
    {
        string Setting(string variable, string fallback) =>
            Environment.GetEnvironmentVariable(variable) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
        var authority = Setting(AuthorityVariable, DefaultAuthority);
        return new AccountSettings
        {
            Authority = new Uri(authority.EndsWith('/') ? authority : authority + "/"),
            ClientId = Setting(ClientIdVariable, DefaultClientId),
            Audience = Setting(AudienceVariable, DefaultAudience),
            Connection = Setting(ConnectionVariable, DefaultConnection),
        };
    }
}

/// <summary>Who is signed in.</summary>
/// <param name="Id">The account's id at the sign-in service (the token's "sub"): never changes, unlike name and e-mail.</param>
public sealed record Account(string Id, string Name, string Email)
{
    /// <summary>What to call the player: the name, or the e-mail address where the name is missing or only repeats it.</summary>
    public string DisplayName => Name.Length > 0 ? Name : Email.Length > 0 ? Email : Texts.T("Signed in");
}

/// <summary>Signing in did not work, with a sentence the player can read.</summary>
public sealed class SignInException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>The sign-in service's own word for what went wrong ("invalid_grant"), or empty.</summary>
    public string Code { get; init; } = "";

    /// <summary>The password was right, and the account wants a code from an authenticator app too.</summary>
    public const string SecondStep = "mfa_required";
    /// <summary>The second step took too long: the password has to be given again.</summary>
    public const string StartAgain = "start_again";

    /// <summary>With <see cref="SecondStep"/>: what the sign-in goes on with.</summary>
    internal string Ticket { get; init; } = "";
}

/// <summary>What an authenticator app needs to make codes for this account, shown once.</summary>
/// <param name="Secret">For typing in by hand.</param>
/// <param name="Address">The same as an address for the app ("otpauth://…"): what the square picture holds.</param>
/// <param name="RecoveryCodes">Each signs in once without the app, when the phone is gone.</param>
public sealed record AuthenticatorSetup(string Secret, string Address, IReadOnlyList<string> RecoveryCodes);

/// <summary>What a player fills in to make an account.</summary>
/// <param name="Country">Where the player lives, as an ISO 3166 two-letter code ("SE").</param>
public sealed record NewAccount(string FirstName, string LastName, string Email, string Country, string Password);

/// <summary>
/// Keeps what lets the launcher stay signed in between runs, in the system's own store for secrets (never a plain
/// file). One short text per launcher installation.
/// </summary>
public interface ICredentialStore
{
    /// <summary>False where the machine has no store: the player is then signed in until the launcher closes.</summary>
    bool IsAvailable { get; }
    string? Load();
    void Save(string secret);
    void Delete();
}

/// <summary>
/// The player's Norse Games account: making one, signing in and asking for a new password from the launcher's own
/// forms (the e-mail address and password go straight to the sign-in service and are kept nowhere), signing in
/// through the system browser instead (OAuth 2 authorization code with PKCE, the browser coming back to a port on
/// this machine), staying signed in with a refresh token kept in an <see cref="ICredentialStore"/>, and signing out.
/// </summary>
public sealed class AccountService(AccountSettings settings, ICredentialStore store, HttpClient http, Action<Uri> openBrowser)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private string? _refreshToken;
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpires;

    public bool IsConfigured => settings.IsConfigured;

    /// <summary>Who is signed in, or null.</summary>
    public Account? Account { get; private set; }

    /// <summary>How long the player has to finish in the browser.</summary>
    public TimeSpan BrowserTimeout { get; init; } = TimeSpan.FromMinutes(10);

    private sealed record Stored(string RefreshToken, string Id, string Name, string Email);

    /// <summary>
    /// Signs in again as whoever was signed in when the launcher closed. Null when nobody was, or when the sign-in
    /// service no longer accepts it. When the service cannot be reached the player stays signed in as they were.
    /// </summary>
    public async Task<Account?> RestoreAsync(CancellationToken ct = default)
    {
        if (!IsConfigured)
            return null;
        Stored? stored;
        try
        {
            stored = store.Load() is { Length: > 0 } text ? JsonSerializer.Deserialize<Stored>(text, JsonOptions) : null;
        }
        catch (JsonException)
        {
            stored = null;
        }
        if (stored is null || string.IsNullOrEmpty(stored.RefreshToken))
            return null;

        _refreshToken = stored.RefreshToken;
        Account = new Account(stored.Id ?? "", stored.Name ?? "", stored.Email ?? "");
        try
        {
            await RefreshAsync(ct);
        }
        catch (SignInException)
        {
            Forget();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            // Away from the network: still the same player, and the next call for a token tries again.
        }
        return Account;
    }

    /// <summary>
    /// Opens the browser on the sign-in page, or with <paramref name="signUp"/> on the page that makes an account,
    /// and waits for the player to finish there. Throws <see cref="SignInException"/> when it does not work and
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> says to stop waiting.
    /// </summary>
    public async Task<Account> SignInAsync(bool signUp, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new SignInException(Texts.T("This launcher has not been set up for accounts yet."));

        var (listener, port) = Listen();
        using var _ = listener;
        var redirect = settings.CallbackUrl(port);
        var verifier = RandomText(48);
        var state = RandomText(24);
        var nonce = RandomText(24);

        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = settings.ClientId,
            ["redirect_uri"] = redirect,
            ["scope"] = "openid profile email offline_access",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            // Whoever the browser was signed in as last is not necessarily who is at the launcher now.
            ["prompt"] = "login",
        };
        if (signUp)
            query["screen_hint"] = "signup";
        if (settings.Audience.Length > 0)
            query["audience"] = settings.Audience;
        var address = new Uri(settings.Authority, "authorize?" + string.Join("&", query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")));

        try
        {
            openBrowser(address);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new SignInException(Texts.T("The browser could not be opened."), e);
        }

        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waiting.CancelAfter(BrowserTimeout);
        Dictionary<string, string> answer;
        try
        {
            answer = await WaitForBrowserAsync(listener, state, waiting.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SignInException(Texts.T("Nothing came back from the browser in time. Try again."));
        }

        if (answer.TryGetValue("error", out var error))
        {
            throw new SignInException(error == "access_denied"
                ? Texts.T("Signing in was cancelled in the browser.")
                : Texts.T("Signing in did not work: {0}", answer.GetValueOrDefault("error_description") is { Length: > 0 } why ? why : error));
        }
        if (!answer.TryGetValue("code", out var code) || code.Length == 0)
            throw new SignInException(Texts.T("The browser came back without an answer. Try again."));

        JsonElement tokens;
        try
        {
            tokens = await TokenAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = settings.ClientId,
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirect,
            }, ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new SignInException(Texts.T("The sign-in service could not be reached. Try again."), e);
        }

        if (!tokens.TryGetProperty("id_token", out var idToken) || idToken.ValueKind != JsonValueKind.String)
            throw new SignInException(Texts.T("The sign-in service did not say who signed in."));
        Account = ReadIdToken(idToken.GetString()!, nonce);
        Keep(tokens);
        return Account;
    }

    /// <summary>The shortest password the launcher sends on. The sign-in service has the last word on what is strong enough.</summary>
    public const int MinimumPasswordLength = 8;

    /// <summary>
    /// Signs in with what the player typed into the launcher. Throws <see cref="SignInException"/> with a sentence
    /// for the player when it does not work.
    /// </summary>
    public async Task<Account> SignInWithPasswordAsync(string email, string password, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new SignInException(Texts.T("This launcher has not been set up for accounts yet."));
        email = email.Trim();
        if (email.Length == 0 || password.Length == 0)
            throw new SignInException(Texts.T("Enter your e-mail address and password."));

        var form = new Dictionary<string, string>
        {
            // Auth0's password grant, held to the one connection: no other way in answers to an address and a password.
            ["grant_type"] = "http://auth0.com/oauth/grant-type/password-realm",
            ["realm"] = settings.Connection,
            ["client_id"] = settings.ClientId,
            ["username"] = email,
            ["password"] = password,
            ["scope"] = "openid profile email offline_access",
        };
        if (settings.Audience.Length > 0)
            form["audience"] = settings.Audience;

        JsonElement tokens;
        try
        {
            tokens = await TokenAsync(form, ct);
        }
        catch (SignInException e)
        {
            _ticket = e.Code == SignInException.SecondStep ? e.Ticket : "";
            throw new SignInException(e.Code switch
            {
                "invalid_grant" => Texts.T("Wrong e-mail address or password."),
                "too_many_attempts" => Texts.T("Too many attempts. Wait a while, then try again, or reset your password."),
                SignInException.SecondStep => Texts.T("Enter the code from your authenticator app."),
                _ => e.Message,
            }, e) { Code = e.Code };
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new SignInException(Texts.T("The sign-in service could not be reached. Try again."), e);
        }

        if (!tokens.TryGetProperty("id_token", out var idToken) || idToken.ValueKind != JsonValueKind.String)
            throw new SignInException(Texts.T("The sign-in service did not say who signed in."));
        Account = ReadIdToken(idToken.GetString()!, nonce: null);
        Keep(tokens);
        return Account;
    }

    /// <summary>What the second step goes on with, from the password until the code.</summary>
    private string _ticket = "";

    /// <summary>A code that signs in once without the app, given in place of the one that was just used. Empty otherwise.</summary>
    public string NewRecoveryCode { get; private set; } = "";

    /// <summary>
    /// After the password, when the account wants a second step: what to put into an authenticator app, or null when the
    /// player has done that before and only the code is missing.
    /// </summary>
    public async Task<AuthenticatorSetup?> PrepareSecondStepAsync(CancellationToken ct = default)
    {
        var known = await SendWithTicketAsync(HttpMethod.Get, "mfa/authenticators", null, ct);
        if (known.ValueKind == JsonValueKind.Array && known.EnumerateArray().Any(a =>
                a.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True
                && a.TryGetProperty("authenticator_type", out var type) && type.ValueEquals("otp")))
            return null;

        var made = await SendWithTicketAsync(HttpMethod.Post, "mfa/associate", new { authenticator_types = new[] { "otp" } }, ct);
        string Text(string name) => made.ValueKind == JsonValueKind.Object && made.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        if (Text("secret").Length == 0 || Text("barcode_uri").Length == 0)
            throw new SignInException(Texts.T("The sign-in service gave an answer that cannot be read."));
        return new AuthenticatorSetup(Text("secret"), Text("barcode_uri"),
            made.TryGetProperty("recovery_codes", out var codes) && codes.ValueKind == JsonValueKind.Array
                ? [.. codes.EnumerateArray().Where(code => code.ValueKind == JsonValueKind.String).Select(code => code.GetString()!)]
                : []);
    }

    /// <summary>Finishes signing in with the code the app shows, or with a recovery code.</summary>
    public async Task<Account> FinishSecondStepAsync(string code, CancellationToken ct = default)
    {
        code = string.Concat(code.Where(c => !char.IsWhiteSpace(c) && c != '-'));
        if (code.Length == 0)
            throw new SignInException(Texts.T("Enter the code from your authenticator app."));
        var isFromApp = code.Length == 6 && code.All(char.IsAsciiDigit);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = isFromApp ? "http://auth0.com/oauth/grant-type/mfa-otp" : "http://auth0.com/oauth/grant-type/mfa-recovery-code",
            ["client_id"] = settings.ClientId,
            ["mfa_token"] = _ticket,
            [isFromApp ? "otp" : "recovery_code"] = isFromApp ? code : code.ToUpperInvariant(),
        };
        JsonElement tokens;
        try
        {
            tokens = await TokenAsync(form, ct);
        }
        catch (SignInException e)
        {
            throw e.Code switch
            {
                "expired_token" or "invalid_token" or "access_denied" => new SignInException(Texts.T("That took too long. Sign in again."), e) { Code = SignInException.StartAgain },
                "too_many_attempts" => new SignInException(Texts.T("Too many attempts. Wait a while, then try again."), e) { Code = e.Code },
                "invalid_grant" => new SignInException(Texts.T("That code is not right. Enter the one the app shows now."), e) { Code = e.Code },
                _ => e,
            };
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new SignInException(Texts.T("The sign-in service could not be reached. Try again."), e);
        }
        if (!tokens.TryGetProperty("id_token", out var idToken) || idToken.ValueKind != JsonValueKind.String)
            throw new SignInException(Texts.T("The sign-in service did not say who signed in."));
        _ticket = "";
        NewRecoveryCode = tokens.TryGetProperty("recovery_code", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString()! : "";
        Account = ReadIdToken(idToken.GetString()!, nonce: null);
        Keep(tokens);
        return Account;
    }

    /// <summary>Forgets a sign-in that stopped at its second step.</summary>
    public void DropSecondStep() => _ticket = "";

    private async Task<JsonElement> SendWithTicketAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(settings.Authority, path));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _ticket);
            if (body is not null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new SignInException(Texts.T("That took too long. Sign in again.")) { Code = SignInException.StartAgain };
            if (!response.IsSuccessStatusCode)
                throw new SignInException(Texts.T("The sign-in service is not answering properly. Try again in a while."));
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token)).RootElement.Clone();
        }
        catch (JsonException e)
        {
            throw new SignInException(Texts.T("The sign-in service gave an answer that cannot be read."), e);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SignInException(Texts.T("The sign-in service could not be reached. Try again."), e);
        }
    }

    /// <summary>
    /// Makes an account from the launcher's form and signs in as it. The sign-in service then sends a mail to
    /// confirm the address. Throws <see cref="SignInException"/> with a sentence for the player when it does not work.
    /// </summary>
    public async Task<Account> SignUpAsync(NewAccount details, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new SignInException(Texts.T("This launcher has not been set up for accounts yet."));
        var first = details.FirstName.Trim();
        var last = details.LastName.Trim();
        var email = details.Email.Trim();
        var country = details.Country.Trim().ToUpperInvariant();
        if (first.Length == 0 || last.Length == 0)
            throw new SignInException(Texts.T("Enter your first and last name."));
        if (first.Length > 100 || last.Length > 100)
            throw new SignInException(Texts.T("That name is too long."));
        if (!LooksLikeEmail(email))
            throw new SignInException(Texts.T("Enter your e-mail address."));
        if (country.Length != 2)
            throw new SignInException(Texts.T("Choose the country you live in."));
        if (details.Password.Length < MinimumPasswordLength)
            throw new SignInException(Texts.T("Choose a password of at least {0} characters.", MinimumPasswordLength));

        var (status, answer) = await PostJsonAsync("dbconnections/signup", new Dictionary<string, object>
        {
            ["client_id"] = settings.ClientId,
            ["connection"] = settings.Connection,
            ["email"] = email,
            ["password"] = details.Password,
            ["given_name"] = first,
            ["family_name"] = last,
            ["name"] = first + " " + last,
            ["user_metadata"] = new Dictionary<string, string> { ["country"] = country },
        }, ct);
        if (status != HttpStatusCode.OK)
        {
            string Text(string name) => answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            var code = Text("code");
            throw new SignInException(code switch
            {
                "invalid_password" or "password_strength_error" => Texts.T("That password is too weak. Choose a longer one."),
                "password_dictionary_error" => Texts.T("That password is too common. Choose another."),
                "password_no_user_info_error" => Texts.T("The password must not contain your name or e-mail address."),
                // The service does not say that an address is taken, so nobody can ask it who has an account.
                "invalid_signup" or "user_exists" or "username_exists" =>
                    Texts.T("No account could be made with this e-mail address. If you already have one, sign in or reset your password."),
                _ when (int)status == 429 => Texts.T("Too many attempts. Wait a while, then try again."),
                _ => Text("description") is { Length: > 0 } why ? Texts.T("The account could not be made: {0}", why) : Texts.T("The account could not be made. Try again."),
            }) { Code = code };
        }

        return await SignInWithPasswordAsync(email, details.Password, ct);
    }

    /// <summary>
    /// Asks the sign-in service to mail a link for choosing a new password. It answers the same whether or not the
    /// address has an account. Throws <see cref="SignInException"/> when the request does not get through.
    /// </summary>
    public async Task RequestPasswordResetAsync(string email, CancellationToken ct = default)
    {
        if (!IsConfigured)
            throw new SignInException(Texts.T("This launcher has not been set up for accounts yet."));
        email = email.Trim();
        if (!LooksLikeEmail(email))
            throw new SignInException(Texts.T("Enter your e-mail address."));
        var (status, _) = await PostJsonAsync("dbconnections/change_password", new Dictionary<string, object>
        {
            ["client_id"] = settings.ClientId,
            ["connection"] = settings.Connection,
            ["email"] = email,
        }, ct);
        if (status != HttpStatusCode.OK)
            throw new SignInException((int)status == 429 ? Texts.T("Too many attempts. Wait a while, then try again.") : Texts.T("The mail could not be sent. Try again."));
    }

    private static bool LooksLikeEmail(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 && at < email.Length - 1 && email.Length <= 254 && !email.Any(char.IsWhiteSpace);
    }

    /// <summary>Posts to the sign-in service's own endpoints for accounts. The answer's body when it is JSON, else nothing.</summary>
    private async Task<(HttpStatusCode Status, JsonElement Answer)> PostJsonAsync(string path, Dictionary<string, object> body, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(new Uri(settings.Authority, path), content, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            if ((int)response.StatusCode >= 500)
                throw new SignInException(Texts.T("The sign-in service is not answering properly. Try again in a while."));
            try
            {
                return (response.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
            }
            catch (JsonException)
            {
                return (response.StatusCode, default);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SignInException(Texts.T("The sign-in service did not answer in time. Try again."));
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new SignInException(Texts.T("The sign-in service could not be reached. Try again."), e);
        }
    }

    /// <summary>
    /// A token to show an API that the player is signed in, fresh enough to use. Null when nobody is signed in or a
    /// new one cannot be had right now.
    /// </summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        if (Account is null)
            return null;
        if (_accessToken is not null && DateTimeOffset.UtcNow < _accessTokenExpires - TimeSpan.FromMinutes(1))
            return _accessToken;
        try
        {
            await RefreshAsync(ct);
            return _accessToken;
        }
        catch (SignInException)
        {
            Forget();
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            return null;
        }
    }

    /// <summary>Forgets the player on this machine, and tells the sign-in service that the launcher's token is void.</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        var token = _refreshToken;
        Forget();
        if (token is null)
            return;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = settings.ClientId, ["token"] = token });
            using var response = await http.PostAsync(new Uri(settings.Authority, "oauth/revoke"), content, timeout.Token);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            // Signed out here either way; the token runs out by itself.
        }
    }

    private void Forget()
    {
        Account = null;
        _refreshToken = null;
        _accessToken = null;
        try
        {
            store.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
    }

    private async Task RefreshAsync(CancellationToken ct)
    {
        if (_refreshToken is null)
            throw new SignInException(Texts.T("Not signed in."));
        var tokens = await TokenAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = settings.ClientId,
            ["refresh_token"] = _refreshToken,
        }, ct);
        if (tokens.TryGetProperty("id_token", out var idToken) && idToken.ValueKind == JsonValueKind.String)
            Account = ReadIdToken(idToken.GetString()!, nonce: null);
        Keep(tokens);
    }

    /// <summary>Takes the tokens of an answer into use and keeps the refresh token for next time.</summary>
    private void Keep(JsonElement tokens)
    {
        _accessToken = tokens.TryGetProperty("access_token", out var access) ? access.GetString() : null;
        var seconds = tokens.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var value) ? value : 0;
        _accessTokenExpires = DateTimeOffset.UtcNow.AddSeconds(seconds);
        // With rotation every answer brings a new refresh token and voids the one it was asked with.
        if (tokens.TryGetProperty("refresh_token", out var refresh) && refresh.GetString() is { Length: > 0 } rotated)
            _refreshToken = rotated;
        if (_refreshToken is null || Account is null || !store.IsAvailable)
            return;
        try
        {
            store.Save(JsonSerializer.Serialize(new Stored(_refreshToken, Account.Id, Account.Name, Account.Email), JsonOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Signed in until the launcher closes.
        }
    }

    /// <summary>Asks the token endpoint. A refusal is a <see cref="SignInException"/>; not getting through is whatever HttpClient throws.</summary>
    private async Task<JsonElement> TokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        string body;
        HttpStatusCode status;
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await http.PostAsync(new Uri(settings.Authority, "oauth/token"), content, timeout.Token);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException("The sign-in service did not answer in time.");
        }

        if ((int)status >= 500)
            throw new HttpRequestException($"The sign-in service answered {(int)status}.");
        JsonElement json;
        try
        {
            json = JsonDocument.Parse(body).RootElement.Clone();
        }
        catch (JsonException e)
        {
            throw new HttpRequestException("The sign-in service gave an answer that cannot be read.", e);
        }
        if (status != HttpStatusCode.OK || json.ValueKind != JsonValueKind.Object)
        {
            var why = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error_description", out var description) ? description.GetString() : null;
            var code = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString()! : "";
            throw new SignInException(Texts.T("The sign-in service refused: {0}", why ?? $"{(int)status}")) { Code = code, Ticket = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("mfa_token", out var ticket) && ticket.ValueKind == JsonValueKind.String ? ticket.GetString()! : "" };
        }
        return json;
    }

    /// <summary>
    /// Who the id token is about. It came straight from the token endpoint over TLS, so it is not checked against
    /// the service's signing keys; that it is this service's, for this launcher, for this sign-in and not stale, is.
    /// </summary>
    private Account ReadIdToken(string token, string? nonce)
    {
        JsonElement claims;
        try
        {
            var parts = token.Split('.');
            claims = JsonDocument.Parse(FromBase64Url(parts[1])).RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or FormatException or IndexOutOfRangeException)
        {
            throw new SignInException(Texts.T("The sign-in service gave an answer that cannot be read."), e);
        }

        string Text(string name) => claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var audience = claims.TryGetProperty("aud", out var aud)
            ? aud.ValueKind == JsonValueKind.Array ? aud.EnumerateArray().Select(a => a.GetString()).ToArray() : [aud.GetString()]
            : [];
        var expires = claims.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
        if (Text("iss").TrimEnd('/') != settings.Authority.ToString().TrimEnd('/')
            || !audience.Contains(settings.ClientId)
            || expires < DateTimeOffset.UtcNow.AddMinutes(-5)
            || (nonce is not null && Text("nonce") != nonce)
            || Text("sub").Length == 0)
            throw new SignInException(Texts.T("The sign-in service's answer was not meant for this launcher."));

        var email = Text("email");
        var name = Text("name");
        // Without a name of its own, Auth0 gives the e-mail address as the name; a nickname reads better.
        if (name.Length == 0 || name == email)
            name = Text("nickname") is { Length: > 0 } nickname ? nickname : name;
        return new Account(Text("sub"), name, email);
    }

    private (TcpListener Listener, int Port) Listen()
    {
        foreach (var port in settings.CallbackPorts)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (SocketException)
            {
                listener.Dispose();
            }
        }
        throw new SignInException(Texts.T("Signing in needs one of the ports {0} on this computer, and all are in use. Close other launchers and try again.", string.Join(", ", settings.CallbackPorts)));
    }

    /// <summary>Answers the browser until it comes to /callback with our state, and gives what it brought.</summary>
    private static async Task<Dictionary<string, string>> WaitForBrowserAsync(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            try
            {
                using var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
                read.CancelAfter(TimeSpan.FromSeconds(10));
                var stream = client.GetStream();
                var target = await ReadRequestTargetAsync(stream, read.Token);
                var split = target?.IndexOf('?') ?? -1;
                var path = split < 0 ? target : target![..split];
                var answer = split < 0 ? [] : ParseQuery(target![(split + 1)..]);
                var ours = path == "/callback" && answer.GetValueOrDefault("state") == state;
                var failed = ours && answer.ContainsKey("error");
                await RespondAsync(stream, ours ? 200 : 404, !ours ? Page("Nothing here", "This address belongs to the Norse Launcher.")
                    : failed ? Page("Not signed in", "Go back to the Norse Launcher to try again. You can close this tab.")
                    : Page("You are signed in", "Go back to the Norse Launcher. You can close this tab."), read.Token);
                if (ours)
                    return answer;
            }
            catch (Exception e) when (e is IOException or SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // A connection that said nothing (browsers open spares): wait for the next.
            }
        }
    }

    private static async Task<string?> ReadRequestTargetAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0)
                break;
            length += read;
            if (Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal))
                break;
        }
        var line = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0].Split(' ');
        return line.Length >= 2 && line[0] == "GET" ? line[1] : null;
    }

    private static async Task RespondAsync(Stream stream, int status, string html, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(html);
        var head = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\n" +
                   "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    private static string Page(string title, string text) =>
        "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Norse Launcher</title><style>" +
        "body{margin:0;height:100vh;display:grid;place-items:center;background:#0D1311;color:#E9E4D8;font-family:system-ui,sans-serif}" +
        "main{text-align:center}h1{font-family:Georgia,serif;font-weight:normal;letter-spacing:.08em}p{color:#9AA39C}" +
        $"</style></head><body><main><h1>{WebUtility.HtmlEncode(title)}</h1><p>{WebUtility.HtmlEncode(text)}</p></main></body></html>";

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = pair.IndexOf('=');
            var name = split < 0 ? pair : pair[..split];
            var value = split < 0 ? "" : pair[(split + 1)..];
            result[Uri.UnescapeDataString(name.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        return result;
    }

    private static string RandomText(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        text = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(text.PadRight(text.Length + (4 - text.Length % 4) % 4, '='));
    }
}
