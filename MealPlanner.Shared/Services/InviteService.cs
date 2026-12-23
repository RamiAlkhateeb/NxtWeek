using System.Net;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>An opened invite: whose it is, and what saying yes would do.</summary>
public sealed record Invite(InviteState State, string Username, string? Avatar);

/// <summary>Inviting a friend by link, and answering such a link (see <see cref="InviteLink"/>).</summary>
public interface IInviteService
{
    /// <summary>
    /// The code of the link I sent before, to send the same one again; null when a new one is due
    /// (<see cref="InviteLink.NewCode"/>, saved with <see cref="SaveCodeAsync"/>).
    /// </summary>
    Task<string?> GetCodeAsync(string uid);
    Task SaveCodeAsync(string uid, string code);
    Task<Invite> OpenAsync(string uid, string username, string? code);
    /// <summary>
    /// Says yes: friends at once when the invite is <see cref="InviteState.Ready"/>, a friend request when it is
    /// <see cref="InviteState.Ask"/>. Returns the state it leads to.
    /// </summary>
    Task<InviteState> AcceptAsync(string uid, string username, string? code);
}

public sealed class InviteService(FirebaseRest db, IUserService users) : IInviteService
{
    private static string Path(string key) => $"users/{FirebaseRest.Key(key)}/invite";

    // A link sent just before its code runs out should still work when it is read: a new code is due halfway.
    public async Task<string?> GetCodeAsync(string uid)
    {
        if (await db.GetAsync<InviteCode>(Path(uid)) is not { Code.Length: > 0 } known || DateTime.UtcNow - known.CreatedAtUtc >= InviteLink.Valid / 2) return null;
        // A code from before 4.5 does not say when it runs out in the way the database rules need it.
        if (known.Expires == 0) await db.TryPutAsync(Path(uid), InviteCode.Make(known.Code, known.CreatedAtUtc));
        return known.Code;
    }

    public Task SaveCodeAsync(string uid, string code) => db.PutAsync(Path(uid), InviteCode.Make(code, DateTime.UtcNow));

    public async Task<Invite> OpenAsync(string uid, string username, string? code)
    {
        var existsTask = users.ExistsAsync(username);
        var mineTask = users.GetProfileAsync(uid);
        await Task.WhenAll(existsTask, mineTask);
        if (!await existsTask) return new(InviteState.Unknown, username, null);
        var friendTask = users.GetFriendAsync(username);
        var state = InviteLink.StateOf(uid, await mineTask, username, await MayWorkAsync(username, code));
        return new(state, username, (await friendTask).Avatar);
    }

    // The database checks the code itself when it is used. It shows it to nobody but its owner, unless it is not protected yet.
    private async Task<bool> MayWorkAsync(string username, string? code)
    {
        if (string.IsNullOrEmpty(code)) return false;
        try { return InviteLink.Accepts(await db.GetAsync<InviteCode>(Path(username)), code, DateTime.UtcNow); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { return true; }
    }

    public async Task<InviteState> AcceptAsync(string uid, string username, string? code)
    {
        // Read again: a request or a friendship may have come meanwhile.
        var invite = await OpenAsync(uid, username, code);
        if (invite.State is InviteState.Ready)
        {
            // They asked me, or the code does it; an old code is turned down and becomes a normal request.
            if (await users.BecomeFriendsAsync(uid, username, null) || (code is not null && await users.BecomeFriendsAsync(uid, username, code))) return InviteState.Friends;
        }
        else if (invite.State is not InviteState.Ask) return invite.State;
        await users.SendFriendRequestAsync(uid, username);
        return InviteState.Asked;
    }
}
