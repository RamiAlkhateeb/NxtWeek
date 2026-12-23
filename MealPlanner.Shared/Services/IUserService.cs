using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

public interface IUserService
{
    /// <summary>My own profile. Other people's cannot be read (see <see cref="GetFriendAsync"/>).</summary>
    Task<UserProfile?> GetProfileAsync(string uid);
    /// <summary>What a friend's account shows me: name, picture and whether they share nutrition. Never null; bare when it shows nothing.</summary>
    Task<UserProfile> GetFriendAsync(string key);
    /// <summary>Moves the friend lists of versions before 4.5 into the maps the database rules look at.</summary>
    Task MoveOldFriendListsAsync(UserProfile profile);
    Task CreateProfileAsync(UserProfile profile);
    Task SaveFavoriteMealsAsync(string uid, List<string> mealIds);
    Task ToggleFavoriteMealAsync(string uid, string mealId);
    Task<bool> HasAnyPlanEntryAsync(string uid);
    Task<List<UserProfile>> GetRegisteredUsersAsync(string excludeUid);
    /// <summary>True when an account has anything of its own in it: a name, planned days or a shopping list.</summary>
    Task<bool> HasPlanAsync(string uid);
    /// <summary>True when somebody has this username.</summary>
    Task<bool> ExistsAsync(string username);
    Task<bool> IsUsernameAvailableAsync(string username, string currentUid);
    Task<string> RenameUserAsync(string currentUid, string requestedUsername);
    Task SendFriendRequestAsync(string senderUid, string recipientUid);
    Task AcceptFriendRequestAsync(string uid, string senderUid);
    /// <summary>
    /// Makes two people friends at once, dropping any request waiting between them, in one write. The database allows it
    /// when they asked me or <paramref name="inviteCode"/> is the code of their invite link; false when it does not.
    /// </summary>
    Task<bool> BecomeFriendsAsync(string uid, string friendUid, string? inviteCode);
    Task DeclineFriendRequestAsync(string uid, string senderUid);
    /// <summary>Opt in or out of showing friends daily calories and protein.</summary>
    Task SetShareNutritionAsync(string uid, bool share);
    /// <summary>The protein-challenge count, published only while sharing nutrition (users/{key}/shareStats).</summary>
    Task PublishShareStatsAsync(string uid, ShareStats stats);
    Task<ShareStats?> GetShareStatsAsync(string uid);
}
