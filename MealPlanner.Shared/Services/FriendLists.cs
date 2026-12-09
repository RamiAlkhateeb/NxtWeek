namespace MealPlanner.Shared.Services;

/// <summary>
/// Pure rules for a user's own friend lists (tested). Each person writes only their own lists; the one who accepts a
/// request adds themselves to the sender's <c>friendKeys</c>, and these rules fold that back into the sender's lists.
/// </summary>
public static class FriendLists
{
    /// <summary>Everyone in <c>friendIds</c> or <c>friendKeys</c>, in that order, once each (ignoring case).</summary>
    public static List<string> Friends(IEnumerable<string> friendIds, IEnumerable<string> friendKeys) =>
        friendIds.Concat(friendKeys).Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The outgoing requests that are not friends yet, once each.</summary>
    public static List<string> StillOutgoing(IEnumerable<string> outgoing, IEnumerable<string> friends)
    {
        var known = friends.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return outgoing.Where(k => !string.IsNullOrWhiteSpace(k) && !known.Contains(k))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
