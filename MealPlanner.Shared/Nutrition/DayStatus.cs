using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

public enum ProteinZone { Low, Aim, High }

/// <summary>Small pure rules behind the calorie circle, logged days, the week grid, the protein gauge and the servings stepper.</summary>
public static class DayStatus
{
    public const double ProteinAimLow = 30;
    public const double ProteinAimHigh = 40;
    public const double GaugeMax = 50;
    public const double ServingsStep = 0.5;
    public const double ServingsMin = 0.5;
    public const double ServingsMax = 6;

    /// <summary>
    /// Every meal that is on is eaten (or was skipped, an answer older days still hold). An empty slot, or a day with
    /// nothing in it, is not complete.
    /// </summary>
    public static bool DayComplete(PlanDay? day, MealPrefs? prefs = null)
    {
        if (day is null) return false;
        var slots = DayMath.SlotsFor(prefs);
        return slots.Count > 0 && slots.All(s => day.Slots.TryGetValue(s, out var e) && (e.Eaten || e.Skipped));
    }

    /// <summary>
    /// A day earns its stamp when it is complete, or, once it is over, when at least one meal was ticked as eaten: a meal
    /// left without a tick was not eaten, and nothing asks about it.
    /// </summary>
    public static bool DayLogged(PlanDay? day, MealPrefs? prefs, bool isOver) =>
        DayComplete(day, prefs) || (isOver && day is not null && DayMath.SlotsFor(prefs).Any(s => day.Slots.TryGetValue(s, out var e) && e.Eaten));

    /// <summary>How many days of the week starting at <paramref name="monday"/> are logged. A missed day never resets it.</summary>
    public static int Stamps(DateOnly monday, IReadOnlyDictionary<DateOnly, PlanDay> days, DateOnly today, MealPrefs? prefs = null) =>
        Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Count(d => DayLogged(days.GetValueOrDefault(d), prefs, d < today));

    /// <summary>The meal Home shows large: the first of the day, by time, that is planned and not eaten yet. Null when there is none.</summary>
    public static MealSlot? NextMeal(PlanDay? day, MealPrefs? prefs = null) =>
        DayMath.SlotsFor(prefs).Where(s => day?.Slots.GetValueOrDefault(s) is { Eaten: false, Skipped: false }).Cast<MealSlot?>().FirstOrDefault();

    /// <summary>How many of the day's planned meals are eaten ("1 of 3 eaten"). Skipped answers of older days count as neither.</summary>
    public static (int Eaten, int Planned) EatenCount(PlanDay? day, MealPrefs? prefs = null)
    {
        var entries = DayMath.SlotsFor(prefs).Select(s => day?.Slots.GetValueOrDefault(s)).OfType<SlotEntry>().Where(e => !e.Skipped).ToList();
        return (entries.Count(e => e.Eaten), entries.Count);
    }

    /// <summary>How many places of these days hold a meal, and how many there are ("17 of 21 meals planned").</summary>
    public static (int Planned, int Places) PlannedCount(IReadOnlyList<DateOnly> dates, IReadOnlyDictionary<DateOnly, PlanDay> days, MealPrefs? prefs = null)
    {
        var slots = DayMath.SlotsFor(prefs);
        return (dates.Sum(d => days.GetValueOrDefault(d) is { } day ? slots.Count(day.Slots.ContainsKey) : 0), dates.Count * slots.Count);
    }

    /// <summary>
    /// The columns of the week grid, by time: one for each main meal, then one that the snacks share, so the week never
    /// needs more than three.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<MealSlot>> WeekColumns(MealPrefs? prefs = null)
    {
        var slots = DayMath.SlotsFor(prefs);
        var columns = slots.Where(s => !IsSnack(s)).Select(s => (IReadOnlyList<MealSlot>)[s]).ToList();
        var snacks = slots.Where(IsSnack).ToList();
        if (snacks.Count > 0) columns.Add(snacks);
        return columns;
    }

    private static bool IsSnack(MealSlot slot) => slot is MealSlot.PostWorkout or MealSlot.Snack;

    /// <summary>Glasses of water a day: the goal shown in the day's panel, and the most that can be logged.</summary>
    public const int WaterGoal = 8;
    public const int WaterMax = 16;

    /// <summary>Aim for 30–40 g protein per meal.</summary>
    public static ProteinZone ZoneFor(double proteinGrams) =>
        proteinGrams < ProteinAimLow ? ProteinZone.Low : proteinGrams > ProteinAimHigh ? ProteinZone.High : ProteinZone.Aim;

    /// <summary>Where the marker sits on the 0–50 g scale, in percent.</summary>
    public static double GaugePercent(double proteinGrams) => Math.Clamp(proteinGrams / GaugeMax * 100, 0, 100);

    public static double StepServings(double current, int direction) =>
        Math.Clamp(Math.Round((current + direction * ServingsStep) * 2) / 2, ServingsMin, ServingsMax);

    /// <summary>Percent of target, clamped to 0–100, for bars and rings.</summary>
    public static double Percent(double value, double target) => target > 0 ? Math.Clamp(value / target * 100, 0, 100) : 0;

    /// <summary>
    /// A target ring: the share eaten and the share planned on top (together at most a full ring, 0 to 1), and whether
    /// eating went over the target.
    /// </summary>
    public static (double Eaten, double Planned, bool Over) RingArcs(double eaten, double planned, double target)
    {
        var e = Percent(eaten, target) / 100;
        var p = Math.Min(1 - e, Percent(planned, target) / 100);
        return (e, Math.Max(0, p), target > 0 && eaten > target);
    }
}

/// <summary>Where a meal goes when the user did not pick a slot.</summary>
public static class SlotPicker
{
    // A dish that says nothing about where it fits is a main meal, not a snack.
    private static readonly MealSlot[] MainMeals = [MealSlot.Meal1, MealSlot.Dinner];

    /// <summary>True when the meal belongs in this slot; a dish that says nothing about it is a main meal.</summary>
    public static bool Suits(MealCatalogItem? meal, MealSlot slot) =>
        (meal is { SuitableSlots.Count: > 0 } ? meal.SuitableSlots : (IReadOnlyCollection<MealSlot>)MainMeals).Contains(slot);

    /// <summary>
    /// The first empty slot (by time) the meal suits — main meals for a meal without suitable slots — else any
    /// empty slot; null when the day has none. Never a slot that is turned off.
    /// </summary>
    public static MealSlot? FreeSlotFor(PlanDay? day, MealPrefs? prefs, MealCatalogItem? meal)
    {
        var empty = DayMath.EmptySlots(day, prefs);
        if (empty.Count == 0) return null;
        foreach (var slot in empty)
            if (Suits(meal, slot)) return slot;
        return empty[0];
    }

    /// <summary>Like <see cref="FreeSlotFor"/>, but Meal 1 when the day is full.</summary>
    public static MealSlot FirstEmptyFor(PlanDay? day, MealPrefs? prefs, MealCatalogItem? meal) =>
        FreeSlotFor(day, prefs, meal) ?? MealSlot.Meal1;
}
