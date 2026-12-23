using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>Something about usernames or friends that did not work, as the key of the sentence to show.</summary>
public sealed class FriendException(string messageKey) : Exception(messageKey)
{
    public static string Describe(ILocalizationService loc, Exception ex) => loc[ex is FriendException ? ex.Message : "nut_save_error"];
}

// Each user owns the node users/{key}: the profile fields PLUS sibling subtrees (days, shopping, body, ...).
//
// IMPORTANT (data safety): a whole-document PUT would silently delete those subtrees, because UserProfile does not
// contain them. Every profile change is a PATCH (shallow merge) or a targeted path write, and a new username MOVES the
// whole node in one atomic update instead of rebuilding it.
//
// IMPORTANT (database.rules.json): only the owner reads the whole node. Of other people this class reads just what the
// rules show a friend, and writes only the entry under my own name: users/{other}/friends/{me}, requested/{me} and
// incomingFriendRequests/{me}. Friends are maps for that reason; the lists used before 4.5 are moved over once.
public sealed class FirebaseUserService(FirebaseRest db, AccountSession? session = null) : IUserService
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

    // Only these children of users/{key} belong to the profile. The rest (days, shopping, nutritionProfile, body…) is
    // large or private and never downloaded with it.
    private static readonly string[] ProfileFields =
    [
        "uid", "username", "displayName", "avatar", "firstWeekAutoFilled", "shareNutrition", "friends", "requested",
        "favoriteMealIds", "selectedMealIds", "incomingFriendRequests", OldFriends, OldRequested
    ];

    private const string OldFriends = "friendIds", OldRequested = "outgoingFriendRequestIds";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads my profile without its large or private subtrees. A shallow read only says which children
    /// exist (Firebase truncates every child, text and booleans included, to <c>true</c>), so each
    /// profile field that exists is then read on its own.
    /// </summary>
    private async Task<UserProfile?> ReadProfileAsync(string key, bool again = false)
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
        var old = node.ContainsKey(OldFriends) || node.ContainsKey(OldRequested);
        // The lists went into the maps between the two reads (MoveOldFriendListsAsync): look once more, where they are now.
        if (!again && old && (node.TryGetPropertyValue(OldFriends, out var list) && list is null || node.TryGetPropertyValue(OldRequested, out list) && list is null))
            return await ReadProfileAsync(key, again: true);
        var friends = Names(node, "friends", OldFriends);
        var requested = Names(node, "requested", OldRequested).Except(friends, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in new[] { "friends", "requested", OldFriends, OldRequested }) node.Remove(name);
        var profile = node.Deserialize<UserProfile>(Web)!;
        (profile.FriendIds, profile.OutgoingFriendRequestIds, profile.HasOldFriendLists) = (friends, requested, old);
        return profile;
    }

    // The keys of a map, together with the names in the list it replaced.
    private static List<string> Names(JsonObject node, string map, string list)
    {
        var names = (node[map] as JsonObject)?.Where(e => e.Value is not null).Select(e => e.Key) ?? [];
        return names.Concat(OldNames(node[list])).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Firebase returns a list with holes as an object.
    private static IEnumerable<string> OldNames(JsonNode? list)
    {
        var values = list switch { JsonArray a => a.AsEnumerable(), JsonObject o => o.Select(e => e.Value), _ => [] };
        return values.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0);
    }

    public async Task MoveOldFriendListsAsync(UserProfile profile)
    {
        if (!profile.HasOldFriendLists) return;
        var patch = new Dictionary<string, object?> { [OldFriends] = null, [OldRequested] = null };
        foreach (var friend in profile.FriendIds) (patch[$"friends/{friend}"], patch[$"requested/{friend}"]) = (true, null);
        foreach (var asked in profile.OutgoingFriendRequestIds) patch[$"requested/{asked}"] = true;
        if (await db.TryPatchAsync($"users/{Key(profile.Uid)}", patch)) profile.HasOldFriendLists = false;
    }

    public async Task<UserProfile> GetFriendAsync(string key)
    {
        var avatar = TryReadAsync<string>($"users/{Key(key)}/avatar");
        var shares = TryReadAsync<bool?>($"users/{Key(key)}/shareNutrition");
        await Task.WhenAll(avatar, shares);
        return new UserProfile { Uid = key, Username = key, DisplayName = key, Avatar = await avatar, ShareNutrition = await shares == true };
    }

    // Null too when the rules say no: somebody who has not opened the new version yet, or who is no friend any more.
    private async Task<T?> TryReadAsync<T>(string path)
    {
        try { return await db.GetAsync<T>(path); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { return default; }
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

    // Merge-only write. Never PUTs the whole document, so the subtrees stored under the same key survive.
    public async Task CreateProfileAsync(UserProfile profile)
    {
        profile.Uid = profile.Uid.Trim();
        if (profile.Uid.Length == 0) throw new ArgumentException("A profile needs a key.", nameof(profile));

        var patch = new Dictionary<string, object?>
        {
            ["uid"] = profile.Uid,
            ["firstWeekAutoFilled"] = profile.FirstWeekAutoFilled,
            ["selectedMealIds"] = profile.SelectedMealIds ?? new(),
            ["favoriteMealIds"] = profile.FavoriteMealIds ?? new()
        };
        // Names are only ever set, never cleared here: a profile read that came back without them must not be able to
        // blank a stored username or display name.
        foreach (var (field, value) in new[] { ("username", profile.Username), ("displayName", profile.DisplayName) })
            if (!string.IsNullOrWhiteSpace(value)) patch[field] = value;

        await db.PatchAsync($"users/{Key(profile.Uid)}", patch);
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
        if (string.Equals(currentUid, username, StringComparison.OrdinalIgnoreCase)) return username;
        if (session?.State is AccountState.Taken or AccountState.Locked) throw new FriendException("acc_taken_body");
        if (!await IsUsernameAvailableAsync(username, currentUid) || await db.GetAsync<string>($"owners/{Key(username)}") is not null)
            throw new FriendException("settings_username_taken");

        // The raw node, so every subtree (days, shopping, photos, ...) is carried over. If it cannot be read, nothing changes.
        var node = await db.TryGetNodeAsync($"users/{Key(currentUid)}") ?? throw new FriendException("nut_save_error");
        var profile = await GetProfileAsync(currentUid) ?? throw new FriendException("nut_save_error");

        // Everything in one update: the database applies all of it or nothing, so no account is ever half moved.
        var patch = await MoveNameElsewhereAsync(profile, node, currentUid, username);
        node["uid"] = username;
        node["username"] = username;
        node["displayName"] = username; // the display name mirrors the username
        patch[$"users/{username}"] = node;
        patch[$"users/{currentUid}"] = null;
        patch[$"usernames/{username}"] = new UsernameReservation { UserKey = username };
        if (!currentUid.StartsWith("guest_", StringComparison.OrdinalIgnoreCase)) patch[$"usernames/{currentUid}"] = null;
        if (session?.Uid is { } me)
        {
            patch[$"authUsers/{me}"] = username;
            patch[$"owners/{username}"] = me;
            patch[$"owners/{currentUid}"] = null;
        }
        Task<bool> SaveAsync() => db.TryPatchAsync("", patch);
        if (!await (session?.RenameAsync(username, SaveAsync) ?? SaveAsync())) throw new FriendException("nut_save_error");
        return username;
    }

    // Where my name is outside my account: with other people as a friend, in requests either way, in our chat and in our
    // sync, and in the library on the meals I added (whoever added a meal may change it, see database.rules.json).
    private async Task<Dictionary<string, object?>> MoveNameElsewhereAsync(UserProfile profile, JsonObject node, string from, string to)
    {
        var moves = new Dictionary<string, object?>();
        void Move(string branch, object? value)
        {
            if (value is null) return;
            moves[$"{branch}/{to}"] = value;
            moves[$"{branch}/{from}"] = null;
        }
        async Task MoveEntryAsync(string branch) => Move(branch, await TryReadAsync<JsonNode>($"{branch}/{Key(from)}"));

        await Task.WhenAll(profile.FriendIds.SelectMany(f => new[] { $"users/{f}/friends", $"users/{f}/chats", $"users/{f}/chatInbox" })
            .Concat(profile.IncomingFriendRequests.Keys.Select(f => $"users/{f}/requested")).Select(MoveEntryAsync));
        foreach (var asked in profile.OutgoingFriendRequestIds)
            if (await TryReadAsync<FriendRequest>($"users/{asked}/incomingFriendRequests/{Key(from)}") is { } request)
            {
                (request.SenderUid, request.SenderDisplayName) = (to, to);
                Move($"users/{asked}/incomingFriendRequests", request);
            }
        // Somebody who has not opened the new version yet still has the old lists.
        async Task MoveInOldListAsync(string person, string list)
        {
            var old = OldNames(await TryReadAsync<JsonNode>($"users/{Key(person)}/{list}")).ToList();
            if (old.Contains(from, StringComparer.OrdinalIgnoreCase))
                moves[$"users/{person}/{list}"] = old.Select(n => string.Equals(n, from, StringComparison.OrdinalIgnoreCase) ? to : n).ToList();
        }
        foreach (var friend in profile.FriendIds) await MoveInOldListAsync(friend, OldFriends);
        foreach (var asking in profile.IncomingFriendRequests.Keys) await MoveInOldListAsync(asking, OldRequested);
        foreach (var (id, meal) in await db.GetAsync<Dictionary<string, AddedMeal>>("MealCatalog") ?? new())
            if (meal?.CreatedBy == from) moves[$"MealCatalog/{id}/createdBy"] = to;

        string Renamed(string name) => name == from ? to : name;
        if (node["sync"].Deserialize<SyncLink>(Web) is { Partner.Length: > 0 } link)
        {
            node["sync"]!["listHost"] = Renamed(link.ListHost);
            if (await TryReadAsync<SyncLink>($"users/{Key(link.Partner)}/sync") is { } theirs && theirs.Partner == from)
                moves[$"users/{link.Partner}/sync"] = new SyncLink { Partner = to, ListHost = Renamed(theirs.ListHost), Since = theirs.Since };
        }
        if (node["syncOutgoing"] is JsonValue sent && sent.TryGetValue<string>(out var partner)
            && await TryReadAsync<SyncRequest>($"users/{Key(partner)}/syncRequest") is { } waiting && waiting.From == from)
            moves[$"users/{partner}/syncRequest"] = new SyncRequest { From = to, FromName = to, SentAtUtc = waiting.SentAtUtc };
        if (node["syncRequest"].Deserialize<SyncRequest>(Web) is { From.Length: > 0 } incoming
            && await TryReadAsync<string>($"users/{Key(incoming.From)}/syncOutgoing") == from)
            moves[$"users/{incoming.From}/syncOutgoing"] = to;
        return moves;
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

    public async Task<bool> HasPlanAsync(string uid) =>
        await db.GetAsync<JsonObject>($"users/{Key(uid)}", "shallow=true") is { } node && new[] { "username", "days", "weeklyPlan", "shopping" }.Any(node.ContainsKey);

    public async Task<bool> ExistsAsync(string username) =>
        await db.GetAsync<UsernameReservation>($"usernames/{Key(username)}") is not null;

    public async Task SendFriendRequestAsync(string senderUid, string recipientUid)
    {
        senderUid = senderUid.Trim();
        recipientUid = recipientUid.Trim().ToLowerInvariant();
        if (string.Equals(senderUid, recipientUid, StringComparison.OrdinalIgnoreCase)) throw new FriendException("friends_err_self");
        if (await GetProfileAsync(senderUid) is not { } sender || !HasUsername(sender)) throw new FriendException("friends_err_name_first");
        if (!InviteLink.IsUsername(recipientUid) || !await ExistsAsync(recipientUid)) throw new FriendException("friends_err_unknown");
        if (sender.FriendIds.Contains(recipientUid, StringComparer.OrdinalIgnoreCase)) throw new FriendException("friends_err_already");
        if (sender.OutgoingFriendRequestIds.Contains(recipientUid, StringComparer.OrdinalIgnoreCase)) throw new FriendException("friends_err_sent");

        await db.PatchAsync("", new Dictionary<string, object?>
        {
            [$"users/{recipientUid}/incomingFriendRequests/{senderUid}"] = new FriendRequest { SenderUid = senderUid, SenderDisplayName = senderUid, SentAtUtc = DateTime.UtcNow },
            [$"users/{senderUid}/requested/{recipientUid}"] = true
        });
    }

    public async Task AcceptFriendRequestAsync(string uid, string senderUid)
    {
        if (await GetProfileAsync(uid) is not { } profile || !HasUsername(profile)) throw new FriendException("friends_err_name_first");
        if (!profile.IncomingFriendRequests.ContainsKey(senderUid)) throw new FriendException("friends_err_gone");
        if (!await BecomeFriendsAsync(uid, senderUid, null)) throw new FriendException("friends_err_accept");
    }

    public Task<bool> BecomeFriendsAsync(string uid, string friendUid, string? inviteCode) => db.TryPatchAsync("", new Dictionary<string, object?>
    {
        [$"users/{uid}/friends/{friendUid}"] = true,
        [$"users/{uid}/requested/{friendUid}"] = null,
        [$"users/{uid}/incomingFriendRequests/{friendUid}"] = null,
        // Their side takes me because they asked me, or because I have the code of their invite link.
        [$"users/{friendUid}/friends/{uid}"] = string.IsNullOrEmpty(inviteCode) ? true : inviteCode,
        [$"users/{friendUid}/requested/{uid}"] = null,
        [$"users/{friendUid}/incomingFriendRequests/{uid}"] = null
    });

    public Task DeclineFriendRequestAsync(string uid, string senderUid) => db.PatchAsync("", new Dictionary<string, object?>
    {
        [$"users/{uid}/incomingFriendRequests/{senderUid}"] = null,
        [$"users/{senderUid}/requested/{uid}"] = null
    });

    private sealed record AddedMeal(string? CreatedBy);

    private static bool HasUsername(UserProfile profile) => !string.IsNullOrWhiteSpace(profile.Username) && !profile.Uid.StartsWith("guest_", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeUsername(string value)
    {
        var username = value.Trim().ToLowerInvariant();
        return InviteLink.IsUsername(username) ? username : throw new FriendException("invite_name_rule");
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
