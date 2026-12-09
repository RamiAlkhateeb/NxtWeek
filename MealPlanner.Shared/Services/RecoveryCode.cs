using System.Security.Cryptography;
using System.Text;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Recovery codes (pure, tested): the one way to open an account on a new device. A code is shown once when it is
/// made; only its hash is stored, at <c>recovery/{key}/hash</c>, which nobody can read. To recover, a device writes the
/// hash it computed into <c>members/{key}/{uid}</c> and the rules accept the write only when it matches. See
/// docs/security.md.
/// </summary>
public static class RecoveryCode
{
    /// <summary>Crockford's base32: no I, L, O or U, so a code read aloud or typed by hand is hard to get wrong.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>20 characters of 5 bits: 100 random bits, far beyond guessing.</summary>
    public const int Length = 20;

    private const int GroupSize = 4;

    /// <summary>A new code, grouped for reading: <c>7K2M-QX9D-…</c>.</summary>
    public static string Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Format(new string(chars));
    }

    /// <summary>Groups a normalized code in fours with dashes.</summary>
    public static string Format(string normalized) =>
        string.Join('-', Enumerable.Range(0, (normalized.Length + GroupSize - 1) / GroupSize)
            .Select(i => normalized.Substring(i * GroupSize, Math.Min(GroupSize, normalized.Length - i * GroupSize))));

    /// <summary>
    /// The code as typed, upper-cased and without spaces or dashes, with the letters that look like digits read as
    /// those digits (O → 0, I and L → 1). Null when it cannot be a code.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var builder = new StringBuilder(Length);
        foreach (var raw in input.Trim().ToUpperInvariant())
        {
            if (raw is '-' or ' ' or ' ' or '\t') continue;
            var c = raw switch { 'O' => '0', 'I' or 'L' => '1', _ => raw };
            if (Alphabet.IndexOf(c) < 0) return null;
            builder.Append(c);
        }
        return builder.Length == Length ? builder.ToString() : null;
    }

    /// <summary>
    /// What is stored and compared: lowercase hex SHA-256 of the account key and the normalized code, so the same code
    /// on two accounts never gives the same hash. Null when <paramref name="code"/> is not a valid code.
    /// </summary>
    public static string? Hash(string key, string? code)
    {
        var normalized = Normalize(code);
        if (normalized is null || string.IsNullOrWhiteSpace(key)) return null;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"makdous-recovery-v1:{key}:{normalized}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// The one multi-path write that joins a device to an account with a code: the device's member entry carries the
    /// hash (the rules compare it with the stored one) and the device points <c>authKeys</c> at the key. Keys inside a
    /// request body are not URL-escaped.
    /// </summary>
    public static Dictionary<string, object?> ClaimPatch(string key, string uid, string hash) => new()
    {
        [$"members/{key}/{uid}"] = hash,
        [$"authKeys/{uid}"] = key
    };

    /// <summary>
    /// Which key a recovery is for: an e-mail becomes its sanitized key (older accounts are keyed by it); anything
    /// else is a username, looked up in <c>usernames/</c>. Null when the input cannot be either.
    /// </summary>
    public static RecoveryTarget? Target(string? input)
    {
        var value = input?.Trim() ?? "";
        if (value.Length == 0) return null;
        if (value.Contains('@') && !value.StartsWith('@')) return value.Length > 3 && !value.EndsWith('@')
            ? new RecoveryTarget(RecoveryTargetKind.Email, EmailUtils.Sanitize(value))
            : null;
        var name = value.TrimStart('@').ToLowerInvariant();
        return name.Length is >= 3 and <= 20 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? new RecoveryTarget(RecoveryTargetKind.Username, name)
            : null;
    }
}

public enum RecoveryTargetKind { Username, Email }

/// <param name="Value">For a username, the normalized name; for an e-mail, the account key itself.</param>
public sealed record RecoveryTarget(RecoveryTargetKind Kind, string Value);
