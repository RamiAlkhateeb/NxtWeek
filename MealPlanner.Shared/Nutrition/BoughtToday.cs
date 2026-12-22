using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

/// <summary>"Bought today" on Shopping: which purchases it lists and which may go. Pure and tested.</summary>
public static class BoughtToday
{
    /// <summary>Two days, so that a list shared across time zones keeps both people's today.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(2);

    /// <summary>Today's purchases by the phone's clock, the latest first.</summary>
    public static List<BoughtItem> Of(IEnumerable<BoughtItem> bought, DateOnly today) =>
        bought.Where(b => !string.IsNullOrWhiteSpace(b.Item.Name) && DateOnly.FromDateTime(b.BoughtAtUtc.ToLocalTime()) == today)
              .OrderByDescending(b => b.BoughtAtUtc).ToList();

    /// <summary>Item ids of purchases old enough to be forgotten.</summary>
    public static List<string> Old(IReadOnlyDictionary<string, BoughtItem> bought, DateTime nowUtc) =>
        bought.Where(b => nowUtc - b.Value.BoughtAtUtc > Keep).Select(b => b.Key).ToList();
}
