using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

/// <summary>One place in the plan: a meal of a day.</summary>
public readonly record struct MealPlace(DateOnly Date, MealSlot Slot);

/// <summary>A meal chosen for a place.</summary>
public readonly record struct PlacedMeal(DateOnly Date, MealSlot Slot, string MealId);

/// <summary>
/// "Fill the gaps": a random meal for each empty place, one that suits it, in the user's language (any language when none
/// suits), never twice on a day and as rarely as possible twice in a week, with favourites three times as likely.
/// Pure and tested.
/// </summary>
public static class SurprisePicks
{
    public const int FavouriteWeight = 3;

    /// <summary>The places of these days that are still empty, from now on: a meal whose time today has passed is left alone.</summary>
    public static List<MealPlace> Gaps(IEnumerable<DateOnly> dates, IReadOnlyDictionary<DateOnly, PlanDay> days, MealPrefs? prefs, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var time = TimeOnly.FromDateTime(now);
        return dates.Where(d => d >= today)
            .SelectMany(d => DayMath.EmptySlots(days.GetValueOrDefault(d), prefs).Select(slot => new MealPlace(d, slot)))
            .Where(p => p.Date > today || !TimeOnly.TryParse((prefs ?? new MealPrefs()).TimeOf(p.Slot), out var at) || at > time)
            .ToList();
    }

    /// <summary>One meal per place; a place no meal suits is left out. <paramref name="nearby"/> are the days whose meals should not come again so soon.</summary>
    public static List<PlacedMeal> Fill(IReadOnlyList<MealPlace> places, IEnumerable<MealCatalogItem> catalog, string language,
        IReadOnlySet<string> favourites, IReadOnlyDictionary<DateOnly, PlanDay> nearby, Random random)
    {
        var live = catalog.Where(m => !m.IsArchived).ToList();
        var pools = places.Select(p => p.Slot).Distinct().ToDictionary(slot => slot, slot => PoolFor(slot, live, language));
        var uses = new Dictionary<string, int>();
        var onDay = new Dictionary<DateOnly, HashSet<string>>();
        void Count(DateOnly date, string id)
        {
            uses[id] = uses.GetValueOrDefault(id) + 1;
            if (!onDay.TryGetValue(date, out var ids)) onDay[date] = ids = [];
            ids.Add(id);
        }
        foreach (var (date, day) in nearby)
            foreach (var id in day.Slots.Values.Select(e => e.MealId))
                if (!string.IsNullOrEmpty(id)) Count(date, id);

        var picks = new List<PlacedMeal>();
        foreach (var place in places)
        {
            var pool = pools[place.Slot].Where(m => !(onDay.GetValueOrDefault(place.Date)?.Contains(m.Id) ?? false)).ToList();
            if (pool.Count == 0) continue;
            var fewest = pool.Min(m => uses.GetValueOrDefault(m.Id));
            var weighted = pool.Where(m => uses.GetValueOrDefault(m.Id) == fewest)
                .SelectMany(m => Enumerable.Repeat(m, favourites.Contains(m.Id) ? FavouriteWeight : 1)).ToList();
            var pick = weighted[random.Next(weighted.Count)];
            picks.Add(new PlacedMeal(place.Date, place.Slot, pick.Id));
            Count(place.Date, pick.Id);
        }
        return picks;
    }

    private static List<MealCatalogItem> PoolFor(MealSlot slot, List<MealCatalogItem> live, string language)
    {
        var fits = live.Where(m => Fits(m, slot)).ToList();
        var inLanguage = fits.Where(m => string.Equals(string.IsNullOrWhiteSpace(m.Language) ? "ar" : m.Language, language, StringComparison.OrdinalIgnoreCase)).ToList();
        return inLanguage.Count > 0 ? inLanguage : fits;
    }

    // A dish that says nothing about where it fits is a main meal, and a snack is a small one.
    private static bool Fits(MealCatalogItem meal, MealSlot slot) => slot is MealSlot.PostWorkout or MealSlot.Snack
        ? meal.SuitableSlots.Any(s => s is MealSlot.PostWorkout or MealSlot.Snack) && (meal.Nutrition is null || meal.Nutrition.Kcal <= Suggestions.SnackMaxKcal)
        : Suggestions.Suits(meal, slot);
}
