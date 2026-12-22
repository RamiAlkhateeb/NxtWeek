using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

public class ArabicSeedMealsTests
{
    private static readonly List<MealCatalogItem> Dishes = ArabicSeedMeals.All();

    [Fact]
    public void Every_dish_has_its_own_id_and_a_name_no_other_built_in_meal_has()
    {
        Assert.Equal(40, Dishes.Count);
        var others = CatalogSeeder.BuiltInMeals().Concat(NutritionSeedMeals.All()).ToList();
        Assert.Equal(40, Dishes.Select(d => d.Id).Except(others.Select(o => o.Id)).Count());
        Assert.Equal(40, Dishes.Select(d => d.Name).Except(others.Select(o => o.Name)).Count());
        Assert.All(Dishes, d => Assert.Equal("ar", d.Language));
    }

    [Fact]
    public void Every_dish_comes_with_amounts_time_and_estimated_nutrition()
    {
        var aisles = new AisleService().All.Select(a => a.Key).ToHashSet();
        Assert.All(Dishes, d =>
        {
            Assert.True(d.PreparationMinutes is >= 20 and <= 120, d.Id);
            Assert.True(d.ServingsYield > 0 && d.Tags.Count > 0, d.Id);
            Assert.True(d.IngredientLines.Count >= 5 && d.IngredientLines.Count == d.Ingredients.Count, d.Id);
            Assert.All(d.IngredientLines, l => Assert.True(l.QtyPerServing > 0 && aisles.Contains(l.Aisle) && l.Name.Length > 0, $"{d.Id} {l.Id}"));
            Assert.Equal(NutritionSource.Estimate, d.Nutrition!.Source);
            Assert.InRange(d.Nutrition.Kcal, 280, 820);
            Assert.False(MacroCheck.IsOff(d.Nutrition.Kcal, d.Nutrition.Protein, d.Nutrition.Carbs, d.Nutrition.Fat), d.Id);
        });
    }

    // The same ingredient id comes in the same unit and aisle, or the shopping list could not add it up.
    [Fact]
    public void Shared_ingredients_match_the_other_built_in_meals()
    {
        var known = NutritionSeedMeals.All().Where(m => m.Language == "ar").SelectMany(m => m.IngredientLines).GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        Assert.All(Dishes.SelectMany(d => d.IngredientLines), l =>
        {
            if (known.TryGetValue(l.Id, out var k)) Assert.Equal((k.Unit, k.Aisle), (l.Unit, l.Aisle));
        });
    }
}
