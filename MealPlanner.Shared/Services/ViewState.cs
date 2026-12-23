using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Where each tab was left, for as long as the app is open (not saved anywhere): the week Week was showing and the
/// search and meal type on Meals. Going back to a tab picks up there, as native tab bars do. Also the name and picture on Home.
/// </summary>
public sealed class ViewState
{
    /// <summary>The Monday of the week Week last showed, and the date it was left on (a new day starts at this week again).</summary>
    public (DateOnly Monday, DateOnly LeftOn)? WeekMonday { get; set; }
    /// <summary>The plan was last seen on the Week tab rather than on Home.</summary>
    public bool OnWeekTab { get; set; }
    public string MealsSearch { get; set; } = "";
    public MealType? MealsType { get; set; }
    /// <summary>My username (empty for a guest) and avatar value as last read or chosen, so Home shows them at once on the way back.</summary>
    public (string? Name, string? Avatar)? Me
    {
        get => me;
        set
        {
            if (me == value) return;
            me = value;
            MeChanged?.Invoke();
        }
    }
    private (string? Name, string? Avatar)? me;
    /// <summary>The picture can change while Home is open: Undo stays on screen after leaving Profile.</summary>
    public event Action? MeChanged;

    /// <summary>
    /// Where a meal just planned for <paramref name="day"/> shows: Home when it lists that day (today and the next two)
    /// and the plan was last seen there, else the day's week. A message shows on arrival.
    /// </summary>
    public string PlanUrl(DateOnly day, string? toast = null) => PlanUrl(day, DateOnly.FromDateTime(DateTime.Today), OnWeekTab, toast);

    public static string PlanUrl(DateOnly day, DateOnly today, bool onWeekTab, string? toast = null)
    {
        var onHome = !onWeekTab && day >= today && day <= today.AddDays(2);
        return $"{(onHome ? "/" : "/week")}?day={day:yyyy-MM-dd}{(string.IsNullOrEmpty(toast) ? "" : $"&toast={Uri.EscapeDataString(toast)}")}";
    }
}
