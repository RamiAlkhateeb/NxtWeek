using System.Text.Json.Serialization;

namespace MealPlanner.Shared.Models;

/// <summary>
/// One message of a chat between two friends. Both have their own copy (users/{key}/chats/{friend}/{id}), which says only
/// whether it is theirs (<see cref="Mine"/>), never a name, so a chat survives a changed username.
/// </summary>
public sealed class ChatMessage
{
    /// <summary>The time it was sent and a few random characters (see Chats.NewId): the keys are in reading order.</summary>
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime SentAtUtc { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Mine { get; set; }
    /// <summary>The meal it is a comment on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChatMeal? Meal { get; set; }
}

/// <summary>A meal of a friend's day that a message is about.</summary>
public sealed class ChatMeal
{
    public string MealId { get; set; } = "";
    public DateOnly Date { get; set; }
}

/// <summary>What one chat looks like from outside (users/{key}/chatInbox/{friend}): enough to announce a new message.</summary>
public sealed class ChatThread
{
    /// <summary>The friend's last message. Until 4.5 a message of mine was put here as well.</summary>
    public ChatMessage? Last { get; set; }
    /// <summary>My last message. Only tells a page that is open on another phone of mine that there is something to read.</summary>
    public string? SentId { get; set; }
    /// <summary>The friend's latest message that was on my screen.</summary>
    public string? ReadId { get; set; }
}
