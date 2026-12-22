using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;

namespace MealPlanner.Shared.Services;

/// <summary>"Fill the gaps": puts a random meal that suits it into each given empty place (<see cref="SurprisePicks"/>).</summary>
public interface IWeekFillService
{
    /// <returns>What was placed (for Undo, <see cref="IDayPlanService.TakeBackAsync"/>) and the days written.</returns>
    Task<(List<PlacedMeal> Placed, List<PlanDay> Days)> FillAsync(string uid, IReadOnlyList<MealPlace> places, IReadOnlyDictionary<DateOnly, PlanDay> days);
}

public sealed class WeekFillService(IMealCatalogService catalog, IUserService users, IDayPlanService plan, ILocalizationService loc) : IWeekFillService
{
    public async Task<(List<PlacedMeal> Placed, List<PlanDay> Days)> FillAsync(string uid, IReadOnlyList<MealPlace> places, IReadOnlyDictionary<DateOnly, PlanDay> days)
    {
        if (places.Count == 0) return ([], []);
        // Meals of the week before and after should not come again right away.
        var (from, to) = (places.Min(p => p.Date).AddDays(-7), places.Max(p => p.Date).AddDays(7));
        var nearby = days.Where(d => d.Key >= from && d.Key <= to).ToDictionary(d => d.Key, d => d.Value);
        var favourites = (await users.GetProfileAsync(uid))?.FavoriteMealIds.ToHashSet() ?? [];
        var picks = SurprisePicks.Fill(places, await catalog.GetAllMealsAsync(), loc.CurrentLanguage, favourites, nearby, Random.Shared);
        return await plan.PlaceMealsAsync(uid, picks);
    }
}
