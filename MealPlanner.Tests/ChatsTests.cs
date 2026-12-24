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

    [Fact]
    public async Task Messages_lists_every_chat_with_a_friend_by_its_last_message_whoever_wrote_it()
    {
        var cloud = new FakeCloud();
        var chat = new ChatService(new FirebaseRest(cloud.Client(), FakeCloud.Options));
        await chat.SendAsync("omar", "lena", Chats.New("Recipe?", null, Now, null));
        await chat.SendAsync("sara", "lena", Chats.New("Hello", null, Now.AddHours(1), null));
        await chat.SendAsync("stranger", "lena", Chats.New("Psst", null, Now.AddHours(3), null));
        await chat.SendAsync("lena", "omar", Chats.New("Tomorrow", null, Now.AddHours(2), null));
        await chat.SendAsync("lena", "nour", Chats.New("Are you there?", null, Now.AddHours(-1), null));
        string[] friends = ["Omar", "sara", "nour", "adam"];

        var lines = await chat.GetLinesAsync("lena", friends);
        Assert.Equal([("omar", "Tomorrow", true), ("sara", "Hello", false), ("nour", "Are you there?", true)], lines.Select(l => (l.Friend, l.Last.Text, l.Last.Mine)));
        Assert.Equal([true, true, false], lines.Select(l => l.IsNew)); // Omar's question was never on screen
        // only chats that end with a message of mine need a read of their own
        Assert.DoesNotContain(cloud.Seen, s => s.Method == "GET" && s.Url.Contains("/chats/sara"));

        // Offline without that chat on the phone: the friend's last message stands in.
        cloud.Trouble = path => path.StartsWith("users/lena/chats/");
        Assert.Equal(["sara", "omar"], (await chat.GetLinesAsync("lena", friends)).Select(l => l.Friend));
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
        Assert.Equal([$"users/lena/chats/omar/{message.Id}", "users/lena/chatInbox/omar/sentId", $"users/omar/chats/lena/{message.Id}", "users/omar/chatInbox/lena/last"], body.EnumerateObject().Select(p => p.Name));
        Assert.True(body.GetProperty($"users/lena/chats/omar/{message.Id}").GetProperty("mine").GetBoolean());
        var theirs = body.GetProperty($"users/omar/chats/lena/{message.Id}");
        Assert.False(theirs.TryGetProperty("mine", out _));
        Assert.Equal("okra", theirs.GetProperty("meal").GetProperty("mealId").GetString());
    }

    [Fact]
    public async Task A_message_that_waited_does_not_hide_what_the_friend_wrote_meanwhile()
    {
        var cloud = new FakeCloud();
        var chat = new ChatService(new FirebaseRest(cloud.Client(), FakeCloud.Options));
        var mine = Chats.New("Yum", null, Now, null);                       // written offline at ten
        var theirs = Chats.New("Come over?", null, Now.AddHours(1), null);  // arrived at eleven
        await chat.SendAsync("omar", "lena", theirs);
        await chat.SendAsync("lena", "omar", mine);                         // sent at twelve
        Assert.Equal("Come over?", Assert.Single(Chats.Unread(await chat.GetInboxAsync("lena"), ["omar"])).Last.Text);
        await chat.MarkReadAsync("lena", "omar", theirs.Id);
        Assert.Empty(Chats.Unread(await chat.GetInboxAsync("lena"), ["omar"]));
        Assert.Equal("Yum", Assert.Single(Chats.Unread(await chat.GetInboxAsync("omar"), ["lena"])).Last.Text);
    }
}
