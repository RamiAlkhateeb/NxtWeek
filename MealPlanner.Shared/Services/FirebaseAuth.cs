using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MealPlanner.Shared.Services;

/// <summary>Why signing in or protecting an account did not work.</summary>
public enum AuthProblem
{
    /// <summary>No connection, or Firebase did not answer.</summary>
    Offline,
    WrongPassword,
    EmailTaken,
    InvalidEmail,
    WeakPassword,
    TooManyTries,
    /// <summary>The key kept on this phone is no longer valid (a new password, a deleted account): sign in again.</summary>
    Expired,
    /// <summary>Sign-in is not set up in the Firebase project, or the account was switched off.</summary>
    Unavailable
}

public sealed class AuthException(AuthProblem problem, string? detail = null) : Exception(detail ?? problem.ToString())
{
    public AuthProblem Problem { get; } = problem;

    /// <summary>The problem in the user's words.</summary>
    public static string Describe(ILocalizationService loc, Exception ex) => loc[ex is AuthException a
        ? a.Problem switch
        {
            AuthProblem.Offline => "acc_err_offline",
            AuthProblem.WrongPassword => "acc_err_wrong",
            AuthProblem.EmailTaken => "acc_err_taken",
            AuthProblem.InvalidEmail => "signin_invalid_email",
            AuthProblem.WeakPassword => "acc_err_weak",
            AuthProblem.TooManyTries => "acc_err_many",
            AuthProblem.Expired => "acc_expired_body",
            _ => "acc_err_unavailable"
        }
        : "nut_save_error"];
}

/// <summary>What Firebase hands out for a person: who they are (<see cref="Uid"/>) and the keys that prove it.</summary>
public sealed record AuthKeys(string Uid, string IdToken, string RefreshToken, int ExpiresInSeconds);

/// <summary>
/// Firebase Authentication over REST (no SDK): a hidden account without a name for every phone, and the same account
/// with an e-mail and password once somebody protects it. Failures are <see cref="AuthException"/>.
/// </summary>
public sealed class FirebaseAuth(HttpClient http, FirebaseOptions options)
{
    public bool IsSetUp => !string.IsNullOrWhiteSpace(options.ApiKey);

    /// <summary>A new account without e-mail.</summary>
    public async Task<AuthKeys> CreateHiddenAsync() => Keys(await PostAsync("accounts:signUp", new { returnSecureToken = true }));

    /// <summary>Gives the account of <paramref name="idToken"/> an e-mail and password; it stays the same account.</summary>
    public async Task<AuthKeys> ProtectAsync(string idToken, string email, string password) =>
        Keys(await PostAsync("accounts:signUp", new { idToken, email, password, returnSecureToken = true }));

    public async Task<AuthKeys> SignInAsync(string email, string password) =>
        Keys(await PostAsync("accounts:signInWithPassword", new { email, password, returnSecureToken = true }));

    /// <summary>Sends the e-mail that sets a new password. An address without an account is not an error, so nobody can test who has one.</summary>
    public async Task SendPasswordResetAsync(string email, string language)
    {
        try { await PostAsync("accounts:sendOobCode", new { requestType = "PASSWORD_RESET", email }, language); }
        catch (AuthException ex) when (ex.Problem == AuthProblem.WrongPassword) { }
    }

    public Task SendConfirmationAsync(string idToken, string language) =>
        PostAsync("accounts:sendOobCode", new { requestType = "VERIFY_EMAIL", idToken }, language);

    /// <summary>Sends a link to <paramref name="newEmail"/>; opening it makes that the account's e-mail.</summary>
    public Task SendChangeEmailAsync(string idToken, string newEmail, string language) =>
        PostAsync("accounts:sendOobCode", new { requestType = "VERIFY_AND_CHANGE_EMAIL", idToken, newEmail }, language);

    public async Task<(string? Email, bool Confirmed)> LookupAsync(string idToken)
    {
        var user = (await PostAsync("accounts:lookup", new { idToken }))["users"] is JsonArray { Count: > 0 } users ? users[0] : null;
        return (Text(user, "email"), user?["emailVerified"] is JsonValue v && v.TryGetValue<bool>(out var yes) && yes);
    }

    public async Task<AuthKeys> RefreshAsync(string refreshToken)
    {
        var body = await SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{options.TokenUrl.TrimEnd('/')}/token?key={Uri.EscapeDataString(options.ApiKey)}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken })
        });
        return new(Text(body, "user_id") ?? "", Text(body, "id_token") ?? "", Text(body, "refresh_token") ?? refreshToken, Seconds(body, "expires_in"));
    }

    private Task<JsonObject> PostAsync(string method, object payload, string? language = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{options.AuthUrl.TrimEnd('/')}/{method}?key={Uri.EscapeDataString(options.ApiKey)}") { Content = JsonContent.Create(payload) };
        if (language is not null) request.Headers.TryAddWithoutValidation("X-Firebase-Locale", language); // the language of the e-mail
        return SendAsync(request);
    }

    private async Task<JsonObject> SendAsync(HttpRequestMessage request)
    {
        if (!IsSetUp) throw new AuthException(AuthProblem.Unavailable, "No API key.");
        try
        {
            using (request)
            using (var response = await http.SendAsync(request))
            {
                JsonObject? body = null;
                try { body = await response.Content.ReadFromJsonAsync<JsonObject>(); } catch (JsonException) { }
                if (response.IsSuccessStatusCode && body is not null) return body;
                var code = Text(body?["error"] as JsonObject, "message") ?? "";
                throw new AuthException((int)response.StatusCode >= 500 ? AuthProblem.Offline : ProblemOf(code), code);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new AuthException(AuthProblem.Offline, ex.Message); }
    }

    /// <summary>Firebase's error, for example "WEAK_PASSWORD : Password should be at least 6 characters".</summary>
    public static AuthProblem ProblemOf(string code) => code.Split(' ', ':')[0] switch
    {
        "INVALID_LOGIN_CREDENTIALS" or "EMAIL_NOT_FOUND" or "INVALID_PASSWORD" => AuthProblem.WrongPassword,
        "EMAIL_EXISTS" => AuthProblem.EmailTaken,
        "INVALID_EMAIL" or "MISSING_EMAIL" or "INVALID_NEW_EMAIL" or "MISSING_NEW_EMAIL" => AuthProblem.InvalidEmail,
        "WEAK_PASSWORD" or "MISSING_PASSWORD" or "PASSWORD_DOES_NOT_MEET_REQUIREMENTS" => AuthProblem.WeakPassword,
        "TOO_MANY_ATTEMPTS_TRY_LATER" or "RESET_PASSWORD_EXCEED_LIMIT" or "QUOTA_EXCEEDED" => AuthProblem.TooManyTries,
        "TOKEN_EXPIRED" or "INVALID_REFRESH_TOKEN" or "USER_NOT_FOUND" or "INVALID_ID_TOKEN" or "USER_DISABLED" or "CREDENTIAL_TOO_OLD_LOGIN_AGAIN" => AuthProblem.Expired,
        _ => AuthProblem.Unavailable
    };

    private static AuthKeys Keys(JsonObject body) =>
        new(Text(body, "localId") ?? "", Text(body, "idToken") ?? "", Text(body, "refreshToken") ?? "", Seconds(body, "expiresIn"));

    private static string? Text(JsonNode? node, string name) => node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
    private static int Seconds(JsonObject body, string name) => int.TryParse(Text(body, name), out var s) ? s : 3600;
}
