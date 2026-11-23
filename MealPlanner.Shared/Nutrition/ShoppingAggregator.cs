using System.Globalization;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Nutrition;

public sealed record PlannedEntry(DateOnly Date, MealSlot Slot, SlotEntry Entry, MealCatalogItem Meal);

/// <param name="Key">Stable merge key: "rice|g" for measured lines, "txt:onion" for a free-text ingredient.</param>
/// <param name="Quantity">Grams, millilitres or pieces; 1 for an unmeasured ingredient.</param>
/// <param name="Unit">"g", "ml", "pc", or null when unmeasured.</param>
public sealed record MergedIngredient(string Key, string Name, double Quantity, string? Unit, string Aisle, int UsedIn, string FirstMeal);

/// <summary>What "Add ingredients" does to the list: lines to add, and items already on it whose amount changes.</summary>
public sealed record PlanAdd(IReadOnlyList<MergedIngredient> Add, IReadOnlyList<(ShoppingItem Item, int Quantity, int UsedIn)> Update)
{
    public bool IsEmpty => Add.Count == 0 && Update.Count == 0;
}

/// <summary>
/// Pure shopping maths: what still has to be cooked from today to Sunday, its ingredients merged
/// with amounts (per serving × servings × meal-prep batches), and how to add them to a shopping list when asked.
/// </summary>
public static class ShoppingAggregator
{
    /// <summary>Planned meals still to cook: today to Sunday, not eaten, not skipped and not leftovers.</summary>
    public static List<PlannedEntry> PlannedEntries(IReadOnlyDictionary<DateOnly, PlanDay> days, IReadOnlyDictionary<string, MealCatalogItem> catalog, DateOnly today, DateOnly sunday, MealPrefs? prefs = null)
    {
        var result = new List<PlannedEntry>();
        for (var date = today; date <= sunday; date = date.AddDays(1))
        {
            if (!days.TryGetValue(date, out var day)) continue;
            foreach (var slot in DayMath.SlotsFor(prefs))
            {
                if (!day.Slots.TryGetValue(slot, out var entry) || entry.Eaten || entry.Skipped || entry.Leftover) continue;
                if (entry.MealId is null || !catalog.TryGetValue(entry.MealId, out var meal)) continue;
                result.Add(new PlannedEntry(date, slot, entry, meal));
            }
        }
        return result;
    }

    public static List<MergedIngredient> Merge(IEnumerable<PlannedEntry> entries)
    {
        var merged = new Dictionary<string, (string Name, double Qty, string? Unit, string Aisle, int UsedIn, string FirstMeal)>();
        var order = new List<string>();
        foreach (var e in entries)
        {
            var factor = e.Entry.Servings * Math.Max(1, e.Entry.PrepBatches);
            var lines = e.Meal.IngredientLines.Count > 0
                ? e.Meal.IngredientLines.Select(l => (Key: $"{l.Id}|{l.Unit}", l.Name, Qty: l.QtyPerServing * factor, Unit: (string?)l.Unit, l.Aisle))
                : e.Meal.Ingredients.Select(i => i.Trim()).Where(i => i.Length > 0)
                    .Select(i => (Key: "txt:" + i.ToLowerInvariant(), Name: i, Qty: 1.0, Unit: (string?)null, Aisle: ""));
            foreach (var (key, name, qty, unit, aisle) in lines.DistinctBy(l => l.Key))
            {
                if (merged.TryGetValue(key, out var m))
                    merged[key] = m with { Qty = unit is null ? 1 : m.Qty + qty, UsedIn = m.UsedIn + 1 };
                else { merged[key] = (name, qty, unit, aisle, 1, e.Meal.Name); order.Add(key); }
            }
        }
        return order.Select(k => { var m = merged[k]; return new MergedIngredient(k, m.Name, m.Qty, m.Unit, m.Aisle, m.UsedIn, m.FirstMeal); }).ToList();
    }

    /// <summary>The whole number stored on a shopping item: pieces round up, grams and millilitres to the nearest unit.</summary>
    public static int StoredQuantity(MergedIngredient line) =>
        line.Unit == IngredientUnit.Pieces ? (int)Math.Ceiling(line.Quantity - 1e-9) : Math.Max(1, (int)Math.Round(line.Quantity, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Adds planned ingredients to the list only when the user asks (nothing is added on its own). An ingredient already
    /// on the list and not bought is merged into it: with <paramref name="topUp"/> ("Add all" for the week) it is raised
    /// to what the plan needs, so asking twice adds nothing twice; without it (one meal) the meal's amount is added on top.
    /// An item typed by hand with the same name counts as already there.
    /// </summary>
    public static PlanAdd AddFromPlan(IEnumerable<ShoppingItem> existing, IReadOnlyList<MergedIngredient> lines, bool topUp)
    {
        var open = existing.Where(i => !i.IsBought).ToList();
        var add = new List<MergedIngredient>();
        var update = new List<(ShoppingItem, int, int)>();
        foreach (var line in lines)
        {
            var needed = StoredQuantity(line);
            var same = open.FirstOrDefault(i => i.IngredientKey == line.Key);
            if (same is not null)
            {
                var quantity = topUp ? Math.Max(same.Quantity, needed) : same.Quantity + needed;
                var usedIn = topUp ? Math.Max(same.UsedIn, line.UsedIn) : same.UsedIn + line.UsedIn;
                if (quantity != same.Quantity || usedIn != same.UsedIn) update.Add((same, quantity, usedIn));
            }
            else if (!open.Any(i => string.IsNullOrEmpty(i.IngredientKey) && string.Equals(i.Name.Trim(), line.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                add.Add(line);
        }
        return new PlanAdd(add, update);
    }

    /// <summary>"1.2 kg", "750 g", "1.5 l", "3" pieces (the unit word is added by the caller). Null when unmeasured.</summary>
    public static (string Amount, string Unit)? Format(double quantity, string? unit, CultureInfo culture)
    {
        switch (unit)
        {
            case IngredientUnit.Grams when quantity >= 1000:
                return ((quantity / 1000).ToString("0.#", culture), "kg");
            case IngredientUnit.Millilitres when quantity >= 1000:
                return ((quantity / 1000).ToString("0.#", culture), "l");
            case IngredientUnit.Grams or IngredientUnit.Millilitres:
                return (Math.Round(quantity).ToString("0", culture), unit);
            case IngredientUnit.Pieces:
                return (Math.Ceiling(quantity - 1e-9).ToString("0", culture), unit);
            default:
                return null;
        }
    }
}
