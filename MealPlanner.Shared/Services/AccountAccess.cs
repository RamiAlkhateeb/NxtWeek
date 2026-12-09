using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>Whether this device may use an account key.</summary>
public enum AccessResult
{
    /// <summary>The device is a member of the key.</summary>
    Member,
    /// <summary>The device just became a member: a new key, or an old key while the old open rules were still live.</summary>
    Claimed,
    /// <summary>The rules refused: the key belongs to other devices. Only a recovery code opens it here.</summary>
    Denied,
    /// <summary>No connection; the app goes on with what it remembers.</summary>
    Offline,
    /// <summary>Firebase Auth is not configured or could not sign in; requests go without a token.</summary>
    NoAuth
}

public enum RecoverResult { Recovered, NotFound, WrongCode, NoAuth, Offline }

/// <summary>
/// Membership of account keys (<c>members/{key}/{uid}</c>), the device's current key (<c>authKeys/{uid}</c>) and
/// recovery codes. See docs/security.md and database.rules.json.
/// </summary>
public interface IAccountAccess
{
    /// <summary>Makes sure this device is a member of <paramref name="key"/>, claiming it when the rules allow.</summary>
    Task<AccessResult> EnsureAsync(string key);
    Task<bool> IsMemberAsync(string key);
    /// <summary>The device's Firebase uid, shown on the locked screen so the owner can add it by hand.</summary>
    Task<string?> GetDeviceIdAsync();
    /// <summary>Makes a new recovery code for the key (replacing any older one) and returns it. Shown once, never stored.</summary>
    Task<string> CreateRecoveryCodeAsync(string key);
    /// <summary>When the key's current recovery code was made, or null when it has none.</summary>
    Task<DateTime?> GetRecoveryCreatedAsync(string key);
    /// <summary>Joins this device to the account named by a username or e-mail when the code is right.</summary>
    Task<(RecoverResult Result, string? Key)> RecoverAsync(string usernameOrEmail, string code);
}

public sealed class AccountAccess(FirebaseRest db, IFirebaseTokenSource tokens) : IAccountAccess
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static string Key(string value) => FirebaseRest.Key(value);

    public async Task<string?> GetDeviceIdAsync()
    {
        try { return await tokens.GetUidAsync(); }
        catch { return null; }
    }

    public async Task<AccessResult> EnsureAsync(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return AccessResult.Denied;
        var uid = await GetDeviceIdAsync();
        if (string.IsNullOrWhiteSpace(uid)) return AccessResult.NoAuth;

        try
        {
            var entry = await db.GetAsync<JsonNode>($"members/{Key(key)}/{Key(uid)}");
            if (entry is not null)
            {
                // A device that joined with a recovery code wrote the hash; it becomes a plain member entry now.
                if (entry.GetValueKind() == JsonValueKind.String) await db.TryPutAsync($"members/{Key(key)}/{Key(uid)}", true);
                await db.TryPutAsync($"authKeys/{Key(uid)}", key);
                return AccessResult.Member;
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null) { return AccessResult.Offline; }
        catch (HttpRequestException) { /* refused or failed: try to claim below */ }

        // Allowed by the rules only for a brand-new guest key (or anything while the old open rules are live).
        var claimed = await db.TryPatchAsync("", new Dictionary<string, object?>
        {
            [$"members/{key}/{uid}"] = true,
            [$"authKeys/{uid}"] = key
        });
        return claimed ? AccessResult.Claimed : AccessResult.Denied;
    }

    public async Task<bool> IsMemberAsync(string key)
    {
        var uid = await GetDeviceIdAsync();
        if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(key)) return false;
        try { return await db.GetAsync<JsonNode>($"members/{Key(key)}/{Key(uid)}") is not null; }
        catch (HttpRequestException) { return false; }
    }

    public async Task<string> CreateRecoveryCodeAsync(string key)
    {
        var code = RecoveryCode.Generate();
        var hash = RecoveryCode.Hash(key, code)!;
        var now = DateTime.UtcNow;
        await db.PutAsync($"recovery/{Key(key)}", new { hash, createdAtUtc = now });
        await db.TryPutAsync($"users/{Key(key)}/recoveryCreatedAtUtc", now);
        return code;
    }

    public async Task<DateTime?> GetRecoveryCreatedAsync(string key)
    {
        try { return await db.GetAsync<DateTime?>($"users/{Key(key)}/recoveryCreatedAtUtc"); }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
    }

    public async Task<(RecoverResult Result, string? Key)> RecoverAsync(string usernameOrEmail, string code)
    {
        var target = RecoveryCode.Target(usernameOrEmail);
        if (target is null) return (RecoverResult.NotFound, null);
        if (RecoveryCode.Normalize(code) is null) return (RecoverResult.WrongCode, null);
        var uid = await GetDeviceIdAsync();
        if (string.IsNullOrWhiteSpace(uid)) return (RecoverResult.NoAuth, null);

        string key;
        try
        {
            if (target.Kind == RecoveryTargetKind.Email) key = target.Value;
            else
            {
                var reservation = await db.GetAsync<UsernameReservation>($"usernames/{Key(target.Value)}");
                if (reservation is null || string.IsNullOrWhiteSpace(reservation.UserKey)) return (RecoverResult.NotFound, null);
                key = reservation.UserKey;
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null) { return (RecoverResult.Offline, null); }
        catch (HttpRequestException) { return (RecoverResult.NotFound, null); }

        var hash = RecoveryCode.Hash(key, code)!;

        // While the old open rules are live the stored hash is readable and the rules would accept any write, so the
        // code is checked here as well. Under the real rules this read is refused and the rules do the check.
        try
        {
            var stored = await db.GetAsync<JsonNode>($"recovery/{Key(key)}/hash");
            if (stored is null || stored.GetValueKind() != JsonValueKind.String || stored.GetValue<string>() != hash)
                return (RecoverResult.WrongCode, null);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null) { return (RecoverResult.Offline, null); }
        catch (HttpRequestException) { /* refused: expected under the real rules */ }

        if (!await db.TryPatchAsync("", RecoveryCode.ClaimPatch(key, uid, hash))) return (RecoverResult.WrongCode, null);
        await db.TryPutAsync($"members/{Key(key)}/{Key(uid)}", true);
        return (RecoverResult.Recovered, key);
    }
}
