using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NorseGames.Launcher.Core;

namespace NorseGames.Launcher.Tests;

/// <summary>
/// Stands in for the sign-in service: /authorize sends the "browser" back with a code as if the player had signed in,
/// /oauth/token trades codes and refresh tokens the way Auth0 does (PKCE checked, refresh tokens rotated).
/// </summary>
public sealed class FakeSignInService : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, (string Challenge, string Nonce, string Redirect)> _codes = [];
    private int _counter;

    public FakeSignInService()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Authority = new Uri($"http://localhost:{port}/");
        _listener.Prefixes.Add(Authority.ToString());
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public Uri Authority { get; }
    public string ClientId => "launcher-client";
    public string Name { get; set; } = "Elsa Bergman";
    public string Email { get; set; } = "elsa@example.test";
    /// <summary>What the service answers /authorize with instead of a code, as when the player backs out.</summary>
    public string? AuthorizeError { get; set; }
    /// <summary>The service is there but broken.</summary>
    public bool Down { get; set; }
    public Dictionary<string, string> LastAuthorize { get; private set; } = [];

    /// <summary>An account with a password: what the launcher's own forms sign in to and make.</summary>
    public sealed record User(string Email, string Password, string Name, string Country = "");
    /// <summary>The accounts with a password, by e-mail address in lower case. Elsa has one.</summary>
    public Dictionary<string, User> Users { get; } = new() { ["elsa@example.test"] = new("elsa@example.test", ElsaPassword, "Elsa Bergman") };
    public const string ElsaPassword = "nine silver birches";
    /// <summary>What the last form asked the token endpoint for.</summary>
    public Dictionary<string, string> LastPasswordGrant { get; private set; } = [];
    /// <summary>The bodies of the sign-ups asked for, as sent.</summary>
    public List<JsonElement> SignUps { get; } = [];
    /// <summary>The addresses a mail with a link was asked for.</summary>
    public List<string> ResetRequests { get; } = [];
    /// <summary>The error code the token endpoint answers a password with instead of tokens ("too_many_attempts").</summary>
    public string? PasswordGrantError { get; set; }
    /// <summary>Elsa's account asks for a code as well: "none" until an app is connected, then "app". Null is off.</summary>
    public string? SecondStep { get; set; }
    public const string AppCode = "246810";
    public const string RecoveryCode = "RECOVER2WITHTHIS24CHARSX";
    /// <summary>The password was given too long ago.</summary>
    public bool TicketExpired { get; set; }

    public HashSet<string> ValidRefreshTokens { get; } = [];
    public List<string> Revoked { get; } = [];

    /// <summary>The browser: follows the service's redirect back to the launcher.</summary>
    public void Browse(Uri address) => _ = Task.Run(async () =>
    {
        using var browser = new HttpClient();
        using var response = await browser.GetAsync(address);
    });

    public AccountSettings Settings(params int[] ports) => new()
    {
        Authority = Authority,
        ClientId = ClientId,
        CallbackPorts = ports.Length > 0 ? ports : [FreePort()],
    };

    public static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            try
            {
                await HandleAsync(context);
            }
            catch (Exception e) when (e is HttpListenerException or IOException)
            {
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var path = context.Request.Url!.AbsolutePath;
        if (Down)
        {
            await WriteAsync(context, 503, "{}");
        }
        else if (path == "/authorize")
        {
            var query = context.Request.QueryString;
            LastAuthorize = query.AllKeys.ToDictionary(key => key!, key => query[key]!);
            var redirect = query["redirect_uri"]!;
            if (query["client_id"] != ClientId || query["response_type"] != "code" || query["code_challenge_method"] != "S256")
            {
                await WriteAsync(context, 400, "bad request");
                return;
            }
            string back;
            if (AuthorizeError is not null)
            {
                back = $"{redirect}?error={AuthorizeError}&error_description=The+player+said+no&state={Uri.EscapeDataString(query["state"]!)}";
            }
            else
            {
                var code = "code-" + Interlocked.Increment(ref _counter);
                lock (_codes)
                    _codes[code] = (query["code_challenge"]!, query["nonce"]!, redirect);
                back = $"{redirect}?code={code}&state={Uri.EscapeDataString(query["state"]!)}";
            }
            context.Response.Redirect(back);
            context.Response.Close();
        }
        else if (path == "/oauth/token")
        {
            var form = await ReadFormAsync(context);
            if (form.GetValueOrDefault("grant_type") == "authorization_code")
            {
                (string Challenge, string Nonce, string Redirect) issued;
                bool known;
                lock (_codes)
                    known = _codes.Remove(form.GetValueOrDefault("code") ?? "", out issued);
                var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form.GetValueOrDefault("code_verifier") ?? "")))
                    .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                if (!known || challenge != issued.Challenge || form.GetValueOrDefault("redirect_uri") != issued.Redirect || form.GetValueOrDefault("client_id") != ClientId)
                    await WriteAsync(context, 403, """{"error":"invalid_grant","error_description":"Invalid authorization code"}""");
                else
                    await WriteAsync(context, 200, Tokens(issued.Nonce));
            }
            else if (form.GetValueOrDefault("grant_type") == "http://auth0.com/oauth/grant-type/password-realm")
            {
                LastPasswordGrant = form;
                User? user;
                lock (Users)
                    Users.TryGetValue((form.GetValueOrDefault("username") ?? "").ToLowerInvariant(), out user);
                if (PasswordGrantError is not null)
                    await WriteAsync(context, 429, $$"""{"error":"{{PasswordGrantError}}","error_description":"Not now."}""");
                else if (form.GetValueOrDefault("client_id") != ClientId || form.GetValueOrDefault("realm") != "Username-Password-Authentication"
                    || user is null || user.Password != form.GetValueOrDefault("password"))
                    await WriteAsync(context, 403, """{"error":"invalid_grant","error_description":"Wrong email or password."}""");
                else if (SecondStep is not null)
                    await WriteAsync(context, 403, """{"error":"mfa_required","error_description":"Multifactor authentication required","mfa_token":"ticket-1"}""");
                else
                    await WriteAsync(context, 200, Tokens(nonce: null, user));
            }
            else if (form.GetValueOrDefault("grant_type") is "http://auth0.com/oauth/grant-type/mfa-otp" or "http://auth0.com/oauth/grant-type/mfa-recovery-code")
            {
                if (TicketExpired || form.GetValueOrDefault("mfa_token") != "ticket-1")
                    await WriteAsync(context, 401, """{"error":"expired_token","error_description":"mfa_token is expired"}""");
                else if (form.GetValueOrDefault("recovery_code") == RecoveryCode)
                    await WriteAsync(context, 200, Tokens(nonce: null)[..^1] + ""","recovery_code":"THENEXT24CHARACTERSTOKEEP"}""");
                else if (form.GetValueOrDefault("otp") == AppCode)
                {
                    SecondStep = "app";
                    await WriteAsync(context, 200, Tokens(nonce: null));
                }
                else
                    await WriteAsync(context, 403, """{"error":"invalid_grant","error_description":"Invalid otp_code."}""");
            }
            else if (form.GetValueOrDefault("grant_type") == "refresh_token" && ValidRefreshTokens.Remove(form.GetValueOrDefault("refresh_token") ?? ""))
            {
                await WriteAsync(context, 200, Tokens(nonce: null));
            }
            else
            {
                await WriteAsync(context, 403, """{"error":"invalid_grant","error_description":"Unknown or invalid refresh token."}""");
            }
        }
        else if (path is "/mfa/authenticators" or "/mfa/associate" && (TicketExpired || context.Request.Headers["Authorization"] != "Bearer ticket-1"))
        {
            await WriteAsync(context, 401, """{"error":"expired_token"}""");
        }
        else if (path == "/mfa/authenticators")
        {
            await WriteAsync(context, 200, SecondStep == "app"
                ? """[{"id":"recovery-code|1","authenticator_type":"recovery-code","active":true},{"id":"totp|1","authenticator_type":"otp","active":true}]"""
                : "[]");
        }
        else if (path == "/mfa/associate")
        {
            await WriteAsync(context, 200, $$"""{"authenticator_type":"otp","secret":"EN2XKIKPKNBGQYLKJZ2WY4TG","barcode_uri":"otpauth://totp/Norse%20Games:elsa?secret=EN2XKIKPKNBGQYLKJZ2WY4TG&issuer=Norse%20Games","recovery_codes":["{{RecoveryCode}}"]}""");
        }
        else if (path == "/dbconnections/signup")
        {
            var body = await ReadJsonAsync(context);
            SignUps.Add(body);
            string Text(string name) => body.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
            var email = Text("email");
            var password = Text("password");
            bool taken;
            lock (Users)
                taken = Users.ContainsKey(email.ToLowerInvariant());
            if (Text("client_id") != ClientId || Text("connection") != "Username-Password-Authentication" || taken)
                await WriteAsync(context, 400, """{"name":"BadRequestError","code":"invalid_signup","description":"Invalid sign up","statusCode":400}""");
            else if (password.Length < 8)
                await WriteAsync(context, 400, """{"name":"PasswordStrengthError","message":"Password is too weak","code":"invalid_password","description":{"rules":[]},"policy":"* At least 8 characters","statusCode":400}""");
            else if (password == "password123")
                await WriteAsync(context, 400, """{"name":"PasswordDictionaryError","code":"password_dictionary_error","description":"Password is too common","statusCode":400}""");
            else
            {
                var country = body.TryGetProperty("user_metadata", out var metadata) && metadata.TryGetProperty("country", out var value) ? value.GetString() ?? "" : "";
                lock (Users)
                    Users[email.ToLowerInvariant()] = new User(email, password, Text("name"), country);
                await WriteAsync(context, 200, JsonSerializer.Serialize(new { _id = "new", email, email_verified = false }));
            }
        }
        else if (path == "/dbconnections/change_password")
        {
            var body = await ReadJsonAsync(context);
            if (body.GetProperty("client_id").GetString() != ClientId || body.GetProperty("connection").GetString() != "Username-Password-Authentication")
            {
                await WriteAsync(context, 400, """{"error":"bad request"}""");
                return;
            }
            ResetRequests.Add(body.GetProperty("email").GetString()!);
            // Auth0 answers with a sentence, not JSON, and the same whether or not the address has an account.
            await WriteAsync(context, 200, "We've just sent you an email to reset your password.");
        }
        else if (path == "/oauth/revoke")
        {
            var token = (await ReadFormAsync(context)).GetValueOrDefault("token") ?? "";
            ValidRefreshTokens.Remove(token);
            Revoked.Add(token);
            await WriteAsync(context, 200, "");
        }
        else
        {
            await WriteAsync(context, 404, "");
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream);
        return JsonDocument.Parse(await reader.ReadToEndAsync()).RootElement.Clone();
    }

    private string Tokens(string? nonce, User? user = null)
    {
        var refresh = "refresh-" + Interlocked.Increment(ref _counter);
        ValidRefreshTokens.Add(refresh);
        return JsonSerializer.Serialize(new
        {
            access_token = "access-" + _counter,
            refresh_token = refresh,
            id_token = IdToken(new Dictionary<string, object?>
            {
                ["iss"] = Authority.ToString(),
                ["aud"] = ClientId,
                ["sub"] = user is null || user.Email == "elsa@example.test" ? "auth0|elsa" : "auth0|" + user.Email.Split('@')[0],
                ["name"] = user?.Name ?? Name,
                ["email"] = user?.Email ?? Email,
                ["nickname"] = (user?.Email ?? "elsa@").Split('@')[0],
                ["nonce"] = nonce,
                ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
            }),
            expires_in = 3600,
            token_type = "Bearer",
        });
    }

    public static string IdToken(Dictionary<string, object?> claims)
    {
        static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Part("""{"alg":"RS256","typ":"JWT"}""") + "." + Part(JsonSerializer.Serialize(claims.Where(c => c.Value is not null).ToDictionary())) + ".signature";
    }

    private static async Task<Dictionary<string, string>> ReadFormAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream);
        var body = await reader.ReadToEndAsync();
        return body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => WebUtility.UrlDecode(pair[0]), pair => WebUtility.UrlDecode(pair.Length > 1 ? pair[1] : ""));
    }

    private static async Task WriteAsync(HttpListenerContext context, int status, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    public void Dispose() => _listener.Close();
}

public class AccountTests
{
    private static readonly HttpClient Http = new();

    private static AccountService Service(FakeSignInService service, ICredentialStore store, AccountSettings? settings = null, Action<Uri>? browser = null) =>
        new(settings ?? service.Settings(), store, Http, browser ?? service.Browse);

    [Fact]
    public async Task Signing_in_goes_through_the_browser_and_is_remembered_by_the_next_launcher()
    {
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var settings = service.Settings();
        var account = Service(service, store, settings);
        Assert.Null(await account.RestoreAsync());

        var signedIn = await account.SignInAsync(signUp: false);

        Assert.Equal(new Account("auth0|elsa", "Elsa Bergman", "elsa@example.test"), signedIn);
        Assert.Same(signedIn, account.Account);
        Assert.Equal("login", service.LastAuthorize["prompt"]);
        Assert.Equal("openid profile email offline_access", service.LastAuthorize["scope"]);
        Assert.Equal(settings.CallbackUrl(settings.CallbackPorts[0]), service.LastAuthorize["redirect_uri"]);
        Assert.False(service.LastAuthorize.ContainsKey("screen_hint"));
        Assert.StartsWith("access-", await account.GetAccessTokenAsync());
        Assert.Contains("refresh-", store.Secret);

        // The launcher is closed and opened: no browser this time, and the refresh token is a new one.
        var before = store.Secret;
        var next = Service(service, store, browser: _ => Assert.Fail("the browser should stay closed"));
        Assert.Equal(signedIn, await next.RestoreAsync());
        Assert.NotEqual(before, store.Secret);
        Assert.Single(service.ValidRefreshTokens);
    }

    [Fact]
    public async Task Creating_an_account_opens_the_sign_up_page()
    {
        using var service = new FakeSignInService { Name = "new@example.test", Email = "new@example.test" };
        var account = Service(service, new MemoryCredentialStore());

        var created = await account.SignInAsync(signUp: true);

        Assert.Equal("signup", service.LastAuthorize["screen_hint"]);
        // Auth0 gives a new account its e-mail address as name; the nickname reads better.
        Assert.Equal("elsa", created.Name);
        Assert.Equal("new@example.test", created.Email);
    }

    [Fact]
    public async Task Signing_in_with_a_password_needs_no_browser_and_is_remembered()
    {
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var account = Service(service, store, service.Settings() with { Audience = "https://api.example.test" }, _ => Assert.Fail("no browser"));

        var signedIn = await account.SignInWithPasswordAsync("  Elsa@Example.test ", FakeSignInService.ElsaPassword);

        Assert.Equal(new Account("auth0|elsa", "Elsa Bergman", "elsa@example.test"), signedIn);
        Assert.Equal("openid profile email offline_access", service.LastPasswordGrant["scope"]);
        Assert.Equal("https://api.example.test", service.LastPasswordGrant["audience"]);
        Assert.StartsWith("access-", await account.GetAccessTokenAsync());
        // Only what renews the sign-in is kept, never the password.
        Assert.Contains("refresh-", store.Secret);
        Assert.DoesNotContain(FakeSignInService.ElsaPassword, store.Secret);
        Assert.Equal(signedIn, await Service(service, store, browser: _ => Assert.Fail("no browser")).RestoreAsync());
    }

    [Fact]
    public async Task A_wrong_password_and_too_many_attempts_are_said_plainly()
    {
        using var service = new FakeSignInService();
        var account = Service(service, new MemoryCredentialStore());

        var wrong = await Assert.ThrowsAsync<SignInException>(() => account.SignInWithPasswordAsync("elsa@example.test", "not it"));
        Assert.Equal("Wrong e-mail address or password.", wrong.Message);
        var unknown = await Assert.ThrowsAsync<SignInException>(() => account.SignInWithPasswordAsync("nobody@example.test", "whatever"));
        Assert.Equal(wrong.Message, unknown.Message);
        Assert.Equal("Enter your e-mail address and password.", (await Assert.ThrowsAsync<SignInException>(() => account.SignInWithPasswordAsync(" ", "x"))).Message);

        service.PasswordGrantError = "too_many_attempts";
        var blocked = await Assert.ThrowsAsync<SignInException>(() => account.SignInWithPasswordAsync("elsa@example.test", FakeSignInService.ElsaPassword));
        Assert.StartsWith("Too many attempts.", blocked.Message);
        Assert.Null(account.Account);

        service.PasswordGrantError = null;
        service.Down = true;
        Assert.Equal("The sign-in service could not be reached. Try again.",
            (await Assert.ThrowsAsync<SignInException>(() => account.SignInWithPasswordAsync("elsa@example.test", FakeSignInService.ElsaPassword))).Message);
    }

    [Fact]
    public async Task Making_an_account_sends_what_was_filled_in_and_signs_in_as_it()
    {
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var account = Service(service, store, browser: _ => Assert.Fail("no browser"));

        var created = await account.SignUpAsync(new NewAccount(" Nils ", "Holm", "nils@example.test", "se", "four quiet lakes"));

        Assert.Equal(new Account("auth0|nils", "Nils Holm", "nils@example.test"), created);
        var sent = Assert.Single(service.SignUps);
        Assert.Equal("Nils", sent.GetProperty("given_name").GetString());
        Assert.Equal("Holm", sent.GetProperty("family_name").GetString());
        Assert.Equal("Nils Holm", sent.GetProperty("name").GetString());
        Assert.Equal("SE", sent.GetProperty("user_metadata").GetProperty("country").GetString());
        Assert.Contains("refresh-", store.Secret);
        Assert.DoesNotContain("four quiet lakes", store.Secret);
    }

    [Theory]
    [InlineData("", "Holm", "nils@example.test", "SE", "four quiet lakes", "Enter your first and last name.")]
    [InlineData("Nils", "Holm", "nils", "SE", "four quiet lakes", "Enter your e-mail address.")]
    [InlineData("Nils", "Holm", "nils@example.test", "", "four quiet lakes", "Choose the country you live in.")]
    [InlineData("Nils", "Holm", "nils@example.test", "SE", "short", "Choose a password of at least 8 characters.")]
    [InlineData("Nils", "Holm", "nils@example.test", "SE", "password123", "That password is too common. Choose another.")]
    [InlineData("Nils", "Holm", "elsa@example.test", "SE", "four quiet lakes", "No account could be made with this e-mail address. If you already have one, sign in or reset your password.")]
    public async Task An_account_that_cannot_be_made_says_why(string first, string last, string email, string country, string password, string message)
    {
        using var service = new FakeSignInService();
        var account = Service(service, new MemoryCredentialStore());

        var refused = await Assert.ThrowsAsync<SignInException>(() => account.SignUpAsync(new NewAccount(first, last, email, country, password)));

        Assert.Equal(message, refused.Message);
        Assert.Null(account.Account);
    }

    [Fact]
    public async Task Asking_for_a_new_password_asks_the_service_to_send_the_mail()
    {
        using var service = new FakeSignInService();
        var account = Service(service, new MemoryCredentialStore());

        await account.RequestPasswordResetAsync(" elsa@example.test ");
        await account.RequestPasswordResetAsync("nobody@example.test");

        Assert.Equal(["elsa@example.test", "nobody@example.test"], service.ResetRequests);
        Assert.Equal("Enter your e-mail address.", (await Assert.ThrowsAsync<SignInException>(() => account.RequestPasswordResetAsync("elsa"))).Message);
        service.Down = true;
        await Assert.ThrowsAsync<SignInException>(() => account.RequestPasswordResetAsync("elsa@example.test"));
    }

    [Fact]
    public void The_list_of_countries_has_them_once_by_name()
    {
        Assert.Contains(new Country("SE", "Sweden"), Country.All);
        Assert.Contains(Country.All, country => country.Code == "US");
        Assert.Equal(Country.All.Count, Country.All.Select(country => country.Code).Distinct().Count());
        Assert.Equal(Country.All.Select(country => country.Name).Order(StringComparer.OrdinalIgnoreCase), Country.All.Select(country => country.Name));
        Assert.True(Country.All.Count > 150);
    }

    [Fact]
    public async Task Signing_out_forgets_the_player_here_and_voids_the_token_at_the_service()
    {
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        var account = Service(service, store);
        await account.SignInAsync(signUp: false);
        var token = Assert.Single(service.ValidRefreshTokens);

        await account.SignOutAsync();

        Assert.Null(account.Account);
        Assert.Null(store.Secret);
        Assert.Null(await account.GetAccessTokenAsync());
        Assert.Equal([token], service.Revoked);
        Assert.Null(await Service(service, store).RestoreAsync());
    }

    [Fact]
    public async Task A_player_who_backs_out_in_the_browser_is_told_so_and_is_not_signed_in()
    {
        using var service = new FakeSignInService { AuthorizeError = "access_denied" };
        var store = new MemoryCredentialStore();
        var account = Service(service, store);

        var error = await Assert.ThrowsAsync<SignInException>(() => account.SignInAsync(signUp: false));

        Assert.Equal("Signing in was cancelled in the browser.", error.Message);
        Assert.Null(account.Account);
        Assert.Null(store.Secret);
    }

    [Fact]
    public async Task Waiting_for_the_browser_can_be_cancelled_and_ends_by_itself()
    {
        using var service = new FakeSignInService();
        var settings = service.Settings();
        var account = Service(service, new MemoryCredentialStore(), settings, browser: _ => { });
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => account.SignInAsync(signUp: false, cancel.Token));

        // The port is free again for the next try, which gives up when nobody comes.
        var impatient = new AccountService(settings, new MemoryCredentialStore(), Http, _ => { }) { BrowserTimeout = TimeSpan.FromMilliseconds(200) };
        var error = await Assert.ThrowsAsync<SignInException>(() => impatient.SignInAsync(signUp: false));
        Assert.Contains("in time", error.Message);
    }

    [Fact]
    public async Task Someone_else_calling_the_callback_address_does_not_sign_anyone_in()
    {
        using var service = new FakeSignInService();
        var settings = service.Settings();
        Uri? opened = null;
        var account = Service(service, new MemoryCredentialStore(), settings, browser: address => opened = address);
        var signingIn = account.SignInAsync(signUp: false);
        var callback = settings.CallbackUrl(settings.CallbackPorts[0]);

        // Wrong state, a made-up code, another path: all answered, none taken.
        using var stranger = new HttpClient();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(callback + "?code=stolen&state=guess")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(callback.Replace("/callback", "/favicon.ico"))).StatusCode);
        Assert.False(signingIn.IsCompleted);

        // The right state with a code the service never gave out gets as far as the service, which refuses.
        var state = System.Web.HttpUtility.ParseQueryString(opened!.Query)["state"];
        Assert.Equal(HttpStatusCode.OK, (await stranger.GetAsync($"{callback}?code=made-up&state={state}")).StatusCode);
        await Assert.ThrowsAsync<SignInException>(() => signingIn);
        Assert.Null(account.Account);
    }

    [Fact]
    public async Task The_second_callback_port_is_used_when_the_first_is_taken_and_none_free_is_said_plainly()
    {
        using var service = new FakeSignInService();
        var first = FakeSignInService.FreePort();
        var second = FakeSignInService.FreePort();
        var taken = new TcpListener(IPAddress.Loopback, first);
        taken.Start();
        try
        {
            var settings = service.Settings(first, second);
            await Service(service, new MemoryCredentialStore(), settings).SignInAsync(signUp: false);
            Assert.Equal(settings.CallbackUrl(second), service.LastAuthorize["redirect_uri"]);

            var error = await Assert.ThrowsAsync<SignInException>(() =>
                Service(service, new MemoryCredentialStore(), service.Settings(first)).SignInAsync(signUp: false));
            Assert.Contains(first.ToString(), error.Message);
        }
        finally
        {
            taken.Stop();
        }
    }

    [Fact]
    public async Task A_token_the_service_no_longer_accepts_signs_the_player_out_but_a_service_that_is_away_does_not()
    {
        using var service = new FakeSignInService();
        var store = new MemoryCredentialStore();
        await Service(service, store).SignInAsync(signUp: false);

        // Away: still the same player, from what was kept.
        service.Down = true;
        var offline = Service(service, store);
        Assert.Equal("Elsa Bergman", (await offline.RestoreAsync())!.Name);
        Assert.Null(await offline.GetAccessTokenAsync());
        Assert.NotNull(store.Secret);
        service.Down = false;
        Assert.StartsWith("access-", await offline.GetAccessTokenAsync());

        // Voided at the service (signed out everywhere, password changed): signed out here too.
        service.ValidRefreshTokens.Clear();
        Assert.Null(await Service(service, store).RestoreAsync());
        Assert.Null(store.Secret);
    }

    [Theory]
    [InlineData("iss", "https://someone-else.example/")]
    [InlineData("aud", "another-application")]
    [InlineData("nonce", "not-ours")]
    [InlineData("exp", 1000)]
    [InlineData("sub", "")]
    public async Task An_id_token_that_is_not_for_this_sign_in_is_refused(string claim, object value)
    {
        // A service of its own that answers the token call with a doctored id token.
        var port = FakeSignInService.FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        var settings = new AccountSettings { Authority = new Uri($"http://localhost:{port}/"), ClientId = "launcher-client", CallbackPorts = [FakeSignInService.FreePort()] };
        string? nonce = null;
        var account = new AccountService(settings, new MemoryCredentialStore(), Http, address =>
        {
            var query = System.Web.HttpUtility.ParseQueryString(address.Query);
            nonce = query["nonce"];
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();
                await browser.GetAsync($"{query["redirect_uri"]}?code=c&state={Uri.EscapeDataString(query["state"]!)}");
            });
        });
        var serving = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            var claims = new Dictionary<string, object?>
            {
                ["iss"] = settings.Authority.ToString(), ["aud"] = "launcher-client", ["sub"] = "auth0|x", ["nonce"] = nonce,
                ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
            };
            claims[claim] = value;
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { access_token = "a", refresh_token = "r", id_token = FakeSignInService.IdToken(claims), expires_in = 60 }));
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.Close();
        });

        var error = await Assert.ThrowsAsync<SignInException>(() => account.SignInAsync(signUp: false));
        await serving;
        Assert.Contains("not meant for this launcher", error.Message);
        Assert.Null(account.Account);
    }

    [Fact]
    public async Task A_launcher_without_a_client_id_has_no_accounts()
    {
        var account = new AccountService(new AccountSettings { Authority = new Uri(AccountSettings.DefaultAuthority), ClientId = "" },
            new MemoryCredentialStore { Secret = "{}" }, Http, _ => Assert.Fail("no browser"));
        Assert.False(account.IsConfigured);
        Assert.Null(await account.RestoreAsync());
        await Assert.ThrowsAsync<SignInException>(() => account.SignInAsync(signUp: false));
    }

    [Fact]
    public void Windows_keeps_gives_and_removes_the_sign_in()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var store = new WindowsCredentialStore("Norse Games Launcher test " + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(store.Load());
            store.Save("""{"refreshToken":"första","name":"Rutger Jönåker"}""");
            store.Save("""{"refreshToken":"andra","name":"Rutger Jönåker"}""");
            Assert.Equal("""{"refreshToken":"andra","name":"Rutger Jönåker"}""", store.Load());
        }
        finally
        {
            store.Delete();
        }
        Assert.Null(store.Load());
        store.Delete();
    }

    [Fact]
    public void The_keyring_tools_never_get_the_secret_on_their_command_line()
    {
        const string secret = """{"refreshToken":"s3cret","name":"Elsa"}""";
        foreach (ISecretCommand command in new ISecretCommand[] { new MacKeychain("Norse Games Launcher"), new LinuxSecretService("Norse Games Launcher") })
        {
            var (arguments, input) = command.Save(secret);
            Assert.DoesNotContain(arguments, argument => argument.Contains("s3cret"));
            Assert.NotNull(input);
        }
        var mac = new MacKeychain("Norse Games Launcher");
        Assert.Equal(secret, mac.Read(secret + "\n"));
        Assert.Equal(secret, mac.Read(Convert.ToHexString(Encoding.UTF8.GetBytes(secret)) + "\n"));
        Assert.Null(mac.Read(""));
        Assert.Equal(secret, new LinuxSecretService("x").Read(secret));
    }
}
