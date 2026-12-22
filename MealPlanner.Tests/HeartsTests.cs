using System.Text.Json;
using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;
using Xunit;

namespace MealPlanner.Tests;

public class HeartsTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0);
    private static readonly DateTime NowUtc = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly[] Dates = Enumerable.Range(0, 5).Select(Today.AddDays).ToArray();
    private static readonly MealPrefs Prefs = new() { On = [MealSlot.Meal1, MealSlot.Dinner, MealSlot.Snack] };

    [Fact]
    public void Reads_what_is_stored_the_latest_first()
    {
        var stored = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, DateTime>>>>("""
            { "2026-12-21": { "m1": { "lena": "2026-12-21T09:00:00Z" } }, "2026-12-22": { "m2": { "omar": "2026-12-22T08:00:00Z", "lena": "2026-12-22T07:00:00Z" } }, "junk": { "m3": { "x": "2026-12-22T07:00:00Z" } } }
            """);
        var hearts = Hearts.Read(stored);
        Assert.Equal(["omar", "lena", "lena"], hearts.Select(h => h.From));
        Assert.Equal(["lena", "omar"], Hearts.For(hearts, Today, "m2"));
        Assert.Empty(Hearts.For(hearts, Today, "m1"));
        Assert.Empty(Hearts.For(hearts, Today, null));
        Assert.Empty(Hearts.Read(null));
    }

    [Fact]
    public void New_ones_are_those_since_the_last_look_and_not_older_than_a_week()
    {
        MealHeart H(string id, double hoursAgo) => new(Today, id, "lena", NowUtc.AddHours(-hoursAgo));
        var hearts = new[] { H("a", 1), H("b", 5), H("c", 24 * 8) };
        Assert.Equal(["a", "b"], Hearts.New(hearts, null, NowUtc).Select(h => h.MealId));
        Assert.Equal(["a"], Hearts.New(hearts, NowUtc.AddHours(-5), NowUtc).Select(h => h.MealId));
    }

    private static MealCatalogItem Meal(params MealSlot[] slots) => new() { Id = "x", Name = "x", SuitableSlots = [.. slots] };
    private static PlanDay Day(DateOnly date, params MealSlot[] taken) => new() { Date = date, Slots = taken.ToDictionary(s => s, _ => new SlotEntry { MealId = "y" }) };
    private static MealPlace? Place(MealCatalogItem meal, DateOnly theirs, params PlanDay[] mine) => Hearts.PlaceFor(meal, theirs, Dates, mine.ToDictionary(d => d.Date), Prefs, Now);

    [Fact]
    public void I_want_this_too_takes_the_same_day_when_it_is_free()
    {
        Assert.Equal(new MealPlace(Today.AddDays(2), MealSlot.Dinner), Place(Meal(MealSlot.Dinner), Today.AddDays(2)));
        // that day's dinner is taken: my first free dinner, not another slot of that day
        Assert.Equal(new MealPlace(Today, MealSlot.Dinner), Place(Meal(MealSlot.Dinner), Today.AddDays(2), Day(Today.AddDays(2), MealSlot.Dinner)));
        // a day that is over: from today on
        Assert.Equal(Today, Place(Meal(MealSlot.Dinner), Today.AddDays(-1))!.Value.Date);
    }

    [Fact]
    public void I_want_this_too_keeps_a_main_dish_out_of_a_snack_place_while_it_can()
    {
        var noMain = Day(Today, MealSlot.Meal1, MealSlot.Dinner);
        Assert.Equal(new MealPlace(Today.AddDays(1), MealSlot.Meal1), Place(Meal(), Today, noMain));
        var full = Dates.Select(d => Day(d, MealSlot.Meal1, MealSlot.Dinner)).ToArray();
        Assert.Equal(new MealPlace(Today, MealSlot.Snack), Place(Meal(), Today, full));
        Assert.Null(Place(Meal(), Today, Dates.Select(d => Day(d, MealSlot.Meal1, MealSlot.Dinner, MealSlot.Snack)).ToArray()));
    }

    [Fact]
    public void In_my_plan_counts_from_today()
    {
        var mine = new[] { Day(Today.AddDays(-1), MealSlot.Dinner) }.ToDictionary(d => d.Date);
        Assert.False(Hearts.InMyPlan("y", mine, Today));
        mine[Today] = Day(Today, MealSlot.Dinner);
        Assert.True(Hearts.InMyPlan("y", mine, Today));
        Assert.False(Hearts.InMyPlan("x", mine, Today));
    }
}
