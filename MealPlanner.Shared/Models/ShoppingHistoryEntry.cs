namespace MealPlanner.Shared.Models;

/// <summary>
/// One thing the household buys, remembered when an item is ticked as bought (users/{owner}/shoppingHistory/{key}).
/// It feeds the "Buy again" suggestions on Shopping.
/// </summary>
public sealed class ShoppingHistoryEntry
{
    public string Name { get; set; } = "";
    /// <summary>How many times it was bought.</summary>
    public int Count { get; set; }
    public DateTime FirstUtc { get; set; }
    public DateTime LastUtc { get; set; }
    /// <summary>The amount bought last time, used when it is added again from a suggestion.</summary>
    public int Quantity { get; set; } = 1;
    public string? Unit { get; set; }
    public string? Aisle { get; set; }
    /// <summary>Taken out of the suggestions by the user; buying it again brings it back.</summary>
    public bool Hidden { get; set; }
}
