using System.Globalization;
using System.Security.Cryptography;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

/// <summary>A friend's message I have not seen yet.</summary>
public sealed record UnreadChat(string Friend, ChatMessage Last);

/// <summary>One chat on the Messages page: its last message, whoever wrote it, and whether there is one I have not seen.</summary>
public sealed record ChatLine(string Friend, ChatMessage Last, bool IsNew);

/// <summary>Rules of the chat between two friends. Pure and tested; IChatService reads and writes.</summary>
public static class Chats
{
    public const int MaxLength = 1000;

    /// <summary>The text as it is sent and shown: trimmed, at most <see cref="MaxLength"/> long. Null when nothing is left.</summary>
    public static string? Clean(string? text)
    {
        var clean = text?.Trim();
        if (string.IsNullOrEmpty(clean)) return null;
        if (clean.Length <= MaxLength) return clean;
        // never half of an emoji
        return clean[..(char.IsHighSurrogate(clean[MaxLength - 1]) ? MaxLength - 1 : MaxLength)];
    }

    /// <summary>
    /// A new message of mine. It is placed after <paramref name="after"/>, the last one of the chat, even when the
    /// friend's clock runs ahead of mine: an answer never shows above its question.
    /// </summary>
    public static ChatMessage New(string text, ChatMeal? meal, DateTime nowUtc, ChatMessage? after)
    {
        var at = after is not null && after.SentAtUtc >= nowUtc ? after.SentAtUtc.AddMilliseconds(1) : nowUtc;
        return new() { Id = NewId(at), Text = text, SentAtUtc = at, Mine = true, Meal = meal };
    }

    public static string NewId(DateTime utc) =>
        utc.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "-" + RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 4);

    /// <summary>The friend's copy of a message of mine.</summary>
    public static ChatMessage ForFriend(ChatMessage message) =>
        new() { Id = message.Id, Text = message.Text, SentAtUtc = message.SentAtUtc, Meal = message.Meal };

    /// <summary>Stored messages in reading order. Empty ones are left out.</summary>
    public static List<ChatMessage> Read(IReadOnlyDictionary<string, ChatMessage>? stored)
    {
        var list = new List<ChatMessage>();
        foreach (var (id, message) in stored ?? new Dictionary<string, ChatMessage>())
        {
            if (Clean(message.Text) is not { } text) continue;
            message.Id = id;
            message.Text = text;
            list.Add(message);
        }
        return list.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>What was read, with the messages of mine that are still on their way.</summary>
    public static List<ChatMessage> With(IEnumerable<ChatMessage> read, IEnumerable<ChatMessage> sending) =>
        read.Concat(sending).DistinctBy(m => m.Id).OrderBy(m => m.Id, StringComparer.Ordinal).ToList();

    public static bool IsUnread(ChatThread? thread) => thread?.Last is { Mine: false } last && last.Id != thread.ReadId && Clean(last.Text) is not null;

    /// <summary>Chats with something new, the latest first. Only people in <paramref name="friends"/> count.</summary>
    public static List<UnreadChat> Unread(IReadOnlyDictionary<string, ChatThread>? inbox, IEnumerable<string> friends)
    {
        var known = friends.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (inbox ?? new Dictionary<string, ChatThread>()).Where(t => known.Contains(t.Key) && IsUnread(t.Value))
            .Select(t => new UnreadChat(t.Key, t.Value.Last!)).OrderByDescending(c => c.Last.SentAtUtc).ToList();
    }

    /// <summary>True when the last word is mine: the inbox only has the friend's last message.</summary>
    public static bool EndsWithMine(ChatThread thread) => thread.SentId is { } sent && string.CompareOrdinal(sent, thread.Last?.Id) > 0;

    /// <summary>
    /// Chats that have a message, the latest first. Only people in <paramref name="friends"/> count. <paramref name="mine"/>
    /// has the last message of chats that end with one of mine.
    /// </summary>
    public static List<ChatLine> Lines(IReadOnlyDictionary<string, ChatThread> inbox, IReadOnlyDictionary<string, ChatMessage> mine, IEnumerable<string> friends)
    {
        var known = friends.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return inbox.Where(t => known.Contains(t.Key))
            .Select(t => (Friend: t.Key, Last: mine.GetValueOrDefault(t.Key) ?? t.Value.Last, IsNew: IsUnread(t.Value)))
            .Where(c => Clean(c.Last?.Text) is not null)
            .Select(c => new ChatLine(c.Friend, c.Last!, c.IsNew)).OrderByDescending(c => c.Last.SentAtUtc).ToList();
    }
}
