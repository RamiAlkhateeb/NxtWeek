using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace MealPlanner.Shared.Services;

public enum AccountState
{
    /// <summary>Not known yet: no connection so far, or sign-in is not set up.</summary>
    Unknown,
    Ready,
    /// <summary>The account belongs to another phone. Signing in with its e-mail opens it here as well.</summary>
    Taken,
    /// <summary>A named account nobody claimed before the database was protected: only the person who runs Makdous can unlock it.</summary>
    Locked,
    /// <summary>The key on this phone is no longer valid, for example after a new password.</summary>
    Expired
}

/// <summary>
/// The account this phone uses. Every phone has a Firebase account of its own, made on the first start without asking
/// for anything; it claims the data under its key (<c>owners/{key}</c> and <c>authUsers/{uid}</c>), and from then on the
/// database rules let only that account in. "Protect your account" gives the same account an e-mail and password, and
/// signing in with them opens it on another phone.
/// <para>
/// Requests get their key from <see cref="GetTokenAsync"/> through <see cref="AuthHandler"/>. This class talks to
/// Firebase with its own <see cref="HttpClient"/>, because those requests wait for it.
/// </para>
/// </summary>
public sealed class AccountSession(HttpClient http, FirebaseOptions options, IJSRuntime js) : IAuthService
{
    public const string StorageKey = "nxtweek.session";
    private const string ActiveKey = "nxtweek.activeUserKey", GuestKey = "nxtweek.guestId", ProtectedKey = "nxtweek.protected";
    // An e-mail typed before 4.5, when nothing checked it. It still counts as signed in on that phone, and is suggested.
    private const string LegacyEmailKey = "nxtweek.currentUserEmail", LegacyRawEmailKey = "nxtweek.currentUserRawEmail";

    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    /// <summary>What the phone remembers of its account (localStorage).</summary>
    private sealed class Stored
    {
        public string Uid { get; set; } = "";
        /// <summary>The account this one has claimed; empty until it has.</summary>
        public string Key { get; set; } = "";
        public string IdToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public DateTime ExpiresAtUtc { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Email { get; set; }
        public bool Confirmed { get; set; }
        /// <summary>A new address that waits for its link to be opened.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? NewEmail { get; set; }
        /// <summary>A username that was being saved. Still there after the answer got lost: the account may have it already.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Renaming { get; set; }
    }

    private readonly FirebaseAuth auth = new(http, options);
    private readonly string root = options.DatabaseUrl.TrimEnd('/');
    private Stored? stored;
    private string key = "", legacyEmail = "";
    private AuthUser? user;
    private Task? loading, starting;
    private Task<string?>? refreshing;
    private Task<bool>? probing, following;
    private bool renaming;
    private DateTime retryAt;

    public AccountState State { get; private set; }
    /// <summary>The database turned this phone away from its own account: nothing works until somebody signs in.</summary>
    public bool MustSignIn { get; private set; }
    /// <summary>The key this account had until a new username turned out to be saved after all. The app must start again then.</summary>
    public string? MovedFrom { get; private set; }
    public string? Email => stored?.Email;
    public bool IsConfirmed => stored?.Confirmed == true;
    public string? WaitingEmail => stored?.NewEmail;
    /// <summary>The address to put into the form.</summary>
    public string SuggestedEmail => stored?.NewEmail ?? stored?.Email ?? legacyEmail;
    /// <summary>Who I am for the database rules; null without a claimed account.</summary>
    public string? Uid => State == AccountState.Ready ? stored?.Uid : null;
    public event Action? Changed;

    public async ValueTask<AuthUser?> GetCurrentUserAsync()
    {
        await LoadAsync();
        return user ??= new AuthUser { Uid = key, Email = Email ?? legacyEmail, IsGuest = Email is null && legacyEmail.Length == 0 };
    }

    // ---- What the phone remembers ----

    private Task LoadAsync() => loading ??= ReadStorageAsync();

    private async Task ReadStorageAsync()
    {
        stored = await ReadSessionAsync();
        var typed = await GetAsync(LegacyEmailKey) ?? "";
        if (stored?.Email is null && typed.Length > 0)
            legacyEmail = await GetAsync(LegacyRawEmailKey) is { Length: > 0 } raw ? raw : typed.Replace("_at_", "@").Replace("_dot_", ".");
        key = await GetAsync(ActiveKey) ?? (typed.Length > 0 ? typed : await GetAsync(GuestKey)) ?? "";
        if (key.Length == 0)
            await AloneAsync("nxtweek.key", async () =>
            {
                // Another tab may have made one while this one waited.
                key = await GetAsync(ActiveKey) ?? "";
                if (key.Length == 0) await UseKeyAsync(NewGuestKey());
            });
        if (stored?.Key == key) State = AccountState.Ready;
    }

    private async Task<Stored?> ReadSessionAsync()
    {
        try { return await GetAsync(StorageKey) is { } text && JsonSerializer.Deserialize<Stored>(text) is { RefreshToken.Length: > 0 } read ? read : null; }
        catch (JsonException) { return null; }
    }

    private static string NewGuestKey() => "guest_" + Guid.NewGuid().ToString("N");

    private async Task UseKeyAsync(string value)
    {
        key = value;
        user = null;
        await SetAsync(ActiveKey, value);
        await SetAsync(GuestKey, value);
    }

    private async Task KeepAsync(AuthKeys keys)
    {
        stored ??= new();
        stored.Uid = keys.Uid;
        stored.IdToken = keys.IdToken;
        stored.RefreshToken = keys.RefreshToken;
        // A little early, so a request never travels with a key that runs out on the way.
        stored.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, keys.ExpiresInSeconds - 300));
        await SaveAsync();
    }

    private Task SaveAsync() => SetAsync(StorageKey, JsonSerializer.Serialize(stored));

    // ---- Starting: an account for the phone, and the data it owns ----

    /// <summary>
    /// Makes sure the phone has its account and has claimed its data; only the first time does that take a moment.
    /// Never throws: without a connection it is tried again with a later request.
    /// </summary>
    public Task EnsureAsync()
    {
        if (starting is { IsCompleted: true } && State == AccountState.Unknown && auth.IsSetUp && DateTime.UtcNow >= retryAt) starting = null;
        return starting ??= StartAsync();
    }

    private AuthProblem trouble = AuthProblem.Offline; // why there was no account at the last try

    private async Task StartAsync()
    {
        await LoadAsync();
        if (!auth.IsSetUp) return;
        retryAt = DateTime.UtcNow + RetryAfter;
        try
        {
            if (State == AccountState.Unknown)
                await AloneAsync("nxtweek.account", async () =>
                {
                    // Two tabs that start together must not make two accounts: the one that waited finds the other's here.
                    stored = await ReadSessionAsync() ?? stored;
                    if (stored is null) await KeepAsync(await auth.CreateHiddenAsync());
                    if (stored!.Key == key) Become(AccountState.Ready);
                    else await ClaimAsync();
                });
            // Until the database is protected two old phones could claim the same account in the same moment.
            else if (await GetAsync(ProtectedKey) is null) _ = CheckOwnerAsync();
        }
        catch (Exception ex) when (ex is AuthException or HttpRequestException or TaskCanceledException or JsonException)
        {
            Console.WriteLine($"[Account] Not ready yet: {ex.Message}");
            trouble = (ex as AuthException)?.Problem ?? AuthProblem.Offline;
        }
    }

    private async Task ClaimAsync()
    {
        var owner = await OwnerAsync();
        if (owner is null)
        {
            var status = await DbAsync(HttpMethod.Patch, "", new Dictionary<string, string> { [$"authUsers/{stored!.Uid}"] = key, [$"owners/{key}"] = stored.Uid });
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { Become(AccountState.Locked); return; }
            if ((int)status >= 300) return;
            owner = stored.Uid;
        }
        if (owner != stored!.Uid) { Become(AccountState.Taken); return; }
        stored.Key = key;
        await SaveAsync();
        Become(AccountState.Ready);
    }

    private async Task CheckOwnerAsync()
    {
        try
        {
            if (await OwnerAsync() is not { } owner || owner == stored?.Uid) return;
            stored!.Key = "";
            await SaveAsync();
            Become(AccountState.Taken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { }
    }

    private Task<string?> OwnerAsync() => ReadAsync($"owners/{FirebaseRest.Key(key)}");

    private void Become(AccountState state)
    {
        if (State == state) return;
        State = state;
        Changed?.Invoke();
    }

    internal bool IsMine(string path) => path == $"users/{key}" || path.StartsWith($"users/{key}/", StringComparison.Ordinal);

    /// <summary>
    /// The database refused <paramref name="path"/>. True when the reason is that this phone does not own its account (or
    /// that cannot be told now): a change has to wait then, until somebody has signed in or the account was unlocked. If it
    /// was my own account, somebody has to sign in.
    /// </summary>
    internal async Task<bool> RefusedAsync(string path)
    {
        if (MustSignIn) return true;
        string? owner;
        try { owner = await OwnerAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return true; }
        if (owner is not null && owner == stored?.Uid) return false; // the account is mine: the rules mean this request
        if (!IsMine(path)) return true;
        State = owner is null ? AccountState.Locked : AccountState.Taken;
        MustSignIn = true;
        Changed?.Invoke();
        return true;
    }

    /// <summary>For a phone that was turned away before: whether its account opens again, because it was unlocked meanwhile.</summary>
    public async Task<bool> OpensAsync()
    {
        await EnsureAsync();
        if (MustSignIn || State != AccountState.Ready) return false;
        try { return await FreshAsync() is not null && await OwnerAsync() == stored?.Uid; }
        catch (Exception ex) when (ex is AuthException or HttpRequestException or TaskCanceledException or JsonException) { return false; }
    }

    // ---- The key that goes with every request ----

    Task<string?> IAuthService.GetTokenAsync() => TokenOrNullAsync();

    private async Task<string?> TokenOrNullAsync()
    {
        await EnsureAsync();
        try { return await GetTokenAsync(); }
        catch (HttpRequestException) { return null; }
    }

    /// <summary>A key that is still valid; null when this phone has none. Throws <see cref="HttpRequestException"/> without a connection.</summary>
    /// <param name="refresh">The one at hand was refused.</param>
    public async Task<string?> GetTokenAsync(bool refresh = false)
    {
        if (stored is null || State == AccountState.Expired) return null;
        if (!refresh && stored.ExpiresAtUtc > DateTime.UtcNow) return stored.IdToken;
        return await (refreshing ??= RefreshAsync());
    }

    private async Task<string?> RefreshAsync()
    {
        try
        {
            await KeepAsync(await auth.RefreshAsync(stored!.RefreshToken));
            return stored.IdToken;
        }
        catch (AuthException ex) when (ex.Problem == AuthProblem.Offline) { throw new HttpRequestException(ex.Message, ex); }
        catch (AuthException ex) when (ex.Problem == AuthProblem.Expired)
        {
            MustSignIn = true;
            Become(AccountState.Expired);
            return null;
        }
        catch (AuthException) { return null; }
        finally { refreshing = null; }
    }

    public Task<bool> IsDatabaseProtectedAsync() => probing ??= ProbeAsync();

    private async Task<bool> ProbeAsync()
    {
        await Task.Yield(); // `probing` is set before an answer that says nothing clears it again
        await EnsureAsync();
        if (await GetAsync(ProtectedKey) is null) return await AskWhetherProtectedAsync() == true;
        _ = AskWhetherProtectedAsync(); // for the next start, in case the rules were taken back
        return true;
    }

    // The list of owners is closed to everybody by the published rules, and open before. Null when it cannot be asked.
    private async Task<bool?> AskWhetherProtectedAsync()
    {
        try
        {
            // A key that ran out is refused by an open database too (a phone whose clock is behind finds out this way).
            if (await OwnersClosedAsync() is not { } closed)
            {
                await GetTokenAsync(refresh: true);
                if (await OwnersClosedAsync() is not { } now) { probing = null; return null; }
                closed = now;
            }
            if (closed) await SetAsync(ProtectedKey, "1"); else await RemoveAsync(ProtectedKey);
            return closed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { probing = null; return null; }
    }

    // Null when the answer says nothing about the rules: a key that ran out, a server in trouble.
    private async Task<bool?> OwnersClosedAsync()
    {
        using var response = await http.GetAsync(DbUrl("owners", await GetTokenAsync(), "shallow=true"));
        if (response.IsSuccessStatusCode) return false;
        return (await response.Content.ReadAsStringAsync()).Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ? true : null;
    }

    // ---- E-mail and password ----

    /// <summary>Gives this account an e-mail and password, and sends the e-mail that confirms the address.</summary>
    public async Task ProtectAsync(string email, string password, string language)
    {
        await EnsureAsync();
        if (State is AccountState.Taken or AccountState.Locked or AccountState.Expired) throw new AuthException(AuthProblem.Expired);
        if (State != AccountState.Ready || await FreshAsync() is not { } token) throw new AuthException(auth.IsSetUp ? trouble : AuthProblem.Unavailable);
        await KeepAsync(await auth.ProtectAsync(token, email, password));
        stored!.Email = email;
        stored.Confirmed = false;
        await SaveAsync();
        await DropLegacyEmailAsync();
        user = null;
        Changed?.Invoke();
        try { await auth.SendConfirmationAsync(stored.IdToken, language); }
        catch (AuthException) { /* Settings offers to send it again */ }
    }

    /// <summary>
    /// Opens the account of this e-mail on this phone. The app must start again after it (another account's data is in memory).
    /// </summary>
    /// <param name="mayLeave">Asked when that is another account than the one on this phone; false changes nothing.</param>
    /// <returns>False when <paramref name="mayLeave"/> said no.</returns>
    public async Task<bool> SignInAsync(string email, string password, Func<Task<bool>>? mayLeave = null)
    {
        await LoadAsync();
        var keys = await auth.SignInAsync(email, password);
        string? account;
        bool confirmed;
        try
        {
            account = await ReadAsync($"authUsers/{FirebaseRest.Key(keys.Uid)}", keys.IdToken);
            (_, confirmed) = await auth.LookupAsync(keys.IdToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { throw new AuthException(AuthProblem.Offline, ex.Message); }
        if (account != key)
        {
            if (mayLeave is not null && !await mayLeave()) return false;
            await ForgetDataAsync();
        }
        // An account whose data was never claimed starts empty; the next start claims the new key.
        await UseKeyAsync(string.IsNullOrEmpty(account) ? NewGuestKey() : account);
        stored = new Stored { Key = account ?? "", Email = email, Confirmed = confirmed };
        await KeepAsync(keys);
        await DropLegacyEmailAsync();
        State = string.IsNullOrEmpty(account) ? AccountState.Unknown : AccountState.Ready;
        MustSignIn = false;
        Changed?.Invoke();
        return true;
    }

    public Task SendPasswordResetAsync(string email, string language) => auth.SendPasswordResetAsync(email, language);

    public async Task SendConfirmationAsync(string language)
    {
        if (await FreshAsync() is { } token) await auth.SendConfirmationAsync(token, language);
    }

    /// <summary>Whether the address has been confirmed meanwhile. Quiet when it cannot be asked.</summary>
    public async Task CheckConfirmedAsync()
    {
        if (stored?.Email is null || (stored.Confirmed && stored.NewEmail is null)) return;
        try
        {
            if (await FreshAsync() is not { } token) return;
            var (email, confirmed) = await auth.LookupAsync(token);
            if (stored?.Email is null || (email == stored.Email && confirmed == stored.Confirmed)) return;
            stored.Confirmed = confirmed;
            if (!string.IsNullOrEmpty(email)) stored.Email = email;
            if (string.Equals(stored.Email, stored.NewEmail, StringComparison.OrdinalIgnoreCase)) stored.NewEmail = null;
            await SaveAsync();
            user = null;
            Changed?.Invoke();
        }
        catch (AuthException) { }
    }

    /// <summary>For an address typed wrongly: sends a link to the right one, which becomes the account's e-mail once it is opened.</summary>
    public async Task ChangeEmailAsync(string password, string newEmail, string language)
    {
        if (stored?.Email is not { } current) throw new AuthException(AuthProblem.Expired);
        var keys = await auth.SignInAsync(current, password); // Firebase wants a fresh proof for this
        await KeepAsync(keys);
        await auth.SendChangeEmailAsync(keys.IdToken, newEmail, language);
        stored.NewEmail = newEmail;
        await SaveAsync();
        Changed?.Invoke();
    }

    /// <summary>Takes the account off this phone; it stays as it is in the database. The app must start again after it.</summary>
    public async Task SignOutAsync()
    {
        await ForgetDataAsync();
        await DropLegacyEmailAsync();
        await RemoveAsync(StorageKey);
        await RemoveAsync(ActiveKey);
        await RemoveAsync(GuestKey);
        (stored, user, loading, starting, key) = (null, null, null, null, "");
        State = AccountState.Unknown;
        MustSignIn = false;
    }

    public async ValueTask SetActiveDataKeyAsync(string dataKey)
    {
        await LoadAsync();
        await UseKeyAsync(dataKey);
        if (stored is null || State != AccountState.Ready) return;
        stored.Key = dataKey;
        stored.Renaming = null;
        await SaveAsync();
    }

    // ---- A new username ----

    /// <summary>
    /// Saves a new username with <paramref name="save"/> and goes on under it. The phone notes what it is trying: when the
    /// answer gets lost on the way, the account may have moved already, and <c>authUsers/{uid}</c> says so, now or, without
    /// a connection, before the next request (<see cref="HasMovedAsync"/>).
    /// </summary>
    /// <returns>False when the name was not saved. Throws <see cref="HttpRequestException"/> when that is not known.</returns>
    internal async Task<bool> RenameAsync(string username, Func<Task<bool>> save)
    {
        if (stored is null || State != AccountState.Ready) return await save();
        renaming = true;
        try
        {
            stored.Renaming = username;
            await SaveAsync();
            bool saved;
            try { saved = await save(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { saved = false; }
            if (saved || await NameAsync() == username) { await SetActiveDataKeyAsync(username); return true; }
            stored.Renaming = null;
            await SaveAsync();
            return false;
        }
        finally { renaming = false; }
    }

    /// <summary>
    /// True once a username whose answer got lost turned out to be saved: what the app has in memory is about the old key,
    /// so nothing more may be read or written with it. Throws <see cref="HttpRequestException"/> while it cannot be asked.
    /// </summary>
    internal Task<bool> HasMovedAsync()
    {
        if (MovedFrom is not null) return Task.FromResult(true);
        if (renaming || stored?.Renaming is not { } username) return Task.FromResult(false);
        return following is { IsCompleted: false } ? following : following = FollowAsync(username);
    }

    private async Task<bool> FollowAsync(string username)
    {
        var from = key;
        bool moved;
        try { moved = await NameAsync() == username; }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { return false; }
        catch (TaskCanceledException ex) { throw new HttpRequestException(ex.Message, ex); } // took too long
        await SetActiveDataKeyAsync(moved ? username : from);
        if (!moved) return false;
        MovedFrom = from;
        Changed?.Invoke();
        return true;
    }

    private Task<string?> NameAsync() => ReadAsync($"authUsers/{FirebaseRest.Key(stored!.Uid)}");

    private async Task<string?> FreshAsync()
    {
        try { return await GetTokenAsync(); }
        catch (HttpRequestException ex) { throw new AuthException(AuthProblem.Offline, ex.Message); }
    }

    // ---- Small helpers ----

    private async Task DropLegacyEmailAsync()
    {
        legacyEmail = "";
        await RemoveAsync(LegacyEmailKey);
        await RemoveAsync(LegacyRawEmailKey);
    }

    // One tab at a time (nxtweek.turn). Where the browser cannot do that, the work is done all the same.
    private async Task AloneAsync(string name, Func<Task> work)
    {
        IJSObjectReference? turn = null;
        try { turn = await js.InvokeAsync<IJSObjectReference>("nxtweek.turn", name); }
        catch (JSException) { }
        try { await work(); }
        finally
        {
            try
            {
                if (turn is not null) { await turn.InvokeVoidAsync("release"); await turn.DisposeAsync(); }
            }
            catch (JSException) { }
        }
    }

    // Everything the phone keeps of an account (nxtweek.forgetAccount): the offline copy, waiting changes, the saved Home.
    private async Task ForgetDataAsync()
    {
        try { await js.InvokeVoidAsync("nxtweek.forgetAccount"); }
        catch (JSException) { }
    }

    private string DbUrl(string path, string? token, string? query = null)
    {
        var parts = new[] { query, token is null ? null : $"auth={token}" }.Where(p => p is not null).ToList();
        return $"{root}/{path}.json{(parts.Count > 0 ? "?" + string.Join('&', parts) : "")}";
    }

    private async Task<HttpStatusCode> DbAsync(HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, DbUrl(path, await GetTokenAsync()));
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<string?> ReadAsync(string path, string? token = null)
    {
        using var response = await http.GetAsync(DbUrl(path, token ?? await GetTokenAsync()));
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<string?>(await response.Content.ReadAsStringAsync());
    }

    private async Task<string?> GetAsync(string name)
    {
        try { return await js.InvokeAsync<string?>("localStorage.getItem", name) is { Length: > 0 } value ? value : null; }
        catch (JSException) { return null; }
    }

    private async Task SetAsync(string name, string value)
    {
        try { await js.InvokeVoidAsync("localStorage.setItem", name, value); }
        catch (JSException) { /* storage blocked: the account lasts until the app is closed */ }
    }

    private async Task RemoveAsync(string name)
    {
        try { await js.InvokeVoidAsync("localStorage.removeItem", name); }
        catch (JSException) { }
    }
}
