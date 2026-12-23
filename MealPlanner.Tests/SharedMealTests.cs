using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;
using MealPlanner.Shared.Services;
using Xunit;

namespace MealPlanner.Tests;

/// <summary>Who may change a meal everybody sees, and what a change sends (the rules themselves: rules-test/rules.test.js).</summary>
public class SharedMealTests
{
    private readonly FakeCloud cloud = new();
    private readonly AccountSession session;

    public SharedMealTests()
    {
        session = new AccountSession(cloud.Client(), FakeCloud.Options, new FakeStorage { Items = { ["nxtweek.activeUserKey"] = "lena" } });
        cloud.Set("MealCatalog", JsonNode.Parse("""
            {"m1":{"name":"Soup","mealType":"Meat","createdBy":"","isSeed":true,"ingredients":["water"],"servingsYield":2,"future":"kept"},
             "mine":{"name":"Pie","mealType":"Meat","createdBy":"lena","nutrition":{"kcal":500,"protein":20},"ingredientLines":[{"id":"flour","name":"Flour","qtyPerServing":80,"unit":"g","aisle":"pantry"}]}}
            """));
    }

    private FirebaseMealCatalogService Open() => new(new FirebaseRest(cloud.Client(), FakeCloud.Options), session);
    private void Protect() => cloud.Refuse = (_, method, path) => method == "GET" && path == "owners";
    private (string Method, string Url, string Body)[] Writes => cloud.Seen.Where(s => s.Url.StartsWith("/MealCatalog") && s.Method != "GET").ToArray();

    [Theory]
    [InlineData(true)]  // the library is in memory
    [InlineData(false)] // only this meal was opened
    public async Task A_change_sends_only_what_changed(bool all)
    {
        var catalog = Open();
        var meal = all ? (await catalog.GetAllMealsAsync()).Single(m => m.Id == "m1") : (await catalog.GetMealByIdAsync("m1"))!;
        meal.Nutrition = new NutritionInfo { Kcal = 300, Protein = 12 };
        await catalog.UpdateMealAsync(meal);
        var write = Assert.Single(Writes);
        Assert.Equal(("PATCH", "/MealCatalog/m1.json"), (write.Method, write.Url));
        Assert.Equal(["nutrition"], JsonNode.Parse(write.Body)!.AsObject().Select(p => p.Key));
        Assert.Equal((300, "kept"), ((int)cloud.At("MealCatalog/m1/nutrition/kcal")!, (string?)cloud.At("MealCatalog/m1/future")));
        await catalog.UpdateMealAsync(meal);
        Assert.Single(Writes); // nothing new to say
    }

    [Fact]
    public async Task Emptied_fields_are_removed_and_hiding_can_be_undone()
    {
        var catalog = Open();
        var meal = (await catalog.GetAllMealsAsync()).Single(m => m.Id == "mine");
        (meal.Name, meal.Nutrition, meal.IngredientLines) = ("Tart", null, new());
        await catalog.UpdateMealAsync(meal);
        Assert.Equal(["ingredientLines", "name", "nutrition"], JsonNode.Parse(Writes[0].Body)!.AsObject().Select(p => p.Key).Order());
        Assert.Equal(("Tart", null, null), ((string?)cloud.At("MealCatalog/mine/name"), cloud.At("MealCatalog/mine/nutrition"), cloud.At("MealCatalog/mine/ingredientLines")));
        meal.IsArchived = true;
        await catalog.UpdateMealAsync(meal);
        meal.IsArchived = false;
        await catalog.UpdateMealAsync(meal);
        Assert.Equal(["""{"isArchived":true}""", """{"isArchived":false}"""], Writes[1..].Select(w => w.Body));
    }

    [Fact]
    public async Task Until_the_database_is_protected_everybody_may_change_everything()
    {
        var catalog = Open();
        foreach (var meal in await catalog.GetAllMealsAsync()) Assert.True(await catalog.MayChangeAsync(meal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_the_rules_only_whoever_added_a_meal_and_an_admin_may(bool admin)
    {
        await session.EnsureAsync();
        if (admin) cloud.Set($"admins/{session.Uid}", true);
        Protect();
        var catalog = Open();
        var meals = (await catalog.GetAllMealsAsync()).ToDictionary(m => m.Id);
        Assert.Equal((true, admin), (await catalog.MayChangeAsync(meals["mine"]), await catalog.MayChangeAsync(meals["m1"])));
    }

    [Fact]
    public async Task An_admin_who_was_offline_is_asked_again()
    {
        await session.EnsureAsync();
        cloud.Set($"admins/{session.Uid}", true);
        Protect();
        var catalog = Open();
        var soup = (await catalog.GetAllMealsAsync()).Single(m => m.Id == "m1");
        Assert.True(await session.IsDatabaseProtectedAsync());
        cloud.Trouble = path => path.StartsWith("admins/");
        Assert.False(await catalog.MayChangeAsync(soup));
        cloud.Trouble = _ => false;
        Assert.True(await catalog.MayChangeAsync(soup));
    }
}
