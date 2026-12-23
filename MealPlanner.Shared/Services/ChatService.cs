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

    public Task MarkReadAsync(string uid, string friend, string messageId) =>
        db.PutAsync($"{InboxPath(uid)}/{FirebaseRest.Key(friend)}/readId", messageId);
}
