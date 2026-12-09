using System.Collections.Generic;

namespace MealPlanner.Shared.Models;

public class UserProfile
{
    public string Uid { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string AuthUid { get; set; } = string.Empty;
    public string SyncEmail { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> SelectedMealIds { get; set; } = new();
    public List<string> FavoriteMealIds { get; set; } = new();
    public Dictionary<string, ShoppingShop> Shopping { get; set; } = new();
    public List<string> FriendIds { get; set; } = new();
    // The same friends as a map (users/{key}/friendKeys/{friendKey}: true): the security rules read it to decide who
    // may see this user's week. Kept in step with FriendIds by IUserService.ReconcileFriendsAsync.
    public Dictionary<string, bool> FriendKeys { get; set; } = new();
    public Dictionary<string, FriendRequest> IncomingFriendRequests { get; set; } = new();
    public List<string> OutgoingFriendRequestIds { get; set; } = new();
    // True once a first-time visitor's current week has been auto-generated so the
    // app never overwrites a deliberately-emptied week with random meals again.
    public bool FirstWeekAutoFilled { get; set; }
    // Friends may see this user's daily calories and protein (never weight). Off by default.
    public bool ShareNutrition { get; set; }
}
