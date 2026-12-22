using MealPlanner.Shared.Nutrition;

namespace MealPlanner.Shared.Services;

/// <summary>Hearts friends give to each other's meals: users/{owner}/hearts/{yyyy-MM-dd}/{mealId}/{from}, the time it was sent.</summary>
public interface IHeartService
{
    Task<List<MealHeart>> GetAsync(string owner, DateOnly from, DateOnly to);
    /// <summary>Gives a meal of <paramref name="owner"/>'s day a heart, or takes it back.</summary>
    Task SetAsync(string owner, DateOnly date, string mealId, string from, bool on);
}

public sealed class HeartService(FirebaseRest db) : IHeartService
{
    public static string Path(string owner) => $"users/{FirebaseRest.Key(owner)}/hearts";

    public async Task<List<MealHeart>> GetAsync(string owner, DateOnly from, DateOnly to) =>
        Hearts.Read(await db.GetAsync<Dictionary<string, Dictionary<string, Dictionary<string, DateTime>>>>(Path(owner),
            $"orderBy=%22$key%22&startAt=%22{from:yyyy-MM-dd}%22&endAt=%22{to:yyyy-MM-dd}%22"));

    public Task SetAsync(string owner, DateOnly date, string mealId, string from, bool on)
    {
        var path = $"{Path(owner)}/{date:yyyy-MM-dd}/{FirebaseRest.Key(mealId)}/{FirebaseRest.Key(from)}";
        return on ? db.PutAsync(path, DateTime.UtcNow) : db.DeleteAsync(path);
    }
}
