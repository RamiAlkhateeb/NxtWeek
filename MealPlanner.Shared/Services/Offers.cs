using System.Globalization;
using System.Text.Json;
using MealPlanner.Shared.Models;
using Microsoft.JSInterop;

namespace MealPlanner.Shared.Services;

/// <summary>
/// What was answered to the offers below Home's days (the Home Screen, protecting the account), and which one is next.
/// The rules are in <see cref="HomeOffers"/>; the answers stay on this device, whoever is signed in.
/// </summary>
public sealed class Offers(IJSRuntime js)
{
    private const string InstallKey = "nxtweek.installOffer", AccountKey = "nxtweek.accountOffer", AnsweredKey = "nxtweek.offerAnswered";
    // What was closed or opened before 4.9: the two guides on the first start, and the line on Home (with the day).
    private const string OldWizardKey = "nxtweek.firstLaunchWizardSeen", OldGuideKey = "nxtweek.iosInstallGuideSeen", OldLineKey = "nxtweek.protectSeen";

    private Task? loading;
    private InstallOffer? install;
    private AccountOffer account = new();
    private DateOnly? answeredOn;
    private HomeOffer shown;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <param name="usedBefore">The app was used on this device before this start.</param>
    public Task LoadAsync(bool usedBefore) => loading ??= ReadAsync(usedBefore);

    private async Task ReadAsync(bool usedBefore)
    {
        answeredOn = await ReadAsync<DateOnly?>(AnsweredKey);
        account = await ReadAsync<AccountOffer>(AccountKey) ?? new();
        if (await ReadAsync<InstallOffer>(InstallKey) is { } kept) { install = kept; return; }

        var guideClosed = await GetAsync(OldWizardKey) is not null || await GetAsync(OldGuideKey) is not null;
        DateOnly? opened = DateOnly.TryParseExact(await GetAsync(OldLineKey), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
        (install, account) = HomeOffers.Begin(Today, usedBefore, guideClosed, opened);
        await KeepAsync(AccountKey, account);
        await KeepAsync(InstallKey, install);
        foreach (var old in new[] { OldWizardKey, OldGuideKey, OldLineKey })
            try { await js.InvokeVoidAsync("localStorage.removeItem", old); } catch (JSException) { }
    }

    /// <summary>What to show now. Nothing before it has loaded.</summary>
    /// <param name="made">How many meals somebody has planned or added.</param>
    public HomeOffer Next(bool canAdd, bool isIos, bool canProtect, bool isSignedIn, int made)
    {
        if (install is null) return HomeOffer.None;
        return shown = HomeOffers.Pick(
            canAdd && install.IsDue(Today, isSignedIn, made > 0),
            canProtect && !isSignedIn && account.IsDue(Today, install.FirstVisit, made),
            isIos, answeredOn == Today, shown);
    }

    /// <summary>Not now. It is offered once more, a week later. Settings always keeps it.</summary>
    public async Task RefuseInstallAsync()
    {
        install = (install ?? new InstallOffer(Today)).Refuse(Today);
        await KeepAsync(InstallKey, install);
        await AnswerAsync();
    }

    /// <summary>Not now. It is offered once more, two weeks later. Settings always keeps it.</summary>
    public async Task RefuseAccountAsync()
    {
        account = account.Refuse(Today);
        await KeepAsync(AccountKey, account);
        await AnswerAsync();
    }

    /// <summary>Somebody answered a question of the app, whatever they said. No other one today.</summary>
    public Task AnswerAsync()
    {
        answeredOn = Today;
        return KeepAsync(AnsweredKey, Today);
    }

    private async Task<string?> GetAsync(string key)
    {
        try { return await js.InvokeAsync<string?>("localStorage.getItem", key); }
        catch (JSException) { return null; }
    }

    private async Task<T?> ReadAsync<T>(string key)
    {
        try { return await GetAsync(key) is { Length: > 0 } text ? JsonSerializer.Deserialize<T>(text) : default; }
        catch (JsonException) { return default; /* unreadable: as on a first visit */ }
    }

    private async Task KeepAsync<T>(string key, T value)
    {
        try { await js.InvokeVoidAsync("localStorage.setItem", key, JsonSerializer.Serialize(value)); }
        catch (JSException) { /* kept until the app closes */ }
    }
}
