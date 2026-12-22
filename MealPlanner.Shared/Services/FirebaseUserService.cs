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
        "uid", "username", "authUid", "syncEmail", "displayName", "avatar", "firstWeekAutoFilled", "shareNutrition",
        "friendIds", "favoriteMealIds", "selectedMealIds", "incomingFriendRequests", "outgoingFriendRequestIds"
    ];

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads a profile without its large or private subtrees. A shallow read only says which children
    /// exist (Firebase truncates every child, text and booleans included, to <c>true</c>), so each
    /// profile field that exists is then read on its own.
    /// </summary>
    private async Task<UserProfile?> ReadProfileAsync(string key)
    {
        var shallow = await db.GetAsync<JsonObject>($"users/{Key(key)}", "shallow=true");
        if (shallow is null) return null;
        var present = shallow.Select(child => child.Key)
            .Where(name => ProfileFields.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var fields = await Task.WhenAll(present.Select(async name =>
            (name, value: await db.GetAsync<JsonNode>($"users/{Key(key)}/{name}"))));
        var node = new JsonObject();
        foreach (var (name, value) in fields) node[name] = value?.DeepClone();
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

    public async Task<string> RenameUserAsync(string currentUid, string requestedUsername)
    {
        var username = NormalizeUsername(requestedUsername);
        var current = await GetProfileAsync(currentUid) ?? new UserProfile { Uid = currentUid, DisplayName = "ضيف" };
        if (string.Equals(currentUid, username, StringComparison.OrdinalIgnoreCase)) return username;
        // Read first: without them nothing may change, or friends would lose their side of our chats.
        var chatMoves = await ReadChatMovesAsync(current.FriendIds ?? new(), currentUid, username);

        // Reserve the requested name (optimistic concurrency via ETag).
        var reservationPath = $"usernames/{Key(username)}";
        var (reservation, etag) = await db.GetWithETagAsync<UsernameReservation>(reservationPath);
        if (reservation is not null && !string.Equals(reservation.UserKey, currentUid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("اسم المستخدم مستخدم بالفعل.");

        if (reservation is null)
        {
            if (!await db.TryPutIfMatchAsync(reservationPath, new UsernameReservation { UserKey = username, AuthUid = current.AuthUid }, etag))
                throw new InvalidOperationException("تم اختيار اسم المستخدم من مستخدم آخر. جرب اسماً آخر.");
        }

        // Read the raw node so every child subtree (weeklyPlan, shopping, ...) is
        // carried over to the new key instead of being dropped. If the read fails
        // we abort WITHOUT deleting anything — deleting on a failed read is how
        // weekly plans were previously wiped from the DB.
        var rawNode = await db.TryGetNodeAsync($"users/{Key(currentUid)}");
        if (rawNode is null)
            throw new InvalidOperationException("تعذر قراءة بياناتك الحالية، لذلك لم نغيّر اسم المستخدم ولم نحذف أي شيء. حاول مرة أخرى.");

        // Update friend references across other users (explicit path writes only),
        // then move the user's own whole node. Each change targets just one field
        // of a friend's profile so their weeklyPlan / shopping are never touched.
        // Only people linked to me can hold a reference to my key: friends and pending requests either way.
        var linked = (current.FriendIds ?? new())
            .Concat(current.OutgoingFriendRequestIds ?? new())
            .Concat(current.IncomingFriendRequests?.Keys ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var linkedProfiles = await Task.WhenAll(linked.Select(async key => (key, profile: await ReadProfileAsync(key))));
        var allProfiles = linkedProfiles.Where(x => x.profile is not null).ToDictionary(x => x.key, x => x.profile!);

        var friendPatches = chatMoves;
        foreach (var pair in allProfiles.Where(p => !string.Equals(p.Key, currentUid, StringComparison.OrdinalIgnoreCase)))
        {
            var profile = pair.Value;
            profile.FriendIds ??= new();
            if (profile.FriendIds.Any(id => string.Equals(id, currentUid, StringComparison.OrdinalIgnoreCase)))
                friendPatches[$"users/{Key(pair.Key)}/friendIds"] = profile.FriendIds
                    .Select(id => string.Equals(id, currentUid, StringComparison.OrdinalIgnoreCase) ? username : id)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            profile.OutgoingFriendRequestIds ??= new();
            if (profile.OutgoingFriendRequestIds.Any(id => string.Equals(id, currentUid, StringComparison.OrdinalIgnoreCase)))
                friendPatches[$"users/{Key(pair.Key)}/outgoingFriendRequestIds"] = profile.OutgoingFriendRequestIds
                    .Select(id => string.Equals(id, currentUid, StringComparison.OrdinalIgnoreCase) ? username : id)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            profile.IncomingFriendRequests ??= new();
            if (profile.IncomingFriendRequests.ContainsKey(currentUid))
            {
                var request = profile.IncomingFriendRequests[currentUid];
                request.SenderUid = username;
                var rebuilt = new Dictionary<string, FriendRequest>(profile.IncomingFriendRequests);
                rebuilt.Remove(currentUid);
                rebuilt[username] = request;
                friendPatches[$"users/{Key(pair.Key)}/incomingFriendRequests"] = rebuilt;
            }
        }

        if (friendPatches.Count > 0)
        {
            if (!await db.TryPatchAsync("", friendPatches))
                throw new InvalidOperationException("تعذر حفظ اسم المستخدم. حاول مرة أخرى.");
        }

        // 2) Copy the entire user node to the new key FIRST, and only delete the
        // old node after the copy succeeds. This ordering guarantees that a failure
        // at any point can never leave the user with zero data (worst case is a
        // duplicate node, which is harmless and can be cleaned up later).
        JsonObject moved = rawNode;
        moved["uid"] = username;
        moved["username"] = username;
        // The raw node already carries the account link; only overwrite it with a real value.
        if (!string.IsNullOrWhiteSpace(current.AuthUid)) moved["authUid"] = current.AuthUid;
        if (!string.IsNullOrWhiteSpace(current.SyncEmail)) moved["syncEmail"] = current.SyncEmail;
        // Display name mirrors the username (a user no longer shows as "ضيف" guest).
        moved["displayName"] = username;

        if (!await db.TryPatchAsync("", new Dictionary<string, object?> { [$"users/{Key(username)}"] = moved }))
            throw new InvalidOperationException("تعذر حفظ اسم المستخدم، ولم تُحذف بياناتك. حاول مرة أخرى.");

        // 3) Now remove the old node and update references.
        var cleanupPatch = new Dictionary<string, object?>
        {
            [$"users/{Key(currentUid)}"] = null,
            [$"usernames/{Key(username)}"] = new UsernameReservation { UserKey = username, AuthUid = current.AuthUid }
        };
        if (!string.IsNullOrWhiteSpace(current.AuthUid)) cleanupPatch[$"authUsers/{Key(current.AuthUid)}"] = username;
        if (!string.Equals(currentUid, username, StringComparison.OrdinalIgnoreCase) && !currentUid.StartsWith("guest_", StringComparison.OrdinalIgnoreCase))
            cleanupPatch[$"usernames/{Key(currentUid)}"] = null;

        if (!await db.TryPatchAsync("", cleanupPatch))
            throw new InvalidOperationException("تم حفظ اسم المستخدم، لكن تعذر إزالة النسخة القديمة. بياناتك سليمة.");

        return username;
    }

    // My chats are kept by every friend under my name (IChatService): what moves them to the new one.
    private async Task<Dictionary<string, object?>> ReadChatMovesAsync(IEnumerable<string> friends, string from, string to)
    {
        var moves = new Dictionary<string, object?>();
        var branches = friends.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(f => new[] { $"users/{f}/chats", $"users/{f}/chatInbox" });
        foreach (var (branch, chat) in await Task.WhenAll(branches.Select(async b => (b, await db.GetAsync<JsonNode>($"{b}/{Key(from)}")))))
        {
            if (chat is null) continue;
            moves[$"{branch}/{to}"] = chat;
            moves[$"{branch}/{from}"] = null;
        }
        return moves;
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
            if (reservation is null || !string.Equals(name, reservation.UserKey, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(name, excludeUid, StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith("guest_", StringComparison.OrdinalIgnoreCase)) continue;
            var profile = new UserProfile { Uid = name, Username = name, DisplayName = name };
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
        var profile = await ReadProfileAsync(normalized);
        if (profile is null) return null;
        // Only named accounts are recoverable by username.
        if (string.IsNullOrWhiteSpace(profile.Username) ||
            !string.Equals(normalized, profile.Username, StringComparison.OrdinalIgnoreCase))
            return null;
        profile.Uid = normalized;
        NormalizeCollections(profile);
        return profile;
    }

    public async Task SendFriendRequestAsync(string senderUid, string recipientUid)
    {
        senderUid = senderUid.Trim();
        recipientUid = recipientUid.Trim();
        if (string.Equals(senderUid, recipientUid, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("لا يمكنك إضافة نفسك.");

        var sender = await GetProfileAsync(senderUid) ?? throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        if (!HasUsername(sender)) throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        var recipient = await GetProfileAsync(recipientUid)
            ?? throw new InvalidOperationException("لم نعثر على مستخدم بهذا الاسم.");
        if (!HasUsername(recipient)) throw new InvalidOperationException("هذا المستخدم لم يجهز اسم مستخدم بعد.");
        if (recipient.FriendIds?.Contains(senderUid, StringComparer.OrdinalIgnoreCase) == true)
            throw new InvalidOperationException("أنتم أصدقاء بالفعل.");

        recipient.IncomingFriendRequests ??= new();
        if (recipient.IncomingFriendRequests.ContainsKey(senderUid))
            throw new InvalidOperationException("تم إرسال طلب صداقة بالفعل.");

        recipient.IncomingFriendRequests[senderUid] = new FriendRequest
        {
            SenderUid = senderUid,
            SenderDisplayName = sender.DisplayName ?? senderUid,
            SentAtUtc = DateTime.UtcNow
        };
        sender.OutgoingFriendRequestIds ??= new();
        if (!sender.OutgoingFriendRequestIds.Contains(recipientUid, StringComparer.OrdinalIgnoreCase)) sender.OutgoingFriendRequestIds.Add(recipientUid);

        var patch = new Dictionary<string, object?>
        {
            [$"users/{Key(recipientUid)}/incomingFriendRequests/{Key(senderUid)}"] = recipient.IncomingFriendRequests[senderUid],
            [$"users/{Key(senderUid)}/outgoingFriendRequestIds"] = sender.OutgoingFriendRequestIds
        };
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر إرسال طلب الصداقة. حاول مرة أخرى.");
    }

    public async Task AcceptFriendRequestAsync(string uid, string senderUid)
    {
        var profile = await GetProfileAsync(uid)
            ?? throw new InvalidOperationException("تعذر تحميل حسابك.");
        if (!HasUsername(profile)) throw new InvalidOperationException("اختر اسم مستخدم أولاً من الإعدادات.");
        profile.IncomingFriendRequests ??= new();
        if (!profile.IncomingFriendRequests.Remove(senderUid))
            throw new InvalidOperationException("لم يعد طلب الصداقة متاحاً.");

        var sender = await GetProfileAsync(senderUid)
            ?? throw new InvalidOperationException("تعذر العثور على هذا المستخدم.");
        profile.FriendIds ??= new();
        sender.FriendIds ??= new();
        if (!profile.FriendIds.Contains(senderUid, StringComparer.OrdinalIgnoreCase)) profile.FriendIds.Add(senderUid);
        if (!sender.FriendIds.Contains(uid, StringComparer.OrdinalIgnoreCase)) sender.FriendIds.Add(uid);
        sender.OutgoingFriendRequestIds?.Remove(uid);

        var patch = new Dictionary<string, object?>
        {
            [$"users/{Key(uid)}/friendIds"] = profile.FriendIds,
            [$"users/{Key(uid)}/incomingFriendRequests"] = profile.IncomingFriendRequests,
            [$"users/{Key(senderUid)}/friendIds"] = sender.FriendIds,
            [$"users/{Key(senderUid)}/outgoingFriendRequestIds"] = sender.OutgoingFriendRequestIds ?? new()
        };
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر قبول طلب الصداقة. حاول مرة أخرى.");
    }

    public async Task BecomeFriendsAsync(string uid, string friendUid)
    {
        var mineTask = GetProfileAsync(uid);
        var theirsTask = GetProfileAsync(friendUid);
        await Task.WhenAll(mineTask, theirsTask);
        if (await mineTask is not { } mine || await theirsTask is not { } theirs) throw new InvalidOperationException("One of the two accounts is missing.");

        static List<string> With(List<string>? keys, string key) =>
            (keys ?? []).Contains(key, StringComparer.OrdinalIgnoreCase) ? keys! : [.. keys ?? [], key];
        static List<string> Without(List<string>? keys, string key) =>
            (keys ?? []).Where(k => !string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList();

        await db.PatchAsync("", new Dictionary<string, object?>
        {
            [$"users/{uid}/friendIds"] = With(mine.FriendIds, friendUid),
            [$"users/{uid}/outgoingFriendRequestIds"] = Without(mine.OutgoingFriendRequestIds, friendUid),
            [$"users/{uid}/incomingFriendRequests/{friendUid}"] = null,
            [$"users/{friendUid}/friendIds"] = With(theirs.FriendIds, uid),
            [$"users/{friendUid}/outgoingFriendRequestIds"] = Without(theirs.OutgoingFriendRequestIds, uid),
            [$"users/{friendUid}/incomingFriendRequests/{uid}"] = null
        });
    }

    public async Task DeclineFriendRequestAsync(string uid, string senderUid)
    {
        var profile = await GetProfileAsync(uid)
            ?? throw new InvalidOperationException("تعذر تحميل حسابك.");
        profile.IncomingFriendRequests?.Remove(senderUid);

        var patch = new Dictionary<string, object?>
        {
            [$"users/{Key(uid)}/incomingFriendRequests"] = profile.IncomingFriendRequests ?? new Dictionary<string, FriendRequest>()
        };
        if (!await db.TryPatchAsync("", patch))
            throw new InvalidOperationException("تعذر رفض طلب الصداقة. حاول مرة أخرى.");

        var sender = await GetProfileAsync(senderUid);
        if (sender is not null && sender.OutgoingFriendRequestIds?.Remove(uid) == true)
        {
            if (!await db.TryPatchAsync("", new Dictionary<string, object?>
            {
                [$"users/{Key(senderUid)}/outgoingFriendRequestIds"] = sender.OutgoingFriendRequestIds
            }))
                throw new InvalidOperationException("تعذر رفض طلب الصداقة. حاول مرة أخرى.");
        }
    }

    private static bool HasUsername(UserProfile profile) => !string.IsNullOrWhiteSpace(profile.Username) && !profile.Uid.StartsWith("guest_", StringComparison.OrdinalIgnoreCase);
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
        profile.FriendIds ??= new();
        profile.OutgoingFriendRequestIds ??= new();
        profile.IncomingFriendRequests ??= new();
        // displayName mirrors the username for any account that has claimed one
        // (fixes legacy rows that still show "ضيف" / guest for a named user).
        if (!string.IsNullOrWhiteSpace(profile.Username) &&
            !string.Equals(profile.DisplayName, profile.Username, StringComparison.OrdinalIgnoreCase))
            profile.DisplayName = profile.Username;
    }
}
