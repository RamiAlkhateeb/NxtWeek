using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

public interface IUserService
{
    Task<UserProfile?> GetProfileAsync(string uid);
    Task CreateProfileAsync(UserProfile profile);
    Task SaveFavoriteMealsAsync(string uid, List<string> mealIds);
    Task ToggleFavoriteMealAsync(string uid, string mealId);
    Task<bool> HasAnyPlanEntryAsync(string uid);
    Task<List<UserProfile>> GetRegisteredUsersAsync(string excludeUid);
    Task<UserProfile?> GetNamedProfileAsync(string username);
    Task<bool> IsUsernameAvailableAsync(string username, string currentUid);
    Task<string> RenameUserAsync(string currentUid, string requestedUsername);
    Task<string?> GetDataKeyForAuthUidAsync(string authUid);
    Task LinkAuthAccountAsync(string userKey, string authUid, string email);
    Task SendFriendRequestAsync(string senderUid, string recipientUid);
    Task AcceptFriendRequestAsync(string uid, string senderUid);
    /// <summary>Makes two people friends at once (an accepted invite link), dropping any request waiting between them, in one write.</summary>
    Task BecomeFriendsAsync(string uid, string friendUid);
    Task DeclineFriendRequestAsync(string uid, string senderUid);
    /// <summary>Opt in or out of showing friends daily calories and protein.</summary>
    Task SetShareNutritionAsync(string uid, bool share);
    /// <summary>The protein-challenge count, published only while sharing nutrition (users/{key}/shareStats).</summary>
    Task PublishShareStatsAsync(string uid, ShareStats stats);
    Task<ShareStats?> GetShareStatsAsync(string uid);
    /// <summary>True when something is stored under users/{key} (an existing account).</summary>
    Task<bool> HasDataAsync(string key);

}
