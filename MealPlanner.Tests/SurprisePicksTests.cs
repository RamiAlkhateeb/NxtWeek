using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;

namespace MealPlanner.Tests;

public class SurprisePicksTests
{
    private static readonly DateOnly Monday = new(2026, 12, 21);
    private static readonly HashSet<string> None = [];
    private static readonly Dictionary<DateOnly, PlanDay> NoDays = new();

    private static MealCatalogItem M(string id, string lang = "en", bool archived = false, double? kcal = null, params MealSlot[] slots) => new()
    {
        Id = id, Name = id, Language = lang, IsArchived = archived, SuitableSlots = [.. slots],
        Nutrition = kcal is { } k ? new NutritionInfo { Kcal = k } : null
    };

    private static MealPlace[] Lunches(int count) => [.. Enumerable.Range(0, count).Select(i => new MealPlace(Monday.AddDays(i), MealSlot.Meal1))];

    private static PlanDay Day(DateOnly date, params (MealSlot Slot, string Meal)[] meals) =>
        new() { Date = date, Slots = meals.ToDictionary(m => m.Slot, m => new SlotEntry { MealId = m.Meal }) };

    [Fact]
    public void Gaps_are_the_empty_places_from_now_on()
    {
        var days = new Dictionary<DateOnly, PlanDay> { [Monday.AddDays(2)] = Day(Monday.AddDays(2), (MealSlot.Meal1, "a"), (MealSlot.Snack, "b")) };
        var gaps = SurprisePicks.Gaps([Monday, Monday.AddDays(1), Monday.AddDays(2)], days, new MealPrefs(), Monday.AddDays(1).ToDateTime(new TimeOnly(17, 0)));

        // Monday is over and so is Tuesday's lunch; Wednesday only misses its dinner.
        Assert.Equal([new(Monday.AddDays(1), MealSlot.Dinner), new(Monday.AddDays(1), MealSlot.Snack), new(Monday.AddDays(2), MealSlot.Dinner)], gaps);
    }

    [Fact]
    public void Picks_distinct_meals_in_the_language_avoiding_nearby_and_archived()
    {
        var catalog = new[] { M("a"), M("b"), M("c"), M("x", "de"), M("old", archived: true) };
        var nearby = new Dictionary<DateOnly, PlanDay> { [Monday.AddDays(-1)] = Day(Monday.AddDays(-1), (MealSlot.Dinner, "a")) };
        var picks = SurprisePicks.Fill(Lunches(2), catalog, "en", None, nearby, new Random(1));
        Assert.Equal(["b", "c"], picks.Select(p => p.MealId).Order());
        Assert.Equal(Lunches(2), picks.Select(p => new MealPlace(p.Date, p.Slot)));
    }

    [Fact]
    public void Repeats_a_meal_on_another_day_or_takes_another_language_rather_than_nothing()
    {
        Assert.Equal(["a", "a", "a"], SurprisePicks.Fill(Lunches(3), [M("a")], "en", None, NoDays, new Random(1)).Select(p => p.MealId));
        Assert.Equal("x", SurprisePicks.Fill(Lunches(1), [M("x", "de")], "en", None, NoDays, new Random(1)).Single().MealId);
        Assert.Empty(SurprisePicks.Fill(Lunches(3), [], "en", None, NoDays, new Random(1)));
    }

    [Fact]
    public void Never_the_same_meal_twice_on_a_day()
    {
        MealPlace[] places = [new(Monday, MealSlot.Meal1), new(Monday, MealSlot.Dinner)];
        Assert.Equal(["a"], SurprisePicks.Fill(places, [M("a")], "en", None, NoDays, new Random(1)).Select(p => p.MealId));
        var nearby = new Dictionary<DateOnly, PlanDay> { [Monday] = Day(Monday, (MealSlot.Snack, "a")) };
        Assert.Empty(SurprisePicks.Fill(places, [M("a")], "en", None, nearby, new Random(1)));
    }

    [Fact]
    public void A_snack_place_gets_a_small_snack_and_a_main_meal_never_a_snack()
    {
        var catalog = new[]
        {
            M("kabseh", kcal: 620), M("shake", kcal: 180, slots: MealSlot.Snack), M("heavy", kcal: 480, slots: [MealSlot.PostWorkout, MealSlot.Dinner]),
            M("lunch", kcal: 500, slots: MealSlot.Meal1)
        };
        MealPlace[] places = [new(Monday, MealSlot.Snack), new(Monday.AddDays(1), MealSlot.PostWorkout)];
        for (var seed = 0; seed < 20; seed++)
        {
            Assert.All(SurprisePicks.Fill(places, catalog, "en", None, NoDays, new Random(seed)), p => Assert.Equal("shake", p.MealId));
            Assert.DoesNotContain(SurprisePicks.Fill(Lunches(5), catalog, "en", None, NoDays, new Random(seed)), p => p.MealId is "shake" or "heavy");
        }
    }

    [Fact]
    public void Favourites_come_up_more_often()
    {
        var catalog = new[] { M("fav"), M("b"), M("c"), M("d") };
        var favs = new HashSet<string> { "fav" };
        var first = Enumerable.Range(0, 400).Count(seed => SurprisePicks.Fill(Lunches(1), catalog, "en", favs, NoDays, new Random(seed))[0].MealId == "fav");
        Assert.InRange(first, 400 * 3 / 6 - 50, 400 * 3 / 6 + 50); // 3 of 6 weighted entries
    }
}
