using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

/// <summary>A "Buy again" suggestion: a name, and the history entry behind it (null for a starter staple).</summary>
public sealed record BuyAgain(string Name, ShoppingHistoryEntry? Entry, bool Due);

/// <summary>
/// What the household buys again and again, from the items ticked as bought. Pure and tested.
/// The key is the item's name, so "Bread" typed by hand and "bread" from a meal count as one thing.
/// </summary>
public static class ShoppingHistory
{
    public const int MaxSuggestions = 10;

    /// <summary>The history key of a name ("Bread " → "txt:bread"), the same key its store is remembered under.</summary>
    public static string Key(string name) => Services.StoreRoute.Key(null, name);

    /// <summary>The entry after buying <paramref name="item"/> at <paramref name="now"/>.</summary>
    public static ShoppingHistoryEntry Record(ShoppingHistoryEntry? previous, ShoppingItem item, DateTime now) => new()
    {
        Name = item.Name.Trim(),
        Count = (previous?.Count ?? 0) + 1,
        FirstUtc = previous is { Count: > 0 } ? previous.FirstUtc : now,
        LastUtc = now,
        // A plan item's amount is the plan's, not a habit: keep the last amount typed by hand.
        Quantity = string.IsNullOrEmpty(item.IngredientKey) ? Math.Max(1, item.Quantity) : previous?.Quantity ?? 1,
        Unit = string.IsNullOrEmpty(item.IngredientKey) ? item.Unit : previous?.Unit,
        Aisle = item.Aisle ?? previous?.Aisle,
        Hidden = false
    };

    /// <summary>
    /// True when a thing bought at least twice is due again: as long since the last time as it usually is between two
    /// purchases (a little early counts).
    /// </summary>
    public static bool IsDue(ShoppingHistoryEntry e, DateTime now)
    {
        if (e.Count < 2) return false;
        var usual = (e.LastUtc - e.FirstUtc).TotalDays / (e.Count - 1);
        return usual >= 0.5 && (now - e.LastUtc).TotalDays >= usual * 0.8;
    }

    /// <summary>
    /// Suggestions to add with one tap: things that are due first, then the most often bought, then the latest;
    /// never what is already on the list or hidden. Starter staples fill the row while the history is short.
    /// With <paramref name="query"/> (what is being typed) only names that contain it, staples included.
    /// </summary>
    public static List<BuyAgain> Suggest(IReadOnlyDictionary<string, ShoppingHistoryEntry> history, IEnumerable<string> onList,
        IEnumerable<string> staples, DateTime now, string? query = null, int max = MaxSuggestions)
    {
        var taken = onList.Select(Key).ToHashSet();
        var q = query?.Trim() ?? "";
        bool Matches(string name) => q.Length == 0 || name.Contains(q, StringComparison.CurrentCultureIgnoreCase);

        var fromHistory = history.Values
            .Where(e => !string.IsNullOrWhiteSpace(e.Name) && e.Count > 0 && !e.Hidden && !taken.Contains(Key(e.Name)) && Matches(e.Name))
            .Select(e => new BuyAgain(e.Name, e, IsDue(e, now)))
            .OrderByDescending(s => s.Due)
            .ThenByDescending(s => s.Entry!.Count)
            .ThenByDescending(s => s.Entry!.LastUtc)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // Staples only while there is room, never one the user hid or already has.
        var known = history.Keys.ToHashSet();
        foreach (var e in history.Values) known.Add(Key(e.Name));
        var result = fromHistory.Take(max).ToList();
        if (q.Length > 0 || history.Values.Count(e => e.Count > 0 && !e.Hidden) < 4)
            foreach (var name in staples)
            {
                if (result.Count >= max) break;
                var k = Key(name);
                if (taken.Contains(k) || known.Contains(k) || !Matches(name) || result.Any(r => Key(r.Name) == k)) continue;
                result.Add(new BuyAgain(name, null, false));
            }
        return result;
    }
}
