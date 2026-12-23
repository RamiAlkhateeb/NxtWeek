using System.Net;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;
using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

/// <summary>Friends, requests, invites and new usernames against a small database in memory. What the database lets whom do is tested in rules-test.</summary>
public class FriendServiceTests
{
    private readonly FakeCloud cloud = new();
    private readonly FirebaseRest db;
    private readonly FirebaseUserService users;

    public FriendServiceTests()
    {
        db = new FirebaseRest(cloud.Client(), FakeCloud.Options);
        users = new FirebaseUserService(db);
        foreach (var name in new[] { "lena", "omar", "sara" })
        {
            cloud.Set($"users/{name}/username", name);
            cloud.Set($"usernames/{name}/userKey", name);
        }
    }

    private void Befriend(string a, string b) { cloud.Set($"users/{a}/friends/{b}", true); cloud.Set($"users/{b}/friends/{a}", true); }
    private string Text(string path) => cloud.At(path)?.ToJsonString() ?? "null";

    [Fact]
    public async Task The_lists_of_older_versions_become_maps_and_still_work_as_an_inbox()
    {
        cloud.Set("users/lena/friendIds", new JsonArray("omar"));
        cloud.Set("users/lena/outgoingFriendRequestIds", new JsonArray("sara", "omar"));
        cloud.Set("users/lena/friends/mia", "code12");
        var lena = (await users.GetProfileAsync("lena"))!;
        Assert.Equal(["mia", "omar"], lena.FriendIds);
        Assert.Equal(["sara"], lena.OutgoingFriendRequestIds);
        await users.MoveOldFriendListsAsync(lena);
        Assert.Equal("null", Text("users/lena/friendIds"));
        Assert.Equal("""{"mia":true,"omar":true}""", Text("users/lena/friends"));
        Assert.Equal("""{"sara":true}""", Text("users/lena/requested"));
        var writes = cloud.Seen.Count(s => s.Method == "PATCH");
        await users.MoveOldFriendListsAsync((await users.GetProfileAsync("lena"))!);
        Assert.Equal(writes, cloud.Seen.Count(s => s.Method == "PATCH"));
        // Firebase gives a list with a hole back as an object.
        cloud.Set("users/lena/friendIds", new JsonObject { ["0"] = "omar", ["2"] = "sara" });
        Assert.Equal(["mia", "omar", "sara"], (await users.GetProfileAsync("lena"))!.FriendIds);
    }

    [Fact]
    public async Task A_page_that_reads_while_the_lists_are_moved_still_sees_the_friends()
    {
        cloud.Set("users/lena/friendIds", new JsonArray("omar"));
        var moved = false;
        cloud.Refuse = (_, _, path) =>
        {
            if (moved || path != "users/lena/username") return false;
            moved = true;
            cloud.Set("users/lena/friendIds", null);
            cloud.Set("users/lena/friends/omar", true);
            return false;
        };
        Assert.Equal(["omar"], (await users.GetProfileAsync("lena"))!.FriendIds);
    }

    [Fact]
    public async Task Asking_and_accepting_makes_friends_on_both_sides()
    {
        await users.SendFriendRequestAsync("lena", " Omar ");
        Assert.Equal("""{"omar":true}""", Text("users/lena/requested"));
        Assert.Equal("lena", (string?)cloud.At("users/omar/incomingFriendRequests/lena/senderUid"));
        Assert.Equal("friends_err_sent", (await Assert.ThrowsAsync<FriendException>(() => users.SendFriendRequestAsync("lena", "omar"))).Message);
        await users.AcceptFriendRequestAsync("omar", "lena");
        Assert.Equal(["lena"], (await users.GetProfileAsync("omar"))!.FriendIds);
        Assert.Equal(["omar"], (await users.GetProfileAsync("lena"))!.FriendIds);
        Assert.Equal("friends_err_already", (await Assert.ThrowsAsync<FriendException>(() => users.SendFriendRequestAsync("lena", "omar"))).Message);
        Assert.Equal("friends_err_gone", (await Assert.ThrowsAsync<FriendException>(() => users.AcceptFriendRequestAsync("omar", "sara"))).Message);
    }

    [Theory]
    [InlineData("lena", "friends_err_self")]
    [InlineData("nobody", "friends_err_unknown")]
    [InlineData("not a name", "friends_err_unknown")]
    public async Task A_request_that_cannot_be_says_why(string to, string expected)
    {
        var ex = await Assert.ThrowsAsync<FriendException>(() => users.SendFriendRequestAsync("lena", to));
        Assert.Equal(expected, ex.Message);
        Assert.NotEqual(expected, FriendException.Describe(new LocalizationService(null!), ex));
    }

    [Fact]
    public async Task Declining_tells_the_other_side()
    {
        await users.SendFriendRequestAsync("lena", "omar");
        await users.DeclineFriendRequestAsync("omar", "lena");
        Assert.Equal(("null", "null"), (Text("users/omar/incomingFriendRequests/lena"), Text("users/lena/requested/omar")));
    }

    [Fact]
    public async Task Of_a_friend_only_the_picture_and_sharing_are_read()
    {
        cloud.Set("users/omar/avatar", "beard");
        cloud.Set("users/omar/shareNutrition", true);
        var omar = await users.GetFriendAsync("omar");
        Assert.Equal(("omar", "beard", true), (omar.DisplayName, omar.Avatar, omar.ShareNutrition));
        Assert.Equal(["/users/omar/avatar.json", "/users/omar/shareNutrition.json"], cloud.Seen.Select(s => s.Url).Order());
        cloud.Refuse = (_, _, _) => true; // has not opened the new version yet, or is no friend any more
        Assert.Equal(("omar", null, false), await users.GetFriendAsync("omar") is var bare ? (bare.DisplayName, bare.Avatar, bare.ShareNutrition) : default);
    }

    private const string Link = "abcdefgh2345";

    [Fact]
    public async Task An_invite_makes_friends_with_its_code_and_asks_with_an_old_one()
    {
        var invites = new InviteService(db, users);
        cloud.Set("users/lena/invite", new JsonObject { ["code"] = Link, ["createdAtUtc"] = DateTime.UtcNow.AddDays(-3) });
        Assert.Equal(Link, await invites.GetCodeAsync("lena"));
        Assert.InRange((long)cloud.At("users/lena/invite/expires")!, DateTimeOffset.UtcNow.AddDays(26).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.AddDays(28).ToUnixTimeMilliseconds());
        Assert.Equal(InviteState.Ready, (await invites.OpenAsync("omar", "lena", Link)).State);
        Assert.Equal(InviteState.Ask, (await invites.OpenAsync("omar", "lena", "other")).State);
        Assert.Equal(InviteState.Unknown, (await invites.OpenAsync("omar", "nobody", Link)).State);
        Assert.Equal(InviteState.Asked, await invites.AcceptAsync("omar", "lena", "other"));
        Assert.Equal(InviteState.Friends, await invites.AcceptAsync("omar", "lena", Link));
        Assert.Contains("omar", (await users.GetProfileAsync("lena"))!.FriendIds);
    }

    [Fact]
    public async Task Under_the_rules_the_code_is_tried_and_an_old_one_becomes_a_request()
    {
        var invites = new InviteService(db, users);
        string? accepted = Link;
        cloud.Refuse = (_, method, path) => method switch
        {
            "GET" => path == "users/lena/invite",
            "PATCH" => cloud.Seen.Last().Body is var b && b.Contains("users/lena/friends/omar") && !b.Contains($"\"users/lena/friends/omar\":\"{accepted}\""),
            _ => false
        };
        Assert.Equal(InviteState.Ready, (await invites.OpenAsync("omar", "lena", "old")).State);
        Assert.Equal(InviteState.Asked, await invites.AcceptAsync("omar", "lena", "old"));
        Assert.Equal(InviteState.Friends, await invites.AcceptAsync("omar", "lena", Link));
    }

    [Fact]
    public async Task A_new_username_takes_everything_along_in_one_write()
    {
        var session = new AccountSession(cloud.Client(), FakeCloud.Options, new FakeStorage { Items = { ["nxtweek.activeUserKey"] = "lena" } });
        await session.EnsureAsync();
        Befriend("lena", "omar");
        cloud.Set("users/lena/days/2026-12-22/water", 3);
        cloud.Set("users/omar/chats/lena/1/text", "Hi");
        cloud.Set("users/omar/chatInbox/lena/readId", "1");
        cloud.Set("users/lena/sync", new JsonObject { ["partner"] = "omar", ["listHost"] = "lena", ["since"] = "2026-12-01" });
        cloud.Set("users/omar/sync", new JsonObject { ["partner"] = "lena", ["listHost"] = "lena", ["since"] = "2026-12-01" });
        await users.SendFriendRequestAsync("lena", "sara");
        cloud.Set("usernames/old_friend/userKey", "old_friend");
        cloud.Set("users/old_friend/friendIds", new JsonArray("sara", "lena"));
        cloud.Set("users/lena/friends/old_friend", true);

        var before = cloud.Seen.Count(s => s.Method != "GET");
        Assert.Equal("lena_2", await new FirebaseUserService(db, session).RenameUserAsync("lena", " Lena_2 "));
        Assert.Equal(before + 1, cloud.Seen.Count(s => s.Method != "GET"));

        Assert.Equal("null", Text("users/lena"));
        Assert.Equal(("null", "null"), (Text("owners/lena"), Text("usernames/lena")));
        Assert.Equal(session.Uid, (string?)cloud.At("owners/lena_2"));
        Assert.Equal("lena_2", (string?)cloud.At($"authUsers/{session.Uid}"));
        Assert.Equal(("lena_2", "lena_2", 3), ((string?)cloud.At("users/lena_2/username"), (string?)cloud.At("users/lena_2/displayName"), (int)cloud.At("users/lena_2/days/2026-12-22/water")!));
        Assert.Equal("""{"lena_2":true}""", Text("users/omar/friends"));
        Assert.Equal("""{"lena_2":{"1":{"text":"Hi"}}}""", Text("users/omar/chats"));
        Assert.Equal("""{"lena_2":{"readId":"1"}}""", Text("users/omar/chatInbox"));
        Assert.Equal(("lena_2", "lena_2"), ((string?)cloud.At("users/omar/sync/partner"), (string?)cloud.At("users/omar/sync/listHost")));
        Assert.Equal(("omar", "lena_2"), ((string?)cloud.At("users/lena_2/sync/partner"), (string?)cloud.At("users/lena_2/sync/listHost")));
        Assert.Equal("lena_2", (string?)cloud.At("users/sara/incomingFriendRequests/lena_2/senderUid"));
        Assert.Equal("null", Text("users/sara/incomingFriendRequests/lena"));
        Assert.Equal("""["sara","lena_2"]""", Text("users/old_friend/friendIds"));
    }

    [Fact]
    public async Task A_name_somebody_has_cannot_be_taken_and_a_failed_change_changes_nothing()
    {
        Assert.Equal("settings_username_taken", (await Assert.ThrowsAsync<FriendException>(() => users.RenameUserAsync("lena", "omar"))).Message);
        cloud.Set("owners/unused", "somebody");
        Assert.Equal("settings_username_taken", (await Assert.ThrowsAsync<FriendException>(() => users.RenameUserAsync("lena", "unused"))).Message);
        Assert.Equal("invite_name_rule", (await Assert.ThrowsAsync<FriendException>(() => users.RenameUserAsync("lena", "a b"))).Message);
        cloud.Refuse = (_, method, _) => method == "PATCH";
        await Assert.ThrowsAsync<FriendException>(() => users.RenameUserAsync("lena", "lena_2"));
        Assert.Equal("lena", (string?)cloud.At("users/lena/username"));
        Assert.Equal("null", Text("users/lena_2"));
    }
}
