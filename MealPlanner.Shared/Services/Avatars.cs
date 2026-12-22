namespace MealPlanner.Shared.Services;

/// <summary>
/// The pictures a user can have beside their name. <c>users/{key}/avatar</c> holds one short text: the id of a drawn
/// avatar (img/avatars/{id}.svg) or <c>photo:{when}</c>, which says the user's own photo is at
/// <c>users/{key}/avatarPhoto</c>. Nothing, or an id this version does not know, shows the first letter of the name.
/// </summary>
public static class Avatars
{
    private const string PhotoPrefix = "photo:";
    /// <summary>Edge of a saved photo in pixels: a small square, since every friend loads it.</summary>
    public const int PhotoSize = 256;
    private const int MaxPhotoChars = 200_000;

    public static readonly IReadOnlyList<string> All =
    [
        "hijab-teal", "beard", "long-hair", "short-hair", "hijab-rose", "keffiyeh", "curly-hair", "fade", "bun-glasses", "cap", "grandma", "grandpa",
        "pomegranate", "lemon", "olives", "eggplant", "avocado", "strawberry", "watermelon", "coffee"
    ];

    public static bool IsPhoto(string? avatar) => avatar?.StartsWith(PhotoPrefix, StringComparison.Ordinal) == true;

    /// <summary>A new value for every photo, so a changed photo is read again where the old one was remembered.</summary>
    public static string NewPhoto(DateTimeOffset now) => PhotoPrefix + now.ToUnixTimeMilliseconds();

    /// <summary>The drawing for an avatar id; null for a photo, nothing, or an unknown id.</summary>
    public static string? Url(string? avatar) => avatar is not null && All.Contains(avatar) ? $"img/avatars/{avatar}.svg" : null;

    /// <summary>
    /// A photo comes from another user, so only an embedded JPEG of a sensible size is ever shown: never a web
    /// address, which would tell its owner who looked.
    /// </summary>
    public static bool IsSafePhoto(string? photo) =>
        photo is { Length: > 30 and <= MaxPhotoChars } && photo.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal);

    public static string Initial(string? name) => string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[0].ToString().ToUpperInvariant();
}
