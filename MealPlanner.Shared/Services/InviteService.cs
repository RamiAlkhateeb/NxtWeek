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
    public async Task<string?> GetCodeAsync(string uid) =>
        await db.GetAsync<InviteCode>(Path(uid)) is { Code.Length: > 0 } known && DateTime.UtcNow - known.CreatedAtUtc < InviteLink.Valid / 2
            ? known.Code : null;

    public Task SaveCodeAsync(string uid, string code) => db.PutAsync(Path(uid), new InviteCode { Code = code, CreatedAtUtc = DateTime.UtcNow });

    public async Task<Invite> OpenAsync(string uid, string username, string? code)
    {
        var inviterTask = users.GetNamedProfileAsync(username);
        var mineTask = users.GetProfileAsync(uid);
        await Task.WhenAll(inviterTask, mineTask);
        var inviter = await inviterTask;
        var accepted = inviter is not null && !string.IsNullOrEmpty(code)
                       && InviteLink.Accepts(await db.GetAsync<InviteCode>(Path(inviter.Uid)), code, DateTime.UtcNow);
        return new(InviteLink.StateOf(uid, await mineTask, inviter, accepted), inviter?.Uid ?? username, inviter?.Avatar);
    }

    public async Task<InviteState> AcceptAsync(string uid, string username, string? code)
    {
        // Read again: a request or a friendship may have come meanwhile.
        var invite = await OpenAsync(uid, username, code);
        switch (invite.State)
        {
            case InviteState.Ready:
                await users.BecomeFriendsAsync(uid, invite.Username);
                return InviteState.Friends;
            case InviteState.Ask:
                await users.SendFriendRequestAsync(uid, invite.Username);
                return InviteState.Asked;
            default:
                return invite.State;
        }
    }
}
