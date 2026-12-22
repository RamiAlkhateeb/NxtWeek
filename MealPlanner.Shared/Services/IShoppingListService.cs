using MealPlanner.Shared.Models;
using MealPlanner.Shared.Nutrition;

namespace MealPlanner.Shared.Services;

public sealed record ShoppingItemOptions(int Quantity = 1, string? Unit = null, string? Aisle = null, string? SourceMeal = null, string? IngredientKey = null, int UsedIn = 0);

/// <summary>Whose list a user shops from: their own, or the sync partner's that hosts the shared list.</summary>
public interface IShoppingListOwner
{
    Task<string> GetAsync(string uid);
    /// <summary>Forgets the remembered owner after a sync starts or stops.</summary>
    void Forget(string uid);
}

/// <summary>The shopping list and its items. Stores are managed by <see cref="IShoppingStoreService"/>.</summary>
public interface IShoppingListService
{
    /// <summary>Every store with its items, as stored (the order is not meaningful; see <see cref="ShoppingStores.Ordered"/>).</summary>
    Task<List<ShoppingShop>> GetShopsAsync(string uid);
    /// <summary>Adds an item and remembers who added it (<paramref name="uid"/>).</summary>
    Task<ShoppingItem> AddItemAsync(string uid, string shopId, string name, ShoppingItemOptions? options = null);
    Task UpdateItemAsync(string uid, string shopId, string itemId, string name, int quantity, string? unit);
    Task SetItemBoughtAsync(string uid, string shopId, string itemId, bool isBought);
    /// <summary>Puts items aside for another trip ("Later") or back on the list, in one write.</summary>
    Task SetLaterAsync(string uid, IEnumerable<(string ShopId, string ItemId)> items, bool later);
    /// <summary>Updates the amount of an item the plan made, when the plan changed.</summary>
    Task UpdateAutoItemAsync(string uid, string shopId, string itemId, int quantity, int usedIn, string? sourceMeal);
    Task DeleteItemAsync(string uid, string shopId, string itemId);
    /// <summary>
    /// Removes items in one write. <paramref name="dismiss"/> remembers removed plan items (key → amount the plan
    /// needed). Since 3.17 nothing re-adds plan items, so the app passes none.
    /// </summary>
    Task RemoveItemsAsync(string uid, IEnumerable<(string ShopId, string ItemId)> items, IReadOnlyDictionary<string, int>? dismiss = null);
    /// <summary>
    /// Ticks items as bought: they leave the list, plan items are remembered like a removal (<paramref name="dismiss"/>),
    /// and each purchase is added to the history behind "Buy again" (<paramref name="history"/>, by
    /// <see cref="ShoppingHistory.Key"/>), all in one write. <paramref name="bought"/> keeps the items for "Bought today"
    /// (by item id; null forgets an old one).
    /// </summary>
    Task BuyItemsAsync(string uid, IEnumerable<(string ShopId, string ItemId)> items, IReadOnlyDictionary<string, int> dismiss,
        IReadOnlyDictionary<string, ShoppingHistoryEntry> history, IReadOnlyDictionary<string, BoughtItem?>? bought = null);
    /// <summary>What was bought in the last days, by item id (see <see cref="BoughtToday"/>).</summary>
    Task<Dictionary<string, BoughtItem>> GetBoughtAsync(string uid);
    /// <summary>What the household bought before, by <see cref="ShoppingHistory.Key"/>.</summary>
    Task<Dictionary<string, ShoppingHistoryEntry>> GetHistoryAsync(string uid);
    /// <summary>Takes a thing out of the "Buy again" suggestions (it comes back when it is bought again).</summary>
    Task HideSuggestionAsync(string uid, string historyKey, string name);
    /// <summary>Empties the whole list in one write (the stores stay), remembering the plan items as removed.</summary>
    Task ClearAsync(string uid, IReadOnlyDictionary<string, int> dismiss);
    /// <summary>Plan items removed before 3.17 (by ingredient key, with the amount needed then); no longer read by the app.</summary>
    Task<Dictionary<string, int>> GetDismissedAsync(string uid);
    /// <summary>
    /// Puts removed or bought items back where they were (Undo, "Put back"), forgetting their dismissals and purchases and
    /// putting the history back as it was (a null entry is deleted), in one write.
    /// </summary>
    Task RestoreItemsAsync(string uid, IEnumerable<(string ShopId, ShoppingItem Item)> items, IEnumerable<string> undismiss,
        IReadOnlyDictionary<string, ShoppingHistoryEntry?>? history = null);
    /// <summary>Forgets removals that no longer apply.</summary>
    Task UndismissAsync(string uid, IEnumerable<string> keys);
}

/// <summary>The stores on the list: adding, renaming and deleting them, which store an item goes to, and their logos.</summary>
public interface IShoppingStoreService
{
    Task<ShoppingShop> AddShopAsync(string uid, string name);
    /// <summary>The default store, made with <paramref name="defaultName"/> when the list has no store yet.</summary>
    Task<ShoppingShop> GetOrAddDefaultAsync(string uid, string defaultName);
    Task RenameShopAsync(string uid, string shopId, string name);
    /// <summary>Deletes a store, moving its items to another in the same write.</summary>
    Task DeleteShopAsync(string uid, string shopId, string moveItemsTo);
    /// <summary>Moves an item to another store in one write and remembers that store for it.</summary>
    Task MoveItemAsync(string uid, string fromShopId, string toShopId, ShoppingItem item);
    /// <summary>Which store each item goes to (by <see cref="StoreRoute.Key(ShoppingItem)"/>), remembered when an item is moved.</summary>
    Task<Dictionary<string, string>> GetStoreRoutesAsync(string uid);
    /// <summary>Saves the store's picture; null forgets it so it is looked up again (after a rename).</summary>
    Task SetLookAsync(string uid, string shopId, StoreLook? look);
}

/// <summary>The key an item's store is remembered under: its ingredient key for plan items, else its name.</summary>
public static class StoreRoute
{
    public static string Key(ShoppingItem item) => Key(item.IngredientKey, item.Name);

    public static string Key(string? ingredientKey, string name)
    {
        var raw = string.IsNullOrEmpty(ingredientKey) ? "txt:" + name.Trim().ToLowerInvariant() : ingredientKey;
        // Firebase keys cannot hold . # $ [ ] or /.
        return string.Concat(raw.Select(c => c is '.' or '#' or '$' or '[' or ']' or '/' ? '_' : c));
    }
}
