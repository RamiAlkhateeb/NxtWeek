using System.Text.Json;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>
/// The meal library kept in memory while the app is open, so Week, Meals and Shopping do not download all of
/// <c>MealCatalog</c> on every visit. Callers always get their own copies (pages change meals before saving them).
/// Writes made through the catalog service update it; after <see cref="FreshFor"/> it is still served at once but read
/// again in the background, so meals other people add show up. Pure apart from the clock it is given; tested.
/// </summary>
public sealed class CatalogMemory
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Dictionary<string, MealCatalogItem>? meals;
    private DateTime loadedUtc;

    public bool HasMeals => meals is not null;

    public bool IsStale(DateTime nowUtc) => meals is null || nowUtc - loadedUtc >= FreshFor;

    /// <summary>Copies of every remembered meal, or null when nothing is remembered yet.</summary>
    public List<MealCatalogItem>? Snapshot() => meals?.Values.Select(Clone).ToList();

    /// <summary>A copy of one remembered meal.</summary>
    public MealCatalogItem? Find(string id) => meals?.GetValueOrDefault(id) is { } meal ? Clone(meal) : null;

    public void Remember(IEnumerable<MealCatalogItem> all, DateTime nowUtc)
    {
        meals = all.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => Clone(g.First()));
        loadedUtc = nowUtc;
    }

    /// <summary>A meal that was saved (added, renamed, hidden…), as it now is in the database.</summary>
    public void Saved(MealCatalogItem meal)
    {
        if (meals is not null && !string.IsNullOrEmpty(meal.Id)) meals[meal.Id] = Clone(meal);
    }

    public void StepsSaved(string mealId, List<RecipeStep> steps)
    {
        if (meals?.GetValueOrDefault(mealId) is { } m) m.Steps = steps.Select(s => new RecipeStep { Text = s.Text, Minutes = s.Minutes }).ToList();
    }

    /// <summary>Forgets everything (after seeding, which can change many rows at once).</summary>
    public void Forget() => meals = null;

    private static MealCatalogItem Clone(MealCatalogItem m) =>
        JsonSerializer.Deserialize<MealCatalogItem>(JsonSerializer.Serialize(m, Json), Json)!;
}
