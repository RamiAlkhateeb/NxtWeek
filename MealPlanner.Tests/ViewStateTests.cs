using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

public class ViewStateTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Theory]
    [InlineData(0, false, "/?day=2026-12-22")]
    [InlineData(2, false, "/?day=2026-12-24")]     // Home lists today and the next two days
    [InlineData(3, false, "/week?day=2026-12-25")]
    [InlineData(-1, false, "/week?day=2026-12-21")]
    [InlineData(0, true, "/week?day=2026-12-22")]  // the plan was last seen on Week
    public void A_planned_meal_shows_where_its_day_is_listed(int daysFromToday, bool onWeek, string expected) =>
        Assert.Equal(expected, ViewState.PlanUrl(Today.AddDays(daysFromToday), Today, onWeek));

    [Fact]
    public void The_message_travels_with_the_address() =>
        Assert.Equal("/?day=2026-12-22&toast=Added%20to%20Dinner", ViewState.PlanUrl(Today, Today, false, "Added to Dinner"));

    [Fact]
    public void Home_hears_about_a_new_picture_once()
    {
        var (view, heard) = (new ViewState(), 0);
        view.MeChanged += () => heard++;
        view.Me = ("lena", "coffee");
        view.Me = ("lena", "coffee");
        Assert.Equal(1, heard);
        view.Me = ("lena", null);
        Assert.Equal((2, ((string?)"lena", (string?)null)), (heard, view.Me!.Value));
    }
}
