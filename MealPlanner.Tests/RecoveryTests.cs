using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

public class RecoveryCodeTests
{
    [Fact]
    public void Generated_codes_are_well_formed_and_differ()
    {
        var codes = Enumerable.Range(0, 50).Select(_ => RecoveryCode.Generate()).ToList();
        Assert.All(codes, c => Assert.Matches(@"^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){4}$", c));
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.NotNull(RecoveryCode.Normalize(c)));
    }

    [Theory]
    [InlineData("7k2m-qx9d-0000-1111-abcd", "7K2MQX9D00001111ABCD")]
    [InlineData(" 7K2M QX9D 0000 1111 ABCD ", "7K2MQX9D00001111ABCD")]
    [InlineData("7K2M-QX9D-OOOO-IIII-ABCD", "7K2MQX9D00001111ABCD")] // O and I typed for 0 and 1
    [InlineData("7K2M-QX9D-0000-LLLL-ABCD", "7K2MQX9D00001111ABCD")]
    public void Normalizing_forgives_case_spacing_and_lookalikes(string typed, string expected) =>
        Assert.Equal(expected, RecoveryCode.Normalize(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("7K2M-QX9D")]                    // too short
    [InlineData("7K2M-QX9D-0000-1111-ABCD-E")]   // too long
    [InlineData("7K2M-QX9D-0000-1111-ABC!")]     // not in the alphabet
    [InlineData("7K2M-QX9D-0000-1111-ABCU")]     // U is not in Crockford's alphabet
    public void Anything_else_is_not_a_code(string? typed) => Assert.Null(RecoveryCode.Normalize(typed));

    [Fact]
    public void Hash_is_hex_sha256_of_key_and_normalized_code()
    {
        var hash = RecoveryCode.Hash("guest_abc", "7k2m-qx9d-0000-1111-abcd");
        Assert.Matches("^[0-9a-f]{64}$", hash!);
        // The same code however it was typed, and different for another account.
        Assert.Equal(hash, RecoveryCode.Hash("guest_abc", "7K2MQX9DOOOO1111ABCD"));
        Assert.NotEqual(hash, RecoveryCode.Hash("guest_abd", "7K2MQX9D00001111ABCD"));
        Assert.NotEqual(hash, RecoveryCode.Hash("guest_abc", "7K2MQX9D00001111ABCE"));
        Assert.Null(RecoveryCode.Hash("guest_abc", "nope"));
        Assert.Null(RecoveryCode.Hash("", "7K2MQX9D00001111ABCD"));
    }

    [Fact]
    public void The_hash_matches_what_the_rules_accept()
    {
        // database.rules.json: members/{key}/{uid} takes true or a 64-char lowercase hex string.
        Assert.Matches("^[0-9a-f]{64}$", RecoveryCode.Hash("sara", RecoveryCode.Generate())!);
    }

    [Fact]
    public void Claim_writes_the_member_entry_and_the_device_key_together()
    {
        var patch = RecoveryCode.ClaimPatch("sara", "uid1", "h");
        Assert.Equal(2, patch.Count);
        Assert.Equal("h", patch["members/sara/uid1"]);
        Assert.Equal("sara", patch["authKeys/uid1"]);
    }

    [Theory]
    [InlineData("Sara", RecoveryTargetKind.Username, "sara")]
    [InlineData("@sara_2", RecoveryTargetKind.Username, "sara_2")]
    [InlineData(" Rami@Example.com ", RecoveryTargetKind.Email, "rami_at_example_dot_com")]
    public void Target_is_a_username_or_an_email_key(string input, RecoveryTargetKind kind, string value)
    {
        var target = RecoveryCode.Target(input);
        Assert.Equal(new RecoveryTarget(kind, value), target);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("sara!")]
    [InlineData("@")]
    [InlineData("a@")]
    public void Target_rejects_what_cannot_be_an_account(string input) => Assert.Null(RecoveryCode.Target(input));
}

public class AccountAccessTests
{
    private sealed class Tokens(string? uid) : IFirebaseTokenSource
    {
        public ValueTask<string?> GetIdTokenAsync() => ValueTask.FromResult(uid is null ? null : "token");
        public ValueTask<string?> GetUidAsync() => ValueTask.FromResult(uid);
    }

    /// <summary>A tiny database: GET answers from a dictionary, PATCH on the root applies when <c>allowPatch</c> says so.</summary>
    private sealed class FakeDb(Dictionary<string, string> data, Func<JsonObject, bool> allowPatch, HashSet<string>? refused = null) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Seen { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath.Trim('/'))[..^5].Trim('/');
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            Seen.Add((request.Method.Method, path, body));
            if (refused?.Contains(path) == true) return Answer("{\"error\":\"Permission denied\"}", HttpStatusCode.Unauthorized);
            if (request.Method == HttpMethod.Get) return Answer(data.GetValueOrDefault(path, "null"));
            if (request.Method == HttpMethod.Patch)
            {
                var update = JsonNode.Parse(body!)!.AsObject();
                if (!allowPatch(update)) return Answer("{\"error\":\"Permission denied\"}", HttpStatusCode.Unauthorized);
                foreach (var (k, v) in update) data[k] = v?.ToJsonString() ?? "null";
                return Answer(body!);
            }
            if (request.Method == HttpMethod.Put) { data[path] = body!; return Answer(body!); }
            return Answer("null");
        }

        private static HttpResponseMessage Answer(string text, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    private static (AccountAccess Access, FakeDb Db) Make(Dictionary<string, string> data, Func<JsonObject, bool> allowPatch, string? uid = "dev1", HashSet<string>? refused = null)
    {
        var fake = new FakeDb(data, allowPatch, refused);
        var rest = new FirebaseRest(new HttpClient(fake), new FirebaseOptions { DatabaseUrl = "https://db.example/" });
        return (new AccountAccess(rest, new Tokens(uid)), fake);
    }

    private const string Code = "7K2M-QX9D-0000-1111-ABCD";

    [Fact]
    public async Task A_member_stays_a_member_and_points_its_device_at_the_key()
    {
        var (access, db) = Make(new() { ["members/guest_a/dev1"] = "true" }, _ => false);
        Assert.Equal(AccessResult.Member, await access.EnsureAsync("guest_a"));
        Assert.Contains(db.Seen, s => s is { Method: "PUT", Path: "authKeys/dev1", Body: "\"guest_a\"" });
    }

    [Fact]
    public async Task A_device_that_joined_with_a_code_becomes_a_plain_member()
    {
        var (access, db) = Make(new() { ["members/sara/dev1"] = "\"" + new string('a', 64) + "\"" }, _ => false);
        Assert.Equal(AccessResult.Member, await access.EnsureAsync("sara"));
        Assert.Contains(db.Seen, s => s is { Method: "PUT", Path: "members/sara/dev1", Body: "true" });
    }

    [Fact]
    public async Task A_new_key_is_claimed_and_a_taken_one_is_refused()
    {
        var (access, _) = Make(new(), patch => patch.ContainsKey("members/guest_new/dev1"));
        Assert.Equal(AccessResult.Claimed, await access.EnsureAsync("guest_new"));
        var (locked, _) = Make(new(), _ => false);
        Assert.Equal(AccessResult.Denied, await locked.EnsureAsync("sara"));
    }

    [Fact]
    public async Task Without_firebase_auth_nothing_is_claimed()
    {
        var (access, db) = Make(new(), _ => true, uid: null);
        Assert.Equal(AccessResult.NoAuth, await access.EnsureAsync("guest_a"));
        Assert.Empty(db.Seen);
    }

    [Fact]
    public async Task Recovering_by_username_writes_the_hash_the_rules_compare()
    {
        var hash = RecoveryCode.Hash("guest_k", Code)!;
        // Real rules: the stored hash cannot be read, and the claim is accepted only with the matching hash.
        var (access, db) = Make(new() { ["usernames/sara"] = "{\"userKey\":\"guest_k\"}" },
            patch => patch["members/guest_k/dev1"]?.GetValue<string>() == hash,
            refused: ["recovery/guest_k/hash"]);
        var (result, key) = await access.RecoverAsync("Sara", Code.ToLowerInvariant());
        Assert.Equal(RecoverResult.Recovered, result);
        Assert.Equal("guest_k", key);
        Assert.Contains(db.Seen, s => s.Method == "PATCH" && s.Body!.Contains(hash) && s.Body.Contains("\"authKeys/dev1\":\"guest_k\""));
        Assert.Contains(db.Seen, s => s is { Method: "PUT", Path: "members/guest_k/dev1", Body: "true" });
    }

    [Fact]
    public async Task A_wrong_code_is_refused_by_the_rules()
    {
        var hash = RecoveryCode.Hash("guest_k", Code)!;
        var (access, _) = Make(new() { ["usernames/sara"] = "{\"userKey\":\"guest_k\"}" },
            patch => patch["members/guest_k/dev1"]?.GetValue<string>() == hash,
            refused: ["recovery/guest_k/hash"]);
        var (result, key) = await access.RecoverAsync("sara", "AAAA-AAAA-AAAA-AAAA-AAAA");
        Assert.Equal(RecoverResult.WrongCode, result);
        Assert.Null(key);
    }

    [Fact]
    public async Task While_the_database_is_still_open_the_code_is_checked_on_the_device()
    {
        // Open rules accept every write, so the app must not: the readable hash is compared first.
        var hash = RecoveryCode.Hash("guest_k", Code)!;
        var data = new Dictionary<string, string> { ["usernames/sara"] = "{\"userKey\":\"guest_k\"}", ["recovery/guest_k/hash"] = $"\"{hash}\"" };
        var (access, db) = Make(data, _ => true);
        Assert.Equal(RecoverResult.WrongCode, (await access.RecoverAsync("sara", "AAAA-AAAA-AAAA-AAAA-AAAA")).Result);
        Assert.DoesNotContain(db.Seen, s => s.Method == "PATCH");
        Assert.Equal(RecoverResult.Recovered, (await access.RecoverAsync("sara", Code)).Result);
    }

    [Fact]
    public async Task An_account_without_a_code_cannot_be_opened_by_username_alone()
    {
        // The takeover this replaces: typing someone's username used to switch this device to their data.
        var (access, db) = Make(new() { ["usernames/sara"] = "{\"userKey\":\"sara\"}" }, _ => true);
        Assert.Equal(RecoverResult.WrongCode, (await access.RecoverAsync("sara", Code)).Result);
        Assert.DoesNotContain(db.Seen, s => s.Method == "PATCH");
    }

    [Fact]
    public async Task Unknown_usernames_and_malformed_codes_stop_early()
    {
        var (access, db) = Make(new(), _ => true);
        Assert.Equal(RecoverResult.NotFound, (await access.RecoverAsync("nobody", Code)).Result);
        Assert.Equal(RecoverResult.WrongCode, (await access.RecoverAsync("sara", "123")).Result);
        Assert.Equal(RecoverResult.NotFound, (await access.RecoverAsync("!!", Code)).Result);
        Assert.DoesNotContain(db.Seen, s => s.Method == "PATCH");
    }

    [Fact]
    public async Task Recovering_by_email_uses_the_sanitized_key()
    {
        var key = EmailUtils.Sanitize("rami@example.com");
        var hash = RecoveryCode.Hash(key, Code)!;
        var (access, _) = Make(new(), patch => patch[$"members/{key}/dev1"]?.GetValue<string>() == hash, refused: [$"recovery/{key}/hash"]);
        Assert.Equal((RecoverResult.Recovered, key), await access.RecoverAsync("Rami@Example.com", Code));
    }

    [Fact]
    public async Task A_new_code_stores_only_its_hash()
    {
        var (access, db) = Make(new(), _ => true);
        var code = await access.CreateRecoveryCodeAsync("guest_k");
        var put = Assert.Single(db.Seen, s => s is { Method: "PUT", Path: "recovery/guest_k" });
        var stored = JsonNode.Parse(put.Body!)!;
        Assert.Equal(RecoveryCode.Hash("guest_k", code), stored["hash"]!.GetValue<string>());
        Assert.DoesNotContain(RecoveryCode.Normalize(code)!, string.Join("|", db.Seen.Select(s => s.Body)));
        Assert.DoesNotContain(code, string.Join("|", db.Seen.Select(s => s.Body)));
    }
}

public class FirebaseAuthHandlerTests
{
    [Fact]
    public void Adds_the_token_and_namespace_and_keeps_the_query()
    {
        var url = new Uri("https://db.example/users/a/days.json?orderBy=%22$key%22&startAt=%222026-11-23%22");
        var decorated = FirebaseAuthHandler.Decorate(url, "tok/en", "demo-ns").AbsoluteUri;
        Assert.StartsWith("https://db.example/users/a/days.json?orderBy=%22$key%22&startAt=%222026-11-23%22&", decorated);
        Assert.Contains("ns=demo-ns", decorated);
        Assert.EndsWith("auth=tok%2Fen", decorated);
    }

    [Fact]
    public void Replaces_an_old_token_and_leaves_a_bare_url_alone()
    {
        var url = new Uri("https://db.example/a.json?shallow=true&auth=old");
        Assert.Equal("https://db.example/a.json?shallow=true&auth=new", FirebaseAuthHandler.Decorate(url, "new", null).AbsoluteUri);
        Assert.Equal("https://db.example/a.json", FirebaseAuthHandler.Decorate(new Uri("https://db.example/a.json"), null, "").AbsoluteUri);
    }

    [Fact]
    public async Task Only_database_requests_get_a_token()
    {
        var seen = new List<string>();
        var inner = new Recorder(seen);
        var handler = new FirebaseAuthHandler(new FixedTokens("t"), new FirebaseOptions { DatabaseUrl = "https://db.example/" }) { InnerHandler = inner };
        using var http = new HttpClient(handler);
        await http.GetAsync("https://db.example/users/a.json");
        await http.GetAsync("https://worker.example/photo");
        Assert.Equal(["https://db.example/users/a.json?auth=t", "https://worker.example/photo"], seen);
    }

    private sealed class FixedTokens(string token) : IFirebaseTokenSource
    {
        public ValueTask<string?> GetIdTokenAsync() => ValueTask.FromResult<string?>(token);
        public ValueTask<string?> GetUidAsync() => ValueTask.FromResult<string?>("uid");
    }

    private sealed class Recorder(List<string> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            seen.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("null") });
        }
    }
}

public class FriendListsTests
{
    [Fact]
    public void Friends_join_both_lists_once()
    {
        Assert.Equal(["sara", "omar", "lina"], FriendLists.Friends(["sara", "omar"], ["Sara", "lina", ""]));
    }

    [Fact]
    public void Answered_requests_leave_the_outgoing_list()
    {
        Assert.Equal(["lina"], FriendLists.StillOutgoing(["sara", "lina", "LINA", " "], ["Sara"]));
    }
}

public class LocalizationSourceTests
{
    [Fact]
    public void No_translation_key_is_written_twice()
    {
        // A dictionary initializer silently keeps the last of two entries with the same key.
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "MealPlanner.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var source = File.ReadAllText(Path.Combine(dir!, "MealPlanner.Shared", "Services", "LocalizationService.cs"));
        var keys = Regex.Matches(source, @"^\s*\[""([a-z0-9_]+)""\] = new\(\)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.True(keys.Count > 100);
        Assert.Empty(keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Theory]
    [InlineData("recovery_title")]
    [InlineData("recovery_once")]
    [InlineData("recover_code_label")]
    [InlineData("recover_wrong_code")]
    [InlineData("recover_locked_desc")]
    [InlineData("signin_other_device")]
    public void New_recovery_strings_exist_in_all_three_languages(string key)
    {
        var line = Source().Split('\n').Single(l => l.TrimStart().StartsWith($"[\"{key}\"] = new()", StringComparison.Ordinal));
        foreach (var language in new[] { "ar", "en", "de" })
            Assert.Matches($@"\[""{language}""\] = ""[^""]+", line);
    }

    private static string Source()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "MealPlanner.slnx"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "MealPlanner.Shared", "Services", "LocalizationService.cs"));
    }
}
