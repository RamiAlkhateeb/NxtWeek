using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

/// <summary>A heart a friend gave to a meal of a day. It belongs to the meal, so it stays when the meal moves within the day.</summary>
public sealed record MealHeart(DateOnly Date, string MealId, string From, DateTime SentAtUtc);

/// <summary>Hearts for meals: reading what is stored and what is new. Pure and tested.</summary>
public static class Hearts
{
    /// <summary>Older hearts are not announced, for example on a new phone.</summary>
    public static readonly TimeSpan News = TimeSpan.FromDays(7);

    /// <summary>users/{owner}/hearts: date → meal → who → when. What cannot be read is left out.</summary>
    public static List<MealHeart> Read(IReadOnlyDictionary<string, Dictionary<string, Dictionary<string, DateTime>>>? stored) =>
        (stored ?? new Dictionary<string, Dictionary<string, Dictionary<string, DateTime>>>())
        .SelectMany(day => DateOnly.TryParseExact(day.Key, "yyyy-MM-dd", out var date)
            ? day.Value.SelectMany(meal => meal.Value.Select(h => new MealHeart(date, meal.Key, h.Key, h.Value)))
            : [])
        .OrderByDescending(h => h.SentAtUtc).ToList();

    /// <summary>Who gave a meal of a day a heart, the first one first.</summary>
    public static List<string> For(IEnumerable<MealHeart> hearts, DateOnly date, string? mealId) =>
        string.IsNullOrEmpty(mealId) ? [] : hearts.Where(h => h.Date == date && h.MealId == mealId).OrderBy(h => h.SentAtUtc).Select(h => h.From).ToList();

    /// <summary>Hearts since <paramref name="seenUtc"/> (null: never looked), the latest first.</summary>
    public static List<MealHeart> New(IEnumerable<MealHeart> hearts, DateTime? seenUtc, DateTime nowUtc) =>
        hearts.Where(h => nowUtc - h.SentAtUtc < News && (seenUtc is not { } seen || h.SentAtUtc > seen)).OrderByDescending(h => h.SentAtUtc).ToList();

    /// <summary>
    /// "I want this too": the free place for a friend's meal. The same day as theirs when it is still to come, else the
    /// first day from now on; a place the meal suits before any other. Null when nothing is free.
    /// </summary>
    public static MealPlace? PlaceFor(MealCatalogItem meal, DateOnly theirDay, IEnumerable<DateOnly> dates, IReadOnlyDictionary<DateOnly, PlanDay> mine,
        MealPrefs? prefs, DateTime now)
    {
        var gaps = SurprisePicks.Gaps(dates, mine, prefs, now).OrderByDescending(g => g.Date == theirDay).ThenBy(g => g.Date).ToList();
        var suiting = gaps.Where(g => SlotPicker.Suits(meal, g.Slot)).ToList();
        return suiting.Count > 0 ? suiting[0] : gaps.Count > 0 ? gaps[0] : null;
    }

    /// <summary>The meal is already planned on one of my days from <paramref name="today"/> on.</summary>
    public static bool InMyPlan(string mealId, IReadOnlyDictionary<DateOnly, PlanDay> mine, DateOnly today) =>
        mine.Any(d => d.Key >= today && d.Value.Slots.Values.Any(e => e.MealId == mealId));
}
