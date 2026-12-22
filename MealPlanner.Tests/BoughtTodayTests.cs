using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;
using Xunit;

namespace MealPlanner.Tests;

public class BoughtTodayTests
{
    private static BoughtItem B(string name, DateTime local) => new() { Item = new() { Id = name, Name = name }, BoughtAtUtc = local.ToUniversalTime() };

    [Fact]
    public void Lists_only_today_by_the_clock_of_the_phone_the_latest_first()
    {
        var noon = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Local);
        var list = BoughtToday.Of([B("Milk", noon), B("Bread", noon.AddHours(2)), B("Tea", noon.AddDays(-1)), B(" ", noon), B("Rice", noon.Date)], new(2026, 12, 22));
        Assert.Equal(["Bread", "Milk", "Rice"], list.Select(b => b.Item.Name));
    }

    [Fact]
    public void Purchases_are_forgotten_after_two_days()
    {
        var now = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        var bought = new Dictionary<string, BoughtItem> { ["a"] = new() { BoughtAtUtc = now.AddHours(-47) }, ["b"] = new() { BoughtAtUtc = now.AddHours(-49) }, ["c"] = new() { BoughtAtUtc = now } };
        Assert.Equal(["b"], BoughtToday.Old(bought, now));
    }
}
