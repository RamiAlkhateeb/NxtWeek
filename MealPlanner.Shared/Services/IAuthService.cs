using System.Threading.Tasks;

namespace MealPlanner.Shared.Services;

/// <summary>Whose account this phone uses, and the key that proves it (see <see cref="AccountSession"/>).</summary>
public interface IAuthService
{
    ValueTask<AuthUser?> GetCurrentUserAsync();
    /// <summary>The Firebase account behind it, which stays the same under a new username. Null while there is none.</summary>
    string? Uid { get; }
    /// <summary>The key to send along to a service that reads the database for this user; null when there is none.</summary>
    Task<string?> GetTokenAsync();
    /// <summary>The account got another name (a username was chosen); it stays the same account.</summary>
    ValueTask SetActiveDataKeyAsync(string dataKey);
    /// <summary>
    /// True once the database only lets the owner and friends in (<c>database.rules.json</c> is published). The chat
    /// waits for it: before, anybody could read what two friends write to each other.
    /// </summary>
    Task<bool> IsDatabaseProtectedAsync();
}

public sealed class AuthUser
{
    /// <summary>The key of the account in the database: "guest_…" or the username.</summary>
    public string Uid { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    /// <summary>No e-mail: the account lives on this phone only, and health data is not saved.</summary>
    public bool IsGuest { get; init; }
}
