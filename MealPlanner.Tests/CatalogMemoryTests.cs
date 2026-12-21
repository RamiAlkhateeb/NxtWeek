using MealPlanner.Shared.Models;
using MealPlanner.Shared.Services;
using Xunit;

namespace MealPlanner.Tests;

public class CatalogMemoryTests
{
    private static readonly DateTime T0 = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
    private static MealCatalogItem Meal(string id, string name) => new() { Id = id, Name = name, Ingredients = ["a"] };

    [Fact]
    public void Nothing_is_remembered_at_first()
    {
        var m = new CatalogMemory();
        Assert.Null(m.Snapshot());
        Assert.True(m.IsStale(T0));
    }

    [Fact]
    public void Remembered_meals_come_back_as_copies()
    {
        var m = new CatalogMemory();
        m.Remember([Meal("a", "Soup"), Meal("b", "Kofta")], T0);
        var first = m.Snapshot()!;
        first[0].Name = "Changed by a page";
        first[0].Ingredients.Add("b");
        var second = m.Snapshot()!;
        Assert.Equal(["Kofta", "Soup"], second.Select(x => x.Name).Order());
        Assert.Equal(["a"], second.Single(x => x.Id == "a").Ingredients);
    }

    [Fact]
    public void Stale_after_a_few_minutes()
    {
        var m = new CatalogMemory();
        m.Remember([Meal("a", "Soup")], T0);
        Assert.False(m.IsStale(T0.AddMinutes(4)));
        Assert.True(m.IsStale(T0 + CatalogMemory.FreshFor));
    }

    [Fact]
    public void Saves_update_the_memory_and_forget_clears_it()
    {
        var m = new CatalogMemory();
        m.Remember([Meal("a", "Soup")], T0);
        m.Saved(Meal("a", "Lentil soup"));
        m.Saved(Meal("c", "New meal"));
        m.StepsSaved("a", [new RecipeStep { Text = "Boil", Minutes = 10 }]);
        var snap = m.Snapshot()!;
        Assert.Equal("Lentil soup", snap.Single(x => x.Id == "a").Name);
        Assert.Equal(10, snap.Single(x => x.Id == "a").Steps.Single().Minutes);
        Assert.Contains(snap, x => x.Id == "c");
        m.Forget();
        Assert.Null(m.Snapshot());
    }

    [Fact]
    public void A_save_before_the_first_read_is_not_a_catalog()
    {
        var m = new CatalogMemory();
        m.Saved(Meal("a", "Soup"));
        Assert.Null(m.Snapshot());
    }

    [Fact]
    public void Seed_fingerprint_is_stable_and_follows_changes()
    {
        var meals = CatalogSeeder.BuiltInMeals();
        Assert.Equal(CatalogSeeder.Fingerprint(meals), CatalogSeeder.Fingerprint(CatalogSeeder.BuiltInMeals()));
        meals[0].PreparationMinutes = 999;
        Assert.NotEqual(CatalogSeeder.Fingerprint(CatalogSeeder.BuiltInMeals()), CatalogSeeder.Fingerprint(meals));
    }
}
