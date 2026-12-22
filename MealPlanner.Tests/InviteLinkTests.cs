using MealPlanner.Shared.Models;
using MealPlanner.Shared.Services;
using Xunit;

namespace MealPlanner.Tests;

public class InviteLinkTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_link_reads_back_as_it_was_built_also_inside_a_message()
    {
        var link = InviteLink.Build("https://app.example/", "lena_1", "abc234", "de");
        Assert.Equal("https://app.example/invite/lena_1?c=abc234&l=de", link);
        Assert.Equal(("lena_1", "abc234", "de"), InviteLink.Parse(link));
        Assert.Equal(("lena_1", "abc234", "de"), InviteLink.Parse($"دعوة من lena_1:\n{link}\nشكراً"));
    }

    [Theory]
    [InlineData("https://app.example/invite/Lena_1", "lena_1", null)]
    [InlineData("invite/lena_1/", "lena_1", null)]
    [InlineData("https://app.example/invite/lena_1?l=ar&c=xyz.", "lena_1", "xyz")]
    [InlineData("https://app.example/invite/lena_1?c=", "lena_1", null)]
    [InlineData("https://app.example/invite/lena_1. See you", "lena_1", null)]
    public void Reads_other_forms(string text, string username, string? code)
    {
        var invite = InviteLink.Parse(text);
        Assert.Equal((username, code), (invite!.Value.Username, invite.Value.Code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("lena_1")]
    [InlineData("https://app.example/friends")]
    [InlineData("https://app.example/invite/ab")]
    [InlineData("https://app.example/invite/this_name_is_much_too_long_to_be_one")]
    [InlineData("https://app.example/invite/lena/settings")]
    [InlineData("https://app.example/invite/%3Cb%3E")]
    public void Everything_else_is_no_invite(string? text) => Assert.Null(InviteLink.Parse(text));

    [Theory]
    [InlineData("lena_1", true)]
    [InlineData("Lena", false)]
    [InlineData("ab", false)]
    [InlineData("a/b", false)]
    [InlineData("a.b.c", false)]
    [InlineData("abc\n", false)]
    [InlineData(null, false)]
    public void Usernames(string? name, bool valid) => Assert.Equal(valid, InviteLink.IsUsername(name));

    [Fact]
    public void Codes_differ_and_fit_a_link()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => InviteLink.NewCode()).ToHashSet();
        Assert.Equal(200, codes.Count);
        Assert.All(codes, c => Assert.Matches("^[a-z0-9]{12}$", c));
    }

    [Fact]
    public void A_code_works_for_thirty_days()
    {
        var stored = new InviteCode { Code = "abc", CreatedAtUtc = Now };
        Assert.True(InviteLink.Accepts(stored, "abc", Now.AddDays(29)));
        Assert.False(InviteLink.Accepts(stored, "abc", Now.AddDays(31)));
        Assert.False(InviteLink.Accepts(stored, "ABC", Now));
        Assert.False(InviteLink.Accepts(stored, null, Now));
        Assert.False(InviteLink.Accepts(null, "abc", Now));
        Assert.False(InviteLink.Accepts(new InviteCode(), "", Now));
    }

    private static UserProfile P(string key, params string[] friends) => new() { Uid = key, Username = key, FriendIds = [.. friends] };
    private static UserProfile AskedBy(UserProfile p, string sender) { p.IncomingFriendRequests = new() { [sender] = new() }; return p; }

    [Fact]
    public void What_an_invite_leads_to()
    {
        InviteState S(UserProfile? mine, UserProfile? inviter, bool code = false) => InviteLink.StateOf("me", mine, inviter, code);
        Assert.Equal(InviteState.Ready, S(null, P("lena"), code: true));
        Assert.Equal(InviteState.Ask, S(P("me"), P("lena")));
        Assert.Equal(InviteState.Ready, S(AskedBy(P("me"), "lena"), P("lena")));
        Assert.Equal(InviteState.Asked, S(P("me"), AskedBy(P("lena"), "me")));
        Assert.Equal(InviteState.Ready, S(P("me"), AskedBy(P("lena"), "me"), code: true));
        Assert.Equal(InviteState.Friends, S(P("me", "lena"), P("lena"), code: true));
        Assert.Equal(InviteState.Friends, S(P("me"), P("lena", "me")));
        Assert.Equal(InviteState.Own, S(P("me"), P("me"), code: true));
        Assert.Equal(InviteState.Unknown, S(P("me"), null, code: true));
        Assert.Equal(InviteState.Unknown, S(P("me"), new UserProfile { Uid = "guest_1" }, code: true));
    }
}
