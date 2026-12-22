using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;
using Xunit;

namespace MealPlanner.Tests;

public class ShoppingHistoryTests
{
    private static readonly DateTime Now = new(2026, 11, 22, 10, 0, 0, DateTimeKind.Utc);
    private static readonly string[] Staples = ["Bread", "Milk", "Eggs"];

    private static ShoppingHistoryEntry E(string name, int count, int firstDaysAgo, int lastDaysAgo, bool hidden = false) =>
        new() { Name = name, Count = count, FirstUtc = Now.AddDays(-firstDaysAgo), LastUtc = Now.AddDays(-lastDaysAgo), Hidden = hidden };

    private static Dictionary<string, ShoppingHistoryEntry> H(params ShoppingHistoryEntry[] entries) =>
        entries.ToDictionary(e => ShoppingHistory.Key(e.Name));

    [Fact]
    public void Taking_back_the_last_purchase_leaves_the_history_as_before()
    {
        var before = E("Milk", 3, 20, 6);
        var after = ShoppingHistory.Record(before, new ShoppingItem { Name = "Milk", Quantity = 4 }, Now);
        Assert.Same(before, ShoppingHistory.TakeBack(after, before, Now));
        // the first purchase ever leaves nothing behind, except that a staple was hidden
        var first = ShoppingHistory.Record(null, new ShoppingItem { Name = "Salt" }, Now);
        Assert.Null(ShoppingHistory.TakeBack(first, null, Now));
        Assert.Null(ShoppingHistory.TakeBack(null, null, Now));
        var hidden = new ShoppingHistoryEntry { Name = "Salt", Count = 0, Hidden = true };
        Assert.Same(hidden, ShoppingHistory.TakeBack(first, hidden, Now));
    }

    [Fact]
    public void Taking_back_an_earlier_purchase_only_lowers_the_count()
    {
        var before = E("Milk", 3, 20, 6);
        var wrong = ShoppingHistory.Record(before, new ShoppingItem { Name = "Milk" }, Now);
        var again = ShoppingHistory.Record(wrong, new ShoppingItem { Name = "Milk", Quantity = 2 }, Now.AddHours(2));
        var left = ShoppingHistory.TakeBack(again, before, Now)!;
        Assert.Equal((4, Now.AddHours(2), 2, before.FirstUtc), (left.Count, left.LastUtc, left.Quantity, left.FirstUtc));
    }

    [Fact]
    public void Recording_counts_purchases_and_keeps_the_typed_amount()
    {
        var first = ShoppingHistory.Record(null, new ShoppingItem { Name = " Bread ", Quantity = 2, Unit = "loaf", Aisle = "bakery" }, Now);
        Assert.Equal(("Bread", 1, 2, "loaf"), (first.Name, first.Count, first.Quantity, first.Unit));
        Assert.Equal(Now, first.FirstUtc);
        var second = ShoppingHistory.Record(first, new ShoppingItem { Name = "Bread", Quantity = 1 }, Now.AddDays(3));
        Assert.Equal(2, second.Count);
        Assert.Equal(Now, second.FirstUtc);
        Assert.Equal(Now.AddDays(3), second.LastUtc);
        Assert.Equal("bakery", second.Aisle);
    }

    [Fact]
    public void A_plan_item_keeps_the_last_typed_amount_and_unhides()
    {
        var before = new ShoppingHistoryEntry { Name = "Rice", Count = 1, FirstUtc = Now, LastUtc = Now, Quantity = 1, Unit = "bag", Hidden = true };
        var after = ShoppingHistory.Record(before, new ShoppingItem { Name = "Rice", Quantity = 640, Unit = "g", IngredientKey = "rice|g" }, Now);
        Assert.Equal((1, "bag", false), (after.Quantity, after.Unit, after.Hidden));
    }

    [Fact]
    public void Due_when_as_long_since_the_last_time_as_usual()
    {
        Assert.True(ShoppingHistory.IsDue(E("Bread", 5, 12, 3), Now));    // every 2.25 days, 3 days ago
        Assert.False(ShoppingHistory.IsDue(E("Bread", 5, 12, 0), Now));   // bought today
        Assert.False(ShoppingHistory.IsDue(E("Oil", 1, 30, 30), Now));    // once is not a habit
    }

    [Fact]
    public void Suggests_due_first_then_most_bought_never_what_is_on_the_list_or_hidden()
    {
        var history = H(E("Milk", 6, 30, 1), E("Bread", 4, 12, 4), E("Coffee", 9, 60, 0), E("Chips", 3, 20, 2, hidden: true), E("Eggs", 2, 10, 1));
        var s = ShoppingHistory.Suggest(history, ["eggs "], Staples, Now);
        Assert.Equal(["Bread", "Coffee", "Milk"], s.Select(x => x.Name));
        Assert.True(s[0].Due);
    }

    [Fact]
    public void Staples_fill_a_short_history_but_not_a_long_one()
    {
        var shortList = ShoppingHistory.Suggest(H(E("Coffee", 1, 1, 1)), [], Staples, Now);
        Assert.Equal(["Coffee", "Bread", "Milk", "Eggs"], shortList.Select(x => x.Name));
        Assert.Null(shortList[1].Entry);
        var longList = ShoppingHistory.Suggest(H(E("A", 1, 1, 1), E("B", 1, 1, 1), E("C", 1, 1, 1), E("D", 1, 1, 1)), [], Staples, Now);
        Assert.DoesNotContain(longList, x => x.Entry is null);
    }

    [Fact]
    public void A_hidden_staple_stays_hidden()
    {
        var s = ShoppingHistory.Suggest(H(new ShoppingHistoryEntry { Name = "Milk", Hidden = true }), ["Bread"], Staples, Now);
        Assert.Equal(["Eggs"], s.Select(x => x.Name));
    }

    [Fact]
    public void Typing_filters_history_and_staples()
    {
        var history = H(E("Brown sugar", 2, 10, 5), E("Milk", 5, 20, 1));
        var s = ShoppingHistory.Suggest(history, [], Staples, Now, query: "br");
        Assert.Equal(["Brown sugar", "Bread"], s.Select(x => x.Name));
    }

    [Fact]
    public void At_most_the_maximum()
    {
        var history = H(Enumerable.Range(0, 15).Select(i => E($"Item {i}", 1 + i, 30, 1)).ToArray());
        Assert.Equal(ShoppingHistory.MaxSuggestions, ShoppingHistory.Suggest(history, [], Staples, Now).Count);
    }
}
