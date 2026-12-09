using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

// Each browser-local user owns a single, independent plan under users/{uid}.
//
// IMPORTANT (data safety): a user's node under users/{uid} is a single Firebase
// Realtime Database document that holds the profile fields PLUS sibling subtrees
// (weeklyPlan, shopping, favoriteMealIds, ...). Whole-document PUT writes would
// silently delete those sibling subtrees because the UserProfile model does not
// contain them. For that reason every profile mutation here uses PATCH (shallow
// merge) or a targeted path write, and username rename MOVES the whole subtree
// instead of rebuilding it, so no plan/shopping data is ever dropped.
public sealed class FirebaseUserService(FirebaseRest db) : IUserService
{
    private static string Key(string value) => FirebaseRest.Key(value);

    public async Task<UserProfile?> GetProfileAsync(string uid)
    {
        var profile = await ReadProfileAsync(uid);
        if (profile is null) return null;
        profile.Uid = uid; // node key is authoritative
        NormalizeCollections(profile);
        return profile;
    }

    // Only these children of users/{key} belong to the profile. The rest (days, weeklyPlan, shopping,
    // nutritionProfile, body…) is never downloaded with it: friends' profiles are read here too, and
    // nobody's weight or plan detail should travel to another browser as a side effect.
    private static readonly string[] ProfileFields =
    [
        "uid", "username", "authUid", "syncEmail", "displayName", "firstWeekAutoFilled", "shareNutrition",
        "friendIds", "friendKeys", "favoriteMealIds", "selectedMealIds", "incomingFriendRequests", "outgoingFriendRequestIds"
    ];

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads a profile without its large or private subtrees. A shallow read only says which children
    /// exist (Firebase truncates every child, text and booleans included, to <c>true</c>), so each
    /// profile field that exists is then read on its own.
    /// </summary>
    /// <remarks>
    /// Only the account's own devices may read <c>users/{key}</c> as a whole (database.rules.json), so for anybody
    /// else the shallow read is refused; then each field is asked for on its own and the ones the rules keep private
    /// (requests, account links) simply stay empty.
    /// </remarks>
    private async Task<UserProfile?> ReadProfileAsync(string key)
    {
        List<string> present;
        var whole = true;
        try
        {
            var shallow = await db.GetAsync<JsonObject>($"users/{Key(key)}", "shallow=true");
            if (shallow is null) return null;
            present = shallow.Select(child => child.Key)
                .Where(name => ProfileFields.Contains(name, StringComparer.OrdinalIgnoreCase))
                .ToList();
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            present = ProfileFields.ToList();
            whole = false;
        }
        var fields = await Task.WhenAll(present.Select(async name =>
        {
            try { return (name, value: await db.GetAsync<JsonNode>($"users/{Key(key)}/{name}")); }
            catch (HttpRequestException ex) when (!whole && ex.StatusCode is not null) { return (name, value: (JsonNode?)null); }
        }));
        var node = new JsonObject();
        foreach (var (name, value) in fields) if (value is not null) node[name] = value.DeepClone();
        if (!whole && node.Count == 0) return null;
        return node.Deserialize<UserProfile>(Web);
    }

    public async Task<bool> HasDataAsync(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var shallow = await db.GetAsync<JsonObject>($"users/{Key(key)}", "shallow=true");
        return shallow is { Count: > 0 };
    }

    public async Task SetShareNutritionAsync(string uid, bool share)
    {
        await db.PutAsync($"users/{Key(uid)}/shareNutrition", share);
    }

    public async Task PublishShareStatsAsync(string uid, ShareStats stats)
    {
        await db.PutAsync($"users/{Key(uid)}/shareStats", stats);
    }

    public async Task<ShareStats?> GetShareStatsAsync(string uid) =>
        await db.GetAsync<ShareStats?>($"users/{Key(uid)}/shareStats");

    // Merge-only write. Never PUTs the whole document, so sibling weeklyPlan /
    // shopping / favorite nodes already stored under the same uid survive.
    public async Task CreateProfileAsync(UserProfile profile)
    {
        profile.Uid = profile.Uid.Trim();
        if (string.IsNullOrWhiteSpace(profile.Uid))
            throw new InvalidOperationException("هوية المستخدم غير صالحة.");

        var patch = new Dictionary<string, object?>
        {
            ["uid"] = profile.Uid,
            ["firstWeekAutoFilled"] = profile.FirstWeekAutoFilled,
            ["selectedMealIds"] = profile.SelectedMealIds ?? new(),
            ["favoriteMealIds"] = profile.FavoriteMealIds ?? new(),
            ["friendIds"] = profile.FriendIds ?? new(),
            ["outgoingFriendRequestIds"] = profile.OutgoingFriendRequestIds ?? new()
        };
        // Identity fields are only ever set, never cleared here: a profile read that came back without
        // them must not be able to blank a stored username, display name or account link.
        foreach (var (field, value) in new[] { ("username", profile.Username), ("authUid", profile.AuthUid), ("syncEmail", profile.SyncEmail), ("displayName", profile.DisplayName) })
            if (!string.IsNullOrWhiteSpace(value)) patch[field] = value;
        if (profile.IncomingFriendRequests is { Count: > 0 })
            patch["incomingFriendRequests"] = profile.IncomingFriendRequests;

        if (!await db.TryPatchAsync($"users/{Key(profile.Uid)}", patch))
            throw new InvalidOperationException("تعذر حفظ الملف الشخصي. حاول مرة أخرى.");
    }

    public async Task SaveFavoriteMealsAsync(string uid, List<string> mealIds)
    {
        await db.PutAsync($"users/{Key(uid)}/favoriteMealIds", mealIds);
    }

    public async Task ToggleFavoriteMealAsync(string uid, string mealId)
    {
        var values = await db.GetAsync<List<string>>($"users/{Key(uid)}/favoriteMealIds") ?? [];
        if (!values.Remove(mealId)) values.Add(mealId);
        await SaveFavoriteMealsAsync(uid, values);
    }

    public async Task<bool> HasAnyPlanEntryAsync(string uid)
    {
        var plan = await db.GetAsync<Dictionary<string, WeeklyPlanEntry>>($"users/{Key(uid)}/weeklyPlan");
        return plan is { Count: > 0 };
    }

    public async Task<bool> IsUsernameAvailableAsync(string username, string currentUid)
    {
        var normalized = NormalizeUsername(username);
        var reservation = await db.GetAsync<UsernameReservation>($"usernames/{Key(normalized)}");
        return reservation is null || string.Equals(reservation.UserKey, currentUid, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Takes a username for the account. The data stays under its key (keys are opaque since the move to
    /// authenticated access, see docs/security.md): only the reservation at <c>usernames/{name}</c> and the profile's
    /// username change, so friends, sync and requests keep pointing at the same key. Returns the username.
    /// </summary>
    public async Task<string> RenameUserAsync(string currentUid, string requestedUsername)
    {
        var username = NormalizeUsername(requestedUsername);
        var current = await GetProfileAsync(currentUid) ?? new UserProfile { Uid = currentUid };
        if (string.Equals(current.Username, username, StringComparison.OrdinalIgnoreCase)) return username;

        // Reserve the requested name (optimistic concurrency via ETag).
        var reservationPath = $"usernames/{Key(username)}";
        var (reservation, etag) = await db.GetWithETagAsync<UsernameReservation>(reservationPath);
        if (reservation is not null && !string.Equals(reservation.UserKey, currentUid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("اسم المستخدم مستخدم بالفعل.");
        if (reservation is null
            && !await db.TryPutIfMatchAsync(reservationPath, new UsernameReservation { UserKey = currentUid, AuthUid = current.AuthUid }, etag))
            throw new InvalidOperationException("تم اختيار اسم المستخدم من مستخدم آخر. جرب اسماً آخر.");

        var patch = new Dictionary<string, object?>
        {
            [$"users/{currentUid}/username"] = username,
            [$"users/{currentUid}/displayName"] = username
        };
        // Release the old name, but only when it is really this account's.
        if (!string.IsNullOrWhiteSpace(current.Username) && !string.Equals(current.Username, username, StringComparison.OrdinalIgnoreCase))
        {
            var old = await db.GetAsync<UsernameReservation>($"usernames/{Key(current.Username)}");
            if (old is not null && string.Equals(old.UserKey, currentUid, StringComparison.OrdinalIgnoreCase))
                patch[$"usernames/{current.Username}"] = null;
        }
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر حفظ اسم المستخدم. حاول مرة أخرى.");
        return username;
    }

    public async Task<string?> GetDataKeyForAuthUidAsync(string authUid) =>
        await db.GetAsync<string>($"authUsers/{Key(authUid)}");

    public async Task LinkAuthAccountAsync(string userKey, string authUid, string email)
    {
        var profile = await GetProfileAsync(userKey) ?? throw new InvalidOperationException("تعذر العثور على اسم المستخدم المرتبط بهذا الرابط.");
        profile.AuthUid = authUid;
        profile.SyncEmail = email;
        profile.Username = userKey;
        profile.DisplayName = userKey; // mirror username instead of showing "ضيف"
        await CreateProfileAsync(profile);
        // Best effort, as before: the profile already carries the link.
        await db.TryPutAsync($"authUsers/{Key(authUid)}", userKey);
        await db.TryPutAsync($"usernames/{Key(userKey)}", new UsernameReservation { UserKey = userKey, AuthUid = authUid });
    }

    // Discovery: list registered (named) users so the app can show "other people
    // using the app" with an Add (friend request) button. A user is surfaced only
    // when they have claimed a username (profile.Username is set and the node key
    // is that username), never random guest keys or legacy email-keyed records.
    public async Task<List<UserProfile>> GetRegisteredUsersAsync(string excludeUid)
    {
        // The username reservations are the list of named accounts; reading them instead of
        // users/ means discovering people never downloads anybody's data.
        var reservations = await db.GetAsync<Dictionary<string, UsernameReservation>>("usernames") ?? new();
        var result = new List<UserProfile>();
        foreach (var (name, reservation) in reservations)
        {
            // The reservation names the account's key; a username no longer has to be the key.
            if (reservation is null || string.IsNullOrWhiteSpace(reservation.UserKey) || name.StartsWith("guest_", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(reservation.UserKey, excludeUid, StringComparison.OrdinalIgnoreCase)) continue;
            var profile = new UserProfile { Uid = reservation.UserKey, Username = name, DisplayName = name };
            NormalizeCollections(profile);
            result.Add(profile);
        }
        return result.OrderBy(p => p.Username, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Recovery for the "cleared browser storage / new device" case: given a
    // username, return the profile ONLY if a real named account exists under that
    // key (never a guest id or a stray node whose Username doesn't match the key).
    public async Task<UserProfile?> GetNamedProfileAsync(string username)
    {
        var normalized = NormalizeUsernameForLookup(username);
        if (normalized is null) return null;
        // Older accounts are keyed by their username and may have no reservation that says so.
        var key = await KeyForUsernameAsync(normalized) ?? normalized;
        var profile = await ReadProfileAsync(key);
        if (profile is null) return null;
        if (string.IsNullOrWhiteSpace(profile.Username) ||
            !string.Equals(normalized, profile.Username, StringComparison.OrdinalIgnoreCase))
            return null;
        profile.Uid = key;
        NormalizeCollections(profile);
        return profile;
    }

    /// <param name="recipientUid">The friend's key, or a username typed in (looked up in <c>usernames/</c>).</param>
    public async Task SendFriendRequestAsync(string senderUid, string recipientUid)
    {
        senderUid = senderUid.Trim();
        recipientUid = recipientUid.Trim().TrimStart('@');
        if (NormalizeUsernameForLookup(recipientUid) is { } typed && await KeyForUsernameAsync(typed) is { } found)
            recipientUid = found;
        if (string.Equals(senderUid, recipientUid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("لا يمكنك إضافة نفسك.");

        var sender = await GetProfileAsync(senderUid) ?? throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        if (!HasUsername(sender)) throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        // Only the public fields of someone who is not a friend yet can be read (database.rules.json).
        var recipient = await GetProfileAsync(recipientUid)
            ?? throw new InvalidOperationException("لم نعثر على مستخدم بهذا الاسم.");
        if (!HasUsername(recipient)) throw new InvalidOperationException("هذا المستخدم لم يجهز اسم مستخدم بعد.");
        if (sender.FriendIds?.Contains(recipientUid, StringComparer.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("أنتم أصدقاء بالفعل.");

        var requestPath = $"users/{Key(recipientUid)}/incomingFriendRequests/{Key(senderUid)}";
        if (await db.GetAsync<FriendRequest>(requestPath) is not null)
            throw new InvalidOperationException("تم إرسال طلب صداقة بالفعل.");

        var request = new FriendRequest
        {
            SenderUid = senderUid,
            SenderDisplayName = string.IsNullOrWhiteSpace(sender.DisplayName) ? sender.Username : sender.DisplayName,
            SentAtUtc = DateTime.UtcNow
        };
        sender.OutgoingFriendRequestIds ??= new();
        if (!sender.OutgoingFriendRequestIds.Contains(recipientUid, StringComparer.OrdinalIgnoreCase)) sender.OutgoingFriendRequestIds.Add(recipientUid);

        var patch = new Dictionary<string, object?>
        {
            [$"users/{recipientUid}/incomingFriendRequests/{senderUid}"] = request,
            [$"users/{senderUid}/outgoingFriendRequestIds"] = sender.OutgoingFriendRequestIds
        };
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر إرسال طلب الصداقة. حاول مرة أخرى.");
    }

    /// <summary>
    /// Accepting writes my side and adds me to the sender's <c>friendKeys</c>, which the rules allow only while their
    /// request waits with me. The sender's own <c>friendIds</c> and outgoing list catch up on their next start
    /// (<see cref="ReconcileFriendsAsync"/>): nobody writes another person's lists.
    /// </summary>
    public async Task AcceptFriendRequestAsync(string uid, string senderUid)
    {
        var profile = await GetProfileAsync(uid)
            ?? throw new InvalidOperationException("تعذر تحميل حسابك.");
        if (!HasUsername(profile)) throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        profile.IncomingFriendRequests ??= new();
        if (!profile.IncomingFriendRequests.ContainsKey(senderUid))
            throw new InvalidOperationException("لم يعد طلب الصداقة متاحاً.");

        profile.FriendIds ??= new();
        if (!profile.FriendIds.Contains(senderUid, StringComparer.OrdinalIgnoreCase)) profile.FriendIds.Add(senderUid);

        var patch = new Dictionary<string, object?>
        {
            [$"users/{uid}/friendIds"] = profile.FriendIds,
            [$"users/{uid}/friendKeys/{senderUid}"] = true,
            [$"users/{uid}/incomingFriendRequests/{senderUid}"] = null,
            [$"users/{senderUid}/friendKeys/{uid}"] = true
        };
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر قبول طلب الصداقة. حاول مرة أخرى.");
    }

    public async Task DeclineFriendRequestAsync(string uid, string senderUid)
    {
        // Only my side: the sender sees the request is gone on their next start (ReconcileFriendsAsync).
        if (!await db.TryPatchAsync("", new Dictionary<string, object?> { [$"users/{uid}/incomingFriendRequests/{senderUid}"] = null }))
            throw new InvalidOperationException("تعذر رفض طلب الصداقة. حاول مرة أخرى.");
    }

    /// <summary>
    /// Keeps my friend lists in step, on my own node only: every friend in <c>friendIds</c> is in <c>friendKeys</c>
    /// (so they may read my week; this also migrates older friendships), a friend who accepted my request (they
    /// added themselves to my <c>friendKeys</c>) joins <c>friendIds</c>, and an outgoing request that was answered
    /// leaves the outgoing list.
    /// </summary>
    public async Task ReconcileFriendsAsync(string uid)
    {
        var storedIds = await db.GetAsync<List<string>>($"users/{Key(uid)}/friendIds") ?? new();
        var storedKeys = await db.GetAsync<Dictionary<string, bool>>($"users/{Key(uid)}/friendKeys") ?? new();
        var storedOutgoing = await db.GetAsync<List<string>>($"users/{Key(uid)}/outgoingFriendRequestIds") ?? new();

        var friends = FriendLists.Friends(storedIds, storedKeys.Keys);
        var outgoing = new List<string>();
        foreach (var key in FriendLists.StillOutgoing(storedOutgoing, friends))
        {
            try
            {
                if (await db.GetAsync<FriendRequest>($"users/{Key(key)}/incomingFriendRequests/{Key(uid)}") is not null) outgoing.Add(key);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null) { outgoing.Add(key); } // offline: keep it
            catch (HttpRequestException) { /* that account refuses or is gone: the request is over */ }
        }

        var patch = new Dictionary<string, object?>();
        if (!friends.SequenceEqual(storedIds, StringComparer.OrdinalIgnoreCase)) patch[$"users/{uid}/friendIds"] = friends;
        foreach (var key in friends.Where(k => !storedKeys.ContainsKey(k))) patch[$"users/{uid}/friendKeys/{key}"] = true;
        if (!outgoing.SequenceEqual(storedOutgoing, StringComparer.OrdinalIgnoreCase)) patch[$"users/{uid}/outgoingFriendRequestIds"] = outgoing;
        if (patch.Count > 0) await db.TryPatchAsync("", patch);
    }

    /// <summary>The account key a username is reserved for, or null.</summary>
    private async Task<string?> KeyForUsernameAsync(string normalizedUsername)
    {
        try { return (await db.GetAsync<UsernameReservation>($"usernames/{Key(normalizedUsername)}"))?.UserKey is { Length: > 0 } key ? key : null; }
        catch (HttpRequestException ex) when (ex.StatusCode is not null) { return null; }
    }

    // A username no longer has to be the key, so a guest_ key with a reserved username is a named account.
    private static bool HasUsername(UserProfile profile) => !string.IsNullOrWhiteSpace(profile.Username);
    // Lenient normalization for lookups: returns null (not found) rather than
    // throwing when the input can't possibly be a valid username.
    private static string? NormalizeUsernameForLookup(string value)
    {
        var username = value.Trim().ToLowerInvariant();
        if (username.Length is < 3 or > 20 || !username.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            return null;
        return username;
    }
    private static string NormalizeUsername(string value)
    {
        var username = value.Trim().ToLowerInvariant();
        if (username.Length is < 3 or > 20 || !username.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            throw new InvalidOperationException("اسم المستخدم يجب أن يحتوي 3 إلى 20 حرفاً إنجليزياً أو رقماً أو _.");
        return username;
    }

    private static void NormalizeCollections(UserProfile profile)
    {
        profile.SelectedMealIds ??= new();
        profile.FavoriteMealIds ??= new();
        profile.FriendKeys ??= new();
        // A friend who accepted my request added themselves to friendKeys; they count as a friend at once.
        profile.FriendIds = FriendLists.Friends(profile.FriendIds ?? new(), profile.FriendKeys.Keys);
        profile.OutgoingFriendRequestIds = FriendLists.StillOutgoing(profile.OutgoingFriendRequestIds ?? new(), profile.FriendIds);
        profile.IncomingFriendRequests ??= new();
        // displayName mirrors the username for any account that has claimed one
        // (fixes legacy rows that still show "ضيف" / guest for a named user).
        if (!string.IsNullOrWhiteSpace(profile.Username) &&
            !string.Equals(profile.DisplayName, profile.Username, StringComparison.OrdinalIgnoreCase))
            profile.DisplayName = profile.Username;
    }
}
