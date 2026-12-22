using System.Net;
using System.Text;
using System.Text.Json;
using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;
using MealPlanner.Shared.Services;
using Xunit;

namespace MealPlanner.Tests;

public class ChatsTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, null)]
    [InlineData("  \n ", null)]
    [InlineData("  Looks good!\nRecipe? ", "Looks good!\nRecipe?")]
    public void Text_is_trimmed(string? text, string? clean) => Assert.Equal(clean, Chats.Clean(text));

    [Fact]
    public void Long_text_is_cut_but_never_inside_an_emoji()
    {
        Assert.Equal(Chats.MaxLength, Chats.Clean(new string('a', 5000))!.Length);
        Assert.Equal(Chats.MaxLength - 1, Chats.Clean(new string('a', Chats.MaxLength - 1) + "😋")!.Length);
    }

    [Fact]
    public void An_answer_stands_below_its_question_even_when_the_clocks_differ()
    {
        var question = Chats.New("Recipe?", null, Now.AddMinutes(4), null);
        var answer = Chats.New("Sure", null, Now, question);
        Assert.True(string.CompareOrdinal(answer.Id, question.Id) > 0);
        Assert.Equal(["Recipe?", "Sure"], Chats.With([answer], [question]).Select(m => m.Text));
        Assert.Equal(Now.AddMinutes(9), Chats.New("Later", null, Now.AddMinutes(9), question).SentAtUtc);
    }

    [Fact]
    public void Stored_messages_are_read_in_order_and_empty_ones_dropped()
    {
        var stored = new Dictionary<string, ChatMessage> { ["20261222100000000-bbbb"] = new() { Text = "two" }, ["20261222090000000-aaaa"] = new() { Text = " one " }, ["20261222110000000-cccc"] = new() { Text = " " } };
        var read = Chats.Read(stored);
        Assert.Equal([("20261222090000000-aaaa", "one"), ("20261222100000000-bbbb", "two")], read.Select(m => (m.Id, m.Text)));
        Assert.Empty(Chats.Read(null));
    }

    [Fact]
    public void A_message_on_its_way_shows_once()
    {
        var sending = Chats.New("Hi", null, Now, null);
        Assert.Single(Chats.With([], [sending]));
        Assert.Single(Chats.With([sending], [sending]));
    }

    [Fact]
    public void New_are_only_messages_of_friends_that_were_not_on_screen()
    {
        ChatThread T(string id, bool mine = false, string? read = null) => new() { Last = new() { Id = id, Text = "x", Mine = mine, SentAtUtc = Now.AddMinutes(id.Length) }, ReadId = read };
        var inbox = new Dictionary<string, ChatThread> { ["lena"] = T("1"), ["omar"] = T("22"), ["read"] = T("3", read: "3"), ["mine"] = T("4", mine: true), ["stranger"] = T("5"), ["empty"] = new() };
        Assert.Equal(["omar", "lena"], Chats.Unread(inbox, ["Lena", "omar", "read", "mine", "empty"]).Select(c => c.Friend));
        Assert.Empty(Chats.Unread(null, ["lena"]));
    }

    private sealed class FakeFirebase(Dictionary<string, string> responses) : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body)> Writes { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method != HttpMethod.Get) Writes.Add((request.Method.Method, path, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responses.GetValueOrDefault(path, "null"), Encoding.UTF8, "application/json"), Headers = { ETag = new("\"e\"") } };
        }
    }

    private static FirebaseRest Rest(FakeFirebase fake) => new(new HttpClient(fake), new FirebaseOptions { DatabaseUrl = "https://db.example/" });

    [Fact]
    public async Task Sending_writes_both_sides_in_one_go_and_only_mine_says_mine()
    {
        var fake = new FakeFirebase(new());
        var message = Chats.New("Yum", new() { MealId = "okra", Date = new(2026, 12, 22) }, Now, null);
        await new ChatService(Rest(fake)).SendAsync("lena", "omar", message);
        var write = Assert.Single(fake.Writes);
        Assert.Equal(("PATCH", "/.json"), (write.Method, write.Path));
        var body = JsonDocument.Parse(write.Body).RootElement;
        Assert.Equal([$"users/lena/chats/omar/{message.Id}", "users/lena/chatInbox/omar/last", $"users/omar/chats/lena/{message.Id}", "users/omar/chatInbox/lena/last"], body.EnumerateObject().Select(p => p.Name));
        Assert.True(body.GetProperty($"users/lena/chats/omar/{message.Id}").GetProperty("mine").GetBoolean());
        var theirs = body.GetProperty($"users/omar/chats/lena/{message.Id}");
        Assert.False(theirs.TryGetProperty("mine", out _));
        Assert.Equal("okra", theirs.GetProperty("meal").GetProperty("mealId").GetString());
    }

    [Fact]
    public async Task A_new_username_takes_the_friends_side_of_every_chat_along()
    {
        var fake = new FakeFirebase(new()
        {
            ["/users/lena.json?shallow=true"] = """{"uid":true,"username":true,"friendIds":true}""",
            ["/users/lena/uid.json"] = "\"lena\"", ["/users/lena/username.json"] = "\"lena\"", ["/users/lena/friendIds.json"] = """["omar"]""",
            ["/users/lena.json"] = """{"uid":"lena","username":"lena","friendIds":["omar"],"chats":{"omar":{"1":{"text":"Hi","mine":true}}}}""",
            ["/users/omar.json?shallow=true"] = """{"uid":true,"username":true,"friendIds":true}""",
            ["/users/omar/uid.json"] = "\"omar\"", ["/users/omar/username.json"] = "\"omar\"", ["/users/omar/friendIds.json"] = """["lena"]""",
            ["/users/omar/chats/lena.json"] = """{"1":{"text":"Hi"}}""",
            ["/users/omar/chatInbox/lena.json"] = """{"last":{"id":"1","text":"Hi"},"readId":"1"}"""
        });
        Assert.Equal("lena_2", await new FirebaseUserService(Rest(fake)).RenameUserAsync("lena", "lena_2"));
        var friends = JsonDocument.Parse(fake.Writes.First(w => w.Body.Contains("users/omar/friendIds")).Body).RootElement;
        Assert.Equal("Hi", friends.GetProperty("users/omar/chats/lena_2").GetProperty("1").GetProperty("text").GetString());
        Assert.Equal("1", friends.GetProperty("users/omar/chatInbox/lena_2").GetProperty("readId").GetString());
        Assert.Equal(JsonValueKind.Null, friends.GetProperty("users/omar/chats/lena").ValueKind);
        Assert.Equal(JsonValueKind.Null, friends.GetProperty("users/omar/chatInbox/lena").ValueKind);
        Assert.Contains(fake.Writes, w => w.Body.Contains("\"users/lena_2\"") && w.Body.Contains("\"chats\""));
    }
}
