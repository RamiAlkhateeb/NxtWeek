using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;
using MealPlanner.Shared.Offline;
using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

public class AccountSessionTests
{
    private readonly FakeCloud cloud = new();
    private readonly FakeStorage phone = new();

    private AccountSession Start(FakeStorage? on = null) => new(cloud.Client(), FakeCloud.Options, on ?? phone);
    private HttpClient App(AccountSession session) => new(new AuthHandler(session, FakeCloud.Options) { InnerHandler = new Pass(cloud) });

    // The whole way of a request, as Program.cs builds it.
    private OfflineHandler Outbox(AccountSession session, FakeStorage? on = null) =>
        new(on ?? phone, FakeCloud.Options, new OfflineState()) { InnerHandler = new AuthHandler(session, FakeCloud.Options) { InnerHandler = new Pass(cloud) } };

    private static StringContent Json(string text) => new(text, System.Text.Encoding.UTF8, "application/json");

    private sealed class Pass(FakeCloud cloud) : DelegatingHandler(cloud) { protected override void Dispose(bool disposing) { } }

    private static FakeStorage Phone(params (string Key, string Value)[] items)
    {
        var storage = new FakeStorage();
        foreach (var (key, value) in items) storage.Items["nxtweek." + key] = value;
        return storage;
    }

    private void SetStored(FakeStorage on, string name, JsonNode? value)
    {
        var stored = JsonNode.Parse(on.Items[AccountSession.StorageKey])!.AsObject();
        stored[name] = value;
        on.Items[AccountSession.StorageKey] = stored.ToJsonString();
    }

    [Fact]
    public async Task A_new_phone_gets_an_account_of_its_own_without_asking()
    {
        var session = Start();
        var user = await session.GetCurrentUserAsync();
        await session.EnsureAsync();
        Assert.Matches("^guest_[0-9a-f]{32}$", user!.Uid);
        Assert.True(user.IsGuest);
        Assert.Equal(AccountState.Ready, session.State);
        Assert.Equal(session.Uid, (string?)cloud.At($"owners/{user.Uid}"));
        Assert.Equal(user.Uid, (string?)cloud.At($"authUsers/{session.Uid}"));
        // The next start needs nothing from the network for it.
        var before = cloud.Seen.Count(s => s.Url.Contains("signUp"));
        var again = Start();
        Assert.Equal(user.Uid, (await again.GetCurrentUserAsync())!.Uid);
        Assert.Equal(AccountState.Ready, again.State);
        await again.EnsureAsync();
        Assert.Equal(before, cloud.Seen.Count(s => s.Url.Contains("signUp")));
    }

    [Fact]
    public async Task The_account_already_on_the_phone_is_claimed_once_and_the_second_phone_is_told()
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        phone.Items["nxtweek.guestId"] = "guest_old";
        await Start().EnsureAsync();
        Assert.NotNull(cloud.At("owners/sara"));

        var second = Start(Phone(("activeUserKey", "sara")));
        await second.EnsureAsync();
        Assert.Equal(AccountState.Taken, second.State);
        Assert.False(second.MustSignIn); // until the rules are in place everything still works there
        Assert.Null(second.Uid);
    }

    [Fact]
    public async Task Two_phones_claiming_in_the_same_moment_are_sorted_out_at_the_next_start()
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        await Start().EnsureAsync();
        cloud.Set("owners/sara", "somebody-else");
        var changed = new TaskCompletionSource();
        var next = Start();
        next.Changed += changed.SetResult;
        await next.EnsureAsync();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AccountState.Taken, next.State);
    }

    [Fact]
    public async Task Without_sign_in_set_up_the_app_works_as_before()
    {
        var session = new AccountSession(cloud.Client(), new FirebaseOptions { DatabaseUrl = "https://db.example/" }, phone);
        await session.EnsureAsync();
        Assert.Null(await session.GetTokenAsync());
        Assert.Empty(cloud.Seen);
        await App(session).GetAsync("https://db.example/MealCatalog.json");
        Assert.DoesNotContain("auth=", cloud.Seen.Single().Url);
    }

    [Fact]
    public async Task An_email_typed_before_still_counts_and_is_suggested()
    {
        var old = Phone(("activeUserKey", "sara_at_mail_dot_com"), ("currentUserEmail", "sara_at_mail_dot_com"), ("currentUserRawEmail", "Sara@mail.com"));
        var session = Start(old);
        var user = await session.GetCurrentUserAsync();
        Assert.Equal(("sara_at_mail_dot_com", false), (user!.Uid, user.IsGuest));
        Assert.Null(session.Email);
        Assert.Equal("Sara@mail.com", session.SuggestedEmail);
        await session.ProtectAsync("sara@mail.com", "secret-1", "en");
        Assert.Equal("sara@mail.com", session.Email);
        Assert.DoesNotContain("nxtweek.currentUserEmail", old.Items.Keys);
        Assert.False((await Start(old).GetCurrentUserAsync())!.IsGuest);
    }

    [Fact]
    public async Task Protecting_keeps_the_account_and_opens_it_on_another_phone()
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        var first = Start();
        await first.EnsureAsync();
        var uid = first.Uid;
        await first.ProtectAsync("sara@mail.com", "secret-1", "de");
        Assert.Equal(uid, first.Uid);
        Assert.False((await first.GetCurrentUserAsync())!.IsGuest);
        Assert.False(first.IsConfirmed);
        Assert.Contains(cloud.Seen, s => s.Body.Contains("VERIFY_EMAIL"));

        var other = Phone(("guestId", "guest_x"), ("offline.get:users/guest_x", "{}"), ("shell", "{}"), ("language", "de"));
        var second = Start(other);
        await second.EnsureAsync();
        var wrong = await Assert.ThrowsAsync<AuthException>(() => second.SignInAsync("sara@mail.com", "guess"));
        Assert.Equal(AuthProblem.WrongPassword, wrong.Problem);
        Assert.Contains("nxtweek.shell", other.Items.Keys);
        await second.SignInAsync("sara@mail.com", "secret-1");
        Assert.Equal("sara", (await second.GetCurrentUserAsync())!.Uid);
        // Nothing of the other account is left on the phone; what belongs to the phone is.
        Assert.DoesNotContain(other.Items.Keys, k => k.StartsWith("nxtweek.offline.") || k == "nxtweek.shell");
        Assert.Equal("de", other.Items["nxtweek.language"]);
        var restarted = Start(other);
        await restarted.EnsureAsync();
        Assert.Equal((AccountState.Ready, uid), (restarted.State, restarted.Uid));
    }

    [Fact]
    public async Task An_email_can_only_protect_one_account()
    {
        await Start().ProtectAsync("sara@mail.com", "secret-1", "en");
        var ex = await Assert.ThrowsAsync<AuthException>(() => Start(new FakeStorage()).ProtectAsync("sara@mail.com", "secret-2", "en"));
        Assert.Equal(AuthProblem.EmailTaken, ex.Problem);
    }

    [Fact]
    public async Task With_sign_in_switched_off_the_app_goes_on_and_protecting_says_why()
    {
        cloud.AccountsOff = "ADMIN_ONLY_OPERATION";
        var session = Start();
        await session.EnsureAsync();
        await App(session).GetAsync("https://db.example/MealCatalog.json");
        Assert.DoesNotContain("auth=", cloud.Seen.Last().Url);
        var ex = await Assert.ThrowsAsync<AuthException>(() => session.ProtectAsync("sara@mail.com", "secret-1", "en"));
        Assert.Equal((AuthProblem.Unavailable, AccountState.Unknown), (ex.Problem, session.State));
    }

    [Fact]
    public async Task Offline_protecting_says_so_and_changes_nothing()
    {
        cloud.Offline = true;
        var session = Start();
        var ex = await Assert.ThrowsAsync<AuthException>(() => session.ProtectAsync("sara@mail.com", "secret-1", "en"));
        Assert.Equal(AuthProblem.Offline, ex.Problem);
        Assert.Null(session.Email);
    }

    [Fact]
    public async Task Opening_the_link_in_the_email_confirms_it()
    {
        var session = Start();
        await session.ProtectAsync("sara@mail.com", "secret-1", "en");
        await session.CheckConfirmedAsync();
        Assert.False(session.IsConfirmed);
        cloud.Emails["sara@mail.com"] = cloud.Emails["sara@mail.com"] with { Confirmed = true };
        await session.CheckConfirmedAsync();
        Assert.True(session.IsConfirmed);
    }

    [Fact]
    public async Task A_wrong_address_is_replaced_once_the_new_one_answers()
    {
        var session = Start();
        await session.ProtectAsync("sarra@mail.com", "secret-1", "en");
        await Assert.ThrowsAsync<AuthException>(() => session.ChangeEmailAsync("guess", "sara@mail.com", "en"));
        await session.ChangeEmailAsync("secret-1", "sara@mail.com", "en");
        Assert.Equal(("sarra@mail.com", "sara@mail.com", "sara@mail.com"), (session.Email, session.WaitingEmail, session.SuggestedEmail));
        cloud.Emails["sara@mail.com"] = cloud.Emails["sarra@mail.com"] with { Confirmed = true };
        cloud.Emails.Remove("sarra@mail.com");
        await session.CheckConfirmedAsync();
        Assert.Equal(("sara@mail.com", null, true), (session.Email, session.WaitingEmail, session.IsConfirmed));
    }

    [Fact]
    public async Task Signing_out_leaves_an_empty_phone_and_an_untouched_account()
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        cloud.Set("users/sara/username", "sara");
        var session = Start();
        await session.ProtectAsync("sara@mail.com", "secret-1", "en");
        await session.SignOutAsync();
        Assert.Empty(phone.Items);
        Assert.Equal("sara", (string?)cloud.At("users/sara/username"));
        Assert.StartsWith("guest_", (await Start().GetCurrentUserAsync())!.Uid);
    }

    [Fact]
    public async Task A_new_username_stays_the_same_account()
    {
        var session = Start();
        await session.EnsureAsync();
        await session.SetActiveDataKeyAsync("sara");
        Assert.Equal("sara", (await session.GetCurrentUserAsync())!.Uid);
        Assert.Equal(AccountState.Ready, Start() is var next && await next.GetCurrentUserAsync() is not null ? next.State : default);
    }

    [Fact]
    public async Task Every_database_request_carries_the_key_and_nothing_else_does()
    {
        var session = Start();
        var app = App(session);
        var request = new HttpRequestMessage(HttpMethod.Get, "https://db.example/users/a.json?shallow=true");
        await app.SendAsync(request);
        Assert.StartsWith($"/users/a.json?shallow=true&auth={session.Uid}.", cloud.Seen.Last().Url);
        Assert.Equal("https://db.example/users/a.json?shallow=true", request.RequestUri!.ToString()); // what is remembered has no key in it
        await app.GetAsync("https://worker.example/photo.json").ContinueWith(_ => { }); // not the database
        Assert.DoesNotContain("auth=", cloud.Seen.Last().Url);
    }

    [Fact]
    public async Task A_key_that_ran_out_is_renewed()
    {
        await Start().EnsureAsync();
        SetStored(phone, "ExpiresAtUtc", DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(HttpStatusCode.OK, (await App(Start()).GetAsync("https://db.example/usernames.json")).StatusCode);
        Assert.Single(cloud.Seen, s => s.Body.Contains("grant_type=refresh_token"));
        // A phone whose clock is behind finds out from the answer.
        var uid = (string)JsonNode.Parse(phone.Items[AccountSession.StorageKey])!["Uid"]!;
        SetStored(phone, "IdToken", $"{uid}.0");
        SetStored(phone, "ExpiresAtUtc", DateTime.UtcNow.AddMinutes(50));
        Assert.Equal(HttpStatusCode.OK, (await App(Start()).GetAsync("https://db.example/usernames.json")).StatusCode);
        Assert.Equal(2, cloud.Seen.Count(s => s.Body.Contains("grant_type=refresh_token")));
    }

    [Fact]
    public async Task After_a_new_password_elsewhere_the_phone_has_to_sign_in_and_waiting_changes_stay()
    {
        var first = Start();
        await first.ProtectAsync("sara@mail.com", "secret-1", "en");
        SetStored(phone, "ExpiresAtUtc", DateTime.UtcNow.AddMinutes(-1));
        cloud.Revoked.Add(first.Uid!);
        var session = Start();
        // 503, so the offline handler keeps a change it wanted to send.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await App(session).PutAsync("https://db.example/users/a/x.json", new StringContent("1"))).StatusCode);
        Assert.Equal((AccountState.Expired, true), (session.State, session.MustSignIn));
        Assert.Equal("sara@mail.com", session.SuggestedEmail);
        cloud.Revoked.Clear();
        await session.SignInAsync("sara@mail.com", "secret-1");
        Assert.False(session.MustSignIn);
    }

    [Theory]
    [InlineData(null, AccountState.Locked)]
    [InlineData("another-phone", AccountState.Taken)]
    public async Task Once_the_database_is_protected_an_account_that_is_not_mine_asks_for_a_sign_in(string? owner, AccountState expected)
    {
        cloud.Set("owners/sara", owner);
        cloud.Refuse = (_, method, path) => method == "PATCH" || path.StartsWith("users/sara");
        var session = Start(Phone(("activeUserKey", "sara")));
        var app = App(session);
        await app.GetAsync("https://db.example/users/sara/days.json");
        Assert.Equal((expected, true), (session.State, session.MustSignIn));
    }

    [Theory]
    [InlineData(null, AccountState.Locked)]
    [InlineData("another-phone", AccountState.Taken)]
    public async Task Changes_made_offline_outlast_a_locked_or_taken_account(string? owner, AccountState expected)
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        cloud.Offline = true;
        await new HttpClient(Outbox(Start())).PutAsync("https://db.example/users/sara/days/2026-12-23.json", Json("1"));

        // The rules are published meanwhile, and the phone is not the owner.
        cloud.Offline = false;
        cloud.Set("owners/sara", owner);
        cloud.Refuse = (uid, method, path) => method == "PATCH" || (path.StartsWith("users/sara") && uid != (string?)cloud.At("owners/sara"));
        var session = Start();
        var outbox = Outbox(session);
        await new HttpClient(outbox).GetAsync("https://db.example/users/sara/shopping.json");
        Assert.Equal((expected, true, 1), (session.State, session.MustSignIn, await outbox.PendingAsync()));
        Assert.Null(cloud.At("users/sara/days"));

        // Unlocked: the next start claims the account, and what waited is sent.
        cloud.Set("owners/sara", null);
        cloud.Refuse = (_, _, _) => false;
        var again = Start();
        var sent = Outbox(again);
        await new HttpClient(sent).GetAsync("https://db.example/users/sara/shopping.json");
        Assert.Equal((AccountState.Ready, 0, "1"), (again.State, await sent.PendingAsync(), cloud.At("users/sara/days/2026-12-23")?.ToJsonString()));
    }

    [Fact]
    public async Task A_change_the_rules_refuse_on_an_account_of_my_own_does_not_block_the_rest()
    {
        phone.Items["nxtweek.activeUserKey"] = "sara";
        await Start().EnsureAsync();
        cloud.Offline = true;
        var offline = new HttpClient(Outbox(Start()));
        await offline.PutAsync("https://db.example/users/omar/hearts/2026-12-23/m1/sara.json", Json("1"));
        await offline.PutAsync("https://db.example/users/sara/days/2026-12-23.json", Json("2"));
        cloud.Offline = false;
        cloud.Refuse = (_, _, path) => path.StartsWith("users/omar");
        var session = Start();
        var outbox = Outbox(session);
        Assert.True(await outbox.FlushAsync());
        Assert.False(session.MustSignIn);
        Assert.Equal("2", cloud.At("users/sara/days/2026-12-23")?.ToJsonString());
    }

    [Fact]
    public async Task Two_tabs_that_start_together_share_one_account()
    {
        var meet = new TaskCompletionSource();
        cloud.BeforeSignUp = () => meet.Task;
        var tabs = new[] { Start(), Start() };
        var starts = tabs.Select(t => t.EnsureAsync()).ToList();
        await Task.Delay(50);
        meet.SetResult();
        await Task.WhenAll(starts).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(cloud.Seen, s => s.Url.Contains("signUp"));
        Assert.All(tabs, t => Assert.Equal((AccountState.Ready, tabs[0].Uid), (t.State, t.Uid)));
        var next = Start();
        await next.EnsureAsync();
        Assert.Equal((AccountState.Ready, tabs[0].Uid), (next.State, next.Uid));
    }

    [Fact]
    public async Task Signing_in_to_another_account_asks_first_and_a_no_changes_nothing()
    {
        await Start(new FakeStorage()).ProtectAsync("sara@mail.com", "secret-1", "en");
        var session = Start();
        await session.EnsureAsync();
        phone.Items["nxtweek.offline.outbox"] = "[]";
        var (uid, before) = (session.Uid, phone.Items.ToDictionary(i => i.Key, i => i.Value));
        Assert.False(await session.SignInAsync("sara@mail.com", "secret-1", () => Task.FromResult(false)));
        Assert.Equal((uid, null, AccountState.Ready), (session.Uid, session.Email, session.State));
        Assert.Equal(before, phone.Items);
        Assert.True(await session.SignInAsync("sara@mail.com", "secret-1", () => Task.FromResult(true)));
        Assert.Equal("sara@mail.com", session.Email);
        // The same account again: nothing is left behind, so nothing is asked.
        Assert.True(await session.SignInAsync("sara@mail.com", "secret-1", () => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task Being_turned_away_from_a_friends_account_is_no_reason_to_sign_in()
    {
        cloud.Refuse = (_, _, path) => path.StartsWith("users/omar");
        var session = Start(Phone(("activeUserKey", "sara")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await App(session).GetAsync("https://db.example/users/omar/days.json")).StatusCode);
        Assert.False(session.MustSignIn);
    }

    [Fact]
    public async Task The_chat_waits_until_the_database_is_protected()
    {
        Assert.False(await Start().IsDatabaseProtectedAsync());
        cloud.Refuse = (_, method, path) => method == "GET" && path == "owners";
        Assert.True(await Start().IsDatabaseProtectedAsync());
        cloud.Offline = true;
        Assert.True(await Start().IsDatabaseProtectedAsync()); // remembered
        cloud.Offline = false;
        cloud.Refuse = (_, _, _) => false; // the old rules are back: this start still shows it, the next one no more
        Assert.True(await Start().IsDatabaseProtectedAsync());
        for (var i = 0; i < 100 && phone.Items.ContainsKey("nxtweek.protected"); i++) await Task.Delay(10);
        Assert.False(await Start().IsDatabaseProtectedAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_that_ran_out_says_nothing_about_the_rules(bool closed)
    {
        await Start().EnsureAsync();
        var stored = JsonNode.Parse(phone.Items[AccountSession.StorageKey])!.AsObject();
        var name = stored.Select(p => p.Key).Single(k => k.Equals("idToken", StringComparison.OrdinalIgnoreCase));
        stored[name] = ((string)stored[name]!).Split('.')[0] + ".0"; // a phone whose clock is behind still takes it for good
        phone.Items[AccountSession.StorageKey] = stored.ToJsonString();
        cloud.Refuse = (_, method, path) => closed && method == "GET" && path == "owners";
        cloud.Seen.Clear();
        Assert.Equal(closed, await Start().IsDatabaseProtectedAsync());
        Assert.Equal(closed, phone.Items.ContainsKey("nxtweek.protected"));
        Assert.Equal(2, cloud.Seen.Count(s => s.Url.StartsWith("/owners.json"))); // refused, then asked with a new key
    }

    [Fact]
    public async Task An_answer_that_is_neither_yes_nor_no_is_not_remembered()
    {
        var session = Start();
        await session.EnsureAsync();
        cloud.Trouble = path => path == "owners";
        Assert.False(await session.IsDatabaseProtectedAsync());
        Assert.False(phone.Items.ContainsKey("nxtweek.protected"));
        cloud.Trouble = _ => false;
        cloud.Refuse = (_, method, path) => method == "GET" && path == "owners";
        Assert.True(await session.IsDatabaseProtectedAsync());
    }

    [Theory]
    [InlineData("EMAIL_EXISTS", AuthProblem.EmailTaken)]
    [InlineData("WEAK_PASSWORD : Password should be at least 6 characters", AuthProblem.WeakPassword)]
    [InlineData("TOO_MANY_ATTEMPTS_TRY_LATER : Access to this account has been temporarily disabled", AuthProblem.TooManyTries)]
    [InlineData("INVALID_LOGIN_CREDENTIALS", AuthProblem.WrongPassword)]
    [InlineData("API key not valid. Please pass a valid API key.", AuthProblem.Unavailable)]
    [InlineData("OPERATION_NOT_ALLOWED", AuthProblem.Unavailable)]
    public void Firebases_errors_have_a_sentence(string code, AuthProblem expected)
    {
        Assert.Equal(expected, FirebaseAuth.ProblemOf(code));
        var loc = new LocalizationService(null!);
        Assert.DoesNotContain("acc_", AuthException.Describe(loc, new AuthException(expected)));
    }
}
