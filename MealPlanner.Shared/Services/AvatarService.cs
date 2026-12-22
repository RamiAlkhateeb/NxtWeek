namespace MealPlanner.Shared.Services;

/// <summary>Reads and saves the picture beside a user's name (see <see cref="Avatars"/>).</summary>
public interface IAvatarService
{
    /// <summary>Which avatar a user has, for people whose profile is not read (a friend request). Null when none or unknown.</summary>
    Task<string?> GetAsync(string userKey);
    /// <summary>The photo behind a <c>photo:</c> value, remembered for the session. Null when it cannot be read.</summary>
    Task<string?> GetPhotoAsync(string userKey, string avatar);
    /// <summary>Saves a drawn avatar, or none, and deletes a photo stored before.</summary>
    Task SetAsync(string userKey, string? avatar);
    /// <summary>Saves a photo (an embedded JPEG) and returns the new avatar value.</summary>
    Task<string> SetPhotoAsync(string userKey, string photo);
}

public sealed class AvatarService(FirebaseRest db) : IAvatarService
{
    private readonly Dictionary<string, Task<string?>> photos = new();

    private static string Path(string userKey) => $"users/{FirebaseRest.Key(userKey)}";

    public async Task<string?> GetAsync(string userKey)
    {
        try { return await db.GetAsync<string>($"{Path(userKey)}/avatar"); }
        catch { return null; } // the first letter is shown instead
    }

    public async Task<string?> GetPhotoAsync(string userKey, string avatar)
    {
        var key = $"{userKey}\n{avatar}";
        if (!photos.TryGetValue(key, out var reading)) photos[key] = reading = ReadAsync(userKey);
        var photo = await reading;
        if (photo is null) photos.Remove(key); // offline: try again next time
        return photo;
    }

    private async Task<string?> ReadAsync(string userKey)
    {
        try
        {
            var photo = await db.GetAsync<string>($"{Path(userKey)}/avatarPhoto");
            return Avatars.IsSafePhoto(photo) ? photo : null;
        }
        catch { return null; }
    }

    public Task SetAsync(string userKey, string? avatar) =>
        db.PatchAsync(Path(userKey), new Dictionary<string, object?> { ["avatar"] = avatar, ["avatarPhoto"] = null });

    public async Task<string> SetPhotoAsync(string userKey, string photo)
    {
        if (!Avatars.IsSafePhoto(photo)) throw new ArgumentException("Not an embedded JPEG.", nameof(photo));
        var avatar = Avatars.NewPhoto(DateTimeOffset.UtcNow);
        // The photo first, on its own path: photos are never queued for later, so without a connection this fails
        // here and the avatar shown before stays.
        await db.PutAsync($"{Path(userKey)}/avatarPhoto", photo);
        await db.PutAsync($"{Path(userKey)}/avatar", avatar);
        photos[$"{userKey}\n{avatar}"] = Task.FromResult<string?>(photo);
        return avatar;
    }
}
