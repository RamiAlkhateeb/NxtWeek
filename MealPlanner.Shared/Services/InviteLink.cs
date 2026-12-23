using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>The code in a person's invite link (users/{key}/invite). It says the link really came from them.</summary>
public sealed class InviteCode
{
    public string Code { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>When the code runs out, in milliseconds since 1970, which is what the database rules compare; 0 in codes from before 4.5.</summary>
    public long Expires { get; set; }

    public static InviteCode Make(string code, DateTime createdAtUtc) =>
        new() { Code = code, CreatedAtUtc = createdAtUtc, Expires = new DateTimeOffset(DateTime.SpecifyKind(createdAtUtc + InviteLink.Valid, DateTimeKind.Utc)).ToUnixTimeMilliseconds() };
}

/// <summary>What opening an invite link leads to.</summary>
public enum InviteState
{
    /// <summary>The link's code is theirs (or they already asked me): saying yes makes us friends at once.</summary>
    Ready,
    /// <summary>The code is missing, old or wrong: saying yes sends them a friend request.</summary>
    Ask,
    /// <summary>I already sent them a request.</summary>
    Asked,
    Friends,
    /// <summary>My own link.</summary>
    Own,
    /// <summary>Nobody has that name (any more).</summary>
    Unknown
}

/// <summary>
/// The link that invites a friend: <c>{site}/invite/{username}?c={code}&amp;l={language}</c>. Pure and tested; reading and
/// answering invites is <see cref="IInviteService"/>.
/// </summary>
public static partial class InviteLink
{
    /// <summary>How long a link makes friends at once; after that it still opens, but only sends a request.</summary>
    public static readonly TimeSpan Valid = TimeSpan.FromDays(30);

    /// <summary>The language is used only by a phone that has not chosen one yet.</summary>
    public static string Build(string site, string username, string code, string language) =>
        $"{site.TrimEnd('/')}/invite/{Uri.EscapeDataString(username)}?c={Uri.EscapeDataString(code)}&l={language}";

    /// <summary>The invite in an address or in a pasted message; null when there is none.</summary>
    public static (string Username, string? Code, string? Language)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || Pattern().Match(text) is not { Success: true } m) return null;
        string? Value(string name)
        {
            foreach (var part in m.Groups["q"].Value.Split('&'))
                if (part.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase) && part.Length > name.Length + 1) return part[(name.Length + 1)..];
            return null;
        }
        return (m.Groups["u"].Value.ToLowerInvariant(), Value("c"), Value("l")?.ToLowerInvariant());
    }

    // A username is 3 to 20 letters, digits or _; codes and languages are letters and digits.
    [GeneratedRegex(@"(?:^|/)invite/(?<u>[A-Za-z0-9_]{3,20})/?(?![A-Za-z0-9_/%])(?:\?(?<q>[A-Za-z0-9_=&]*))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static bool IsUsername(string? value) => value is not null && UsernamePattern().IsMatch(value);

    [GeneratedRegex(@"^[a-z0-9_]{3,20}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    public static string NewCode() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12);

    /// <summary>True when <paramref name="code"/> is the one in the inviter's account and not too old.</summary>
    public static bool Accepts(InviteCode? stored, string? code, DateTime nowUtc) =>
        stored is { Code.Length: > 0 } && string.Equals(stored.Code, code, StringComparison.Ordinal) && nowUtc - stored.CreatedAtUtc < Valid;

    /// <param name="inviter">The key of the person who sent the link; null when nobody has that name.</param>
    /// <param name="codeAccepted">The link has a code, and nothing says it is old or wrong (the database has the last word).</param>
    public static InviteState StateOf(string me, UserProfile? mine, string? inviter, bool codeAccepted)
    {
        bool Has(IEnumerable<string>? keys) => keys?.Contains(inviter, StringComparer.OrdinalIgnoreCase) == true;
        if (string.IsNullOrWhiteSpace(inviter)) return InviteState.Unknown;
        if (string.Equals(inviter, me, StringComparison.OrdinalIgnoreCase)) return InviteState.Own;
        if (Has(mine?.FriendIds)) return InviteState.Friends;
        if (codeAccepted || Has(mine?.IncomingFriendRequests?.Keys)) return InviteState.Ready;
        return Has(mine?.OutgoingFriendRequestIds) ? InviteState.Asked : InviteState.Ask;
    }
}
