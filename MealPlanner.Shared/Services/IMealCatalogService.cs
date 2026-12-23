using System.Collections.Generic;
using System.Threading.Tasks;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

public interface IMealCatalogService
{
    Task<List<MealCatalogItem>> GetAllMealsAsync();
    /// <summary>Downloads the whole catalog again now (pull to refresh), instead of answering from memory.</summary>
    Task<List<MealCatalogItem>> RefreshAllMealsAsync();
    Task<MealCatalogItem?> GetMealByIdAsync(string id);
    Task<MealCatalogItem> CreateMealAsync(MealCatalogItem meal);
    Task UpsertMealAsync(MealCatalogItem meal);
    /// <summary>Saves what changed in a meal that is in the library, and only that.</summary>
    Task UpdateMealAsync(MealCatalogItem meal);
    /// <summary>
    /// Whether this account may change what a meal already has (name, nutrition, steps, photo) and hide it: whoever added
    /// it, and the admins. Everybody may fill in what a meal lacks. The database decides the same (database.rules.json);
    /// until its rules are published everybody may change everything, as before.
    /// </summary>
    Task<bool> MayChangeAsync(MealCatalogItem meal);
    /// <summary>Saves only a meal's recipe steps (a PATCH), so nothing else about the meal is overwritten.</summary>
    Task SaveStepsAsync(string mealId, List<RecipeStep> steps);
    Task SeedCatalogAsync(List<MealCatalogItem> meals);
}
