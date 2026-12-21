using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Where each tab was left, for as long as the app is open (not saved anywhere): the day Week was showing and the
/// search and meal type on Meals. Going back to a tab picks up there, as native tab bars do.
/// </summary>
public sealed class ViewState
{
    /// <summary>The day Week last showed, and the date it was left on (a new day starts at today again).</summary>
    public (DateOnly Day, DateOnly LeftOn)? WeekDay { get; set; }
    public string MealsSearch { get; set; } = "";
    public MealType? MealsType { get; set; }
}
