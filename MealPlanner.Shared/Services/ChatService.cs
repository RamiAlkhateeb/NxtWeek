using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Chats between two friends. Each has a copy of every message (users/{key}/chats/{friend}) and a short line about the
/// chat (users/{key}/chatInbox/{friend}); sending writes both sides at once. Rules are in <see cref="Chats"/>.
/// </summary>
public interface IChatService
{
    /// <summary>The last <paramref name="count"/> messages, the oldest of them first.</summary>
    Task<List<ChatMessage>> GetMessagesAsync(string uid, string friend, int count);
    /// <summary>Sends a message made with <see cref="Chats.New"/>.</summary>
    Task SendAsync(string uid, string friend, ChatMessage message);
    Task<Dictionary<string, ChatThread>> GetInboxAsync(string uid);
    /// <summary>My chats with <paramref name="friends"/>, the latest first, each with its last message.</summary>
    Task<List<ChatLine>> GetLinesAsync(string uid, IReadOnlyCollection<string> friends);
    Task MarkReadAsync(string uid, string friend, string messageId);
}

public sealed class ChatService(FirebaseRest db) : IChatService
{
    public static string InboxPath(string uid) => $"users/{FirebaseRest.Key(uid)}/chatInbox";

    public async Task<List<ChatMessage>> GetMessagesAsync(string uid, string friend, int count) =>
        Chats.Read(await db.GetAsync<Dictionary<string, ChatMessage>>($"users/{FirebaseRest.Key(uid)}/chats/{FirebaseRest.Key(friend)}",
            $"orderBy=%22$key%22&limitToLast={count}"));

    public Task SendAsync(string uid, string friend, ChatMessage message)
    {
        var theirs = Chats.ForFriend(message);
        return db.PatchAsync("", new Dictionary<string, object?>
        {
            [$"users/{uid}/chats/{friend}/{message.Id}"] = message,
            // Never my own `last`: a message that waited for a connection would hide what the friend wrote meanwhile.
            [$"users/{uid}/chatInbox/{friend}/sentId"] = message.Id,
            [$"users/{friend}/chats/{uid}/{message.Id}"] = theirs,
            [$"users/{friend}/chatInbox/{uid}/last"] = theirs
        });
    }

    public async Task<Dictionary<string, ChatThread>> GetInboxAsync(string uid) =>
        await db.GetAsync<Dictionary<string, ChatThread>>(InboxPath(uid)) ?? new();

    public async Task<List<ChatLine>> GetLinesAsync(string uid, IReadOnlyCollection<string> friends)
    {
        var inbox = await GetInboxAsync(uid);
        var mine = await Task.WhenAll(inbox.Where(t => friends.Contains(t.Key, StringComparer.OrdinalIgnoreCase) && Chats.EndsWithMine(t.Value))
            .Select(async t => (t.Key, Last: await LastAsync(uid, t.Key))));
        return Chats.Lines(inbox, mine.Where(m => m.Last is not null).ToDictionary(m => m.Key, m => m.Last!), friends);
    }

    // Offline a chat may not be on the phone; the friend's last message, which is in the inbox, then stands in.
    private async Task<ChatMessage?> LastAsync(string uid, string friend)
    {
        try { return (await GetMessagesAsync(uid, friend, 1)).LastOrDefault(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    public Task MarkReadAsync(string uid, string friend, string messageId) =>
        db.PutAsync($"{InboxPath(uid)}/{FirebaseRest.Key(friend)}/readId", messageId);
}
