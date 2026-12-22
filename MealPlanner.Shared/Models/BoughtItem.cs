namespace MealPlanner.Shared.Models;

/// <summary>
/// An item bought in the last days (users/{owner}/shoppingBought/{itemId}), kept whole so that a wrong tick can be put
/// back after Undo has gone: "Bought today" on Shopping. Older ones are deleted by the next purchase.
/// </summary>
public sealed class BoughtItem
{
    public string ShopId { get; set; } = "";
    public ShoppingItem Item { get; set; } = new();
    public DateTime BoughtAtUtc { get; set; }
    /// <summary>Who ticked it (a key under users/), of the two people sharing a list.</summary>
    public string? By { get; set; }
    /// <summary>What "Buy again" knew about it before this purchase; null when it was the first.</summary>
    public ShoppingHistoryEntry? Before { get; set; }
}
