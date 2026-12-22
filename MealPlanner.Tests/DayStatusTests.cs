namespace MealPlanner.Tests;

public class DayStatusTests
{
    private static PlanDay Day(params (MealSlot Slot, bool Eaten)[] entries)
    {
        var day = new PlanDay();
        foreach (var (slot, eaten) in entries) day.Slots[slot] = new SlotEntry { MealId = "x", Eaten = eaten };
        return day;
    }

    private static readonly DateOnly Monday = new(2026, 10, 19);

    [Fact]
    public void A_day_is_complete_when_every_meal_is_eaten_or_skipped()
    {
        Assert.True(DayStatus.DayComplete(Day((MealSlot.Meal1, true), (MealSlot.Dinner, true), (MealSlot.Snack, true))));

        var skippedSnack = Day((MealSlot.Meal1, true), (MealSlot.Dinner, true));
        skippedSnack.Slots[MealSlot.Snack] = new SlotEntry { MealId = "x", Skipped = true };
        Assert.True(DayStatus.DayComplete(skippedSnack));

        Assert.False(DayStatus.DayComplete(null));
        Assert.False(DayStatus.DayComplete(new PlanDay()));
        Assert.False(DayStatus.DayComplete(Day((MealSlot.Meal1, true), (MealSlot.Dinner, true))));                       // snack empty
        Assert.False(DayStatus.DayComplete(Day((MealSlot.Meal1, true), (MealSlot.Dinner, false), (MealSlot.Snack, true)))); // dinner not ticked
    }

    [Fact]
    public void Someone_who_eats_one_meal_a_day_completes_the_day_with_that_meal()
    {
        var oneMeal = new MealPrefs { On = [MealSlot.Meal1] };

        Assert.True(DayStatus.DayComplete(Day((MealSlot.Meal1, true)), oneMeal));
    }

    [Fact]
    public void A_day_that_is_over_is_logged_with_one_tick()
    {
        var oneTick = Day((MealSlot.Meal1, true), (MealSlot.Dinner, false));

        Assert.True(DayStatus.DayLogged(oneTick, null, isOver: true));
        Assert.False(DayStatus.DayLogged(oneTick, null, isOver: false));   // today is not finished yet
        Assert.False(DayStatus.DayLogged(Day((MealSlot.Meal1, false)), null, isOver: true));   // planned, never ticked
        Assert.False(DayStatus.DayLogged(null, null, isOver: true));
        Assert.False(DayStatus.DayLogged(Day((MealSlot.PostWorkout, true)), null, isOver: true));   // a meal that is off
    }

    [Fact]
    public void Stamps_count_logged_days_and_a_missed_day_does_not_reset_them()
    {
        PlanDay Full() => Day((MealSlot.Meal1, true), (MealSlot.Dinner, true), (MealSlot.Snack, true));
        var days = new Dictionary<DateOnly, PlanDay>
        {
            [Monday] = Full(),
            [Monday.AddDays(1)] = Day((MealSlot.Meal1, false)),   // missed
            [Monday.AddDays(2)] = Day((MealSlot.Meal1, true)),
            [Monday.AddDays(3)] = Day((MealSlot.Meal1, true)),    // today, one meal so far
            [Monday.AddDays(7)] = Full()                           // next week
        };

        Assert.Equal(2, DayStatus.Stamps(Monday, days, Monday.AddDays(3)));
        Assert.Equal(3, DayStatus.Stamps(Monday, days, Monday.AddDays(4)));
    }

    [Fact]
    public void Next_meal_is_the_first_by_time_that_is_planned_and_not_eaten()
    {
        Assert.Null(DayStatus.NextMeal(null));
        Assert.Equal(MealSlot.Meal1, DayStatus.NextMeal(Day((MealSlot.Snack, false), (MealSlot.Meal1, false))));
        Assert.Equal(MealSlot.Snack, DayStatus.NextMeal(Day((MealSlot.Meal1, true), (MealSlot.Snack, false))));   // no dinner planned
        Assert.Null(DayStatus.NextMeal(Day((MealSlot.Meal1, true), (MealSlot.Dinner, true))));

        var skipped = Day((MealSlot.Meal1, false), (MealSlot.Dinner, false));
        skipped.Slots[MealSlot.Meal1].Skipped = true;
        Assert.Equal(MealSlot.Dinner, DayStatus.NextMeal(skipped));
        Assert.Equal((0, 1), DayStatus.EatenCount(skipped));
    }

    [Fact]
    public void Counts_the_meals_eaten_today_and_planned_this_week()
    {
        Assert.Equal((0, 0), DayStatus.EatenCount(null));
        Assert.Equal((1, 2), DayStatus.EatenCount(Day((MealSlot.Meal1, true), (MealSlot.Dinner, false))));

        var days = new Dictionary<DateOnly, PlanDay>
        {
            [Monday] = Day((MealSlot.Meal1, true), (MealSlot.Dinner, true), (MealSlot.Snack, false)),
            [Monday.AddDays(1)] = Day((MealSlot.Meal1, false), (MealSlot.PostWorkout, false))   // the afternoon snack is off
        };
        Assert.Equal((4, 21), DayStatus.PlannedCount([.. Enumerable.Range(0, 7).Select(i => Monday.AddDays(i))], days));
    }

    [Fact]
    public void Week_grid_has_a_column_per_main_meal_and_one_for_the_snacks()
    {
        Assert.Equal([[MealSlot.Meal1], [MealSlot.Dinner], [MealSlot.Snack]], DayStatus.WeekColumns());
        Assert.Equal([[MealSlot.Meal1], [MealSlot.Dinner], [MealSlot.PostWorkout, MealSlot.Snack]],
            DayStatus.WeekColumns(new MealPrefs { On = [MealSlot.Meal1, MealSlot.PostWorkout, MealSlot.Dinner, MealSlot.Snack] }));
        Assert.Equal([[MealSlot.Meal1]], DayStatus.WeekColumns(new MealPrefs { On = [MealSlot.Meal1] }));
    }

    [Theory]
    [InlineData(29.9, ProteinZone.Low)]
    [InlineData(30, ProteinZone.Aim)]
    [InlineData(40, ProteinZone.Aim)]
    [InlineData(41, ProteinZone.High)]
    public void Protein_zone(double grams, ProteinZone zone) => Assert.Equal(zone, DayStatus.ZoneFor(grams));

    [Theory]
    [InlineData(25, 50)]
    [InlineData(80, 100)]
    [InlineData(-5, 0)]
    public void Gauge_position_on_a_0_to_50_scale(double grams, double percent) => Assert.Equal(percent, DayStatus.GaugePercent(grams));

    [Theory]
    [InlineData(1, 1, 1.5)]
    [InlineData(1, -1, 0.5)]
    [InlineData(0.5, -1, 0.5)]
    [InlineData(6, 1, 6)]
    public void Servings_step_by_half_within_limits(double current, int direction, double expected) =>
        Assert.Equal(expected, DayStatus.StepServings(current, direction));

    [Fact]
    public void Ring_arcs_never_pass_a_full_ring()
    {
        Assert.Equal((0.5, 0.25, false), DayStatus.RingArcs(1000, 500, 2000));
        Assert.Equal((0.75, 0.25, false), DayStatus.RingArcs(1500, 900, 2000));
        Assert.Equal((1.0, 0.0, true), DayStatus.RingArcs(2400, 300, 2000));
        Assert.Equal((0.0, 0.0, false), DayStatus.RingArcs(100, 100, 0));
    }
}
