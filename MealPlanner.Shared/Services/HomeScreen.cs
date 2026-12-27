using Microsoft.JSInterop;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Puts the app on the phone's Home Screen: how it is done in this browser (install.js), and whether the guide or the
/// steps after signing in are open. HomeScreenHost in the layout shows those two.
/// </summary>
public sealed class HomeScreen(IJSRuntime js, Offers offers) : IDisposable
{
    private const string WelcomeKey = "nxtweek.homeScreenWelcomed";
    // Signing in to another account starts the app again; this says so to the next start (sessionStorage).
    private const string SignedInKey = "nxtweek.signedIn";
    // How long after signing in the browser may still hand over its question for the steps to open by themselves.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private DotNetObjectReference<HomeScreen>? self;
    private Task? loading;
    private Where where = new("none", false, false, false, false);
    private DateTime nextUntil;

    /// <summary>What install.js knows about this browser.</summary>
    public sealed record Where(string Place, bool Ios, bool Phone, bool Mirrored, bool Known);

    public event Action? Changed;

    /// <summary>The guide.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>What to do after signing in.</summary>
    public bool IsNextOpen { get; private set; }

    /// <summary>"app" (opened from the Home Screen), "installed" (just now), "button" (the browser can ask), the browser
    /// to explain ("safari", "safari-more" on iOS 26, "safari-share" before it, "ipad", "chrome", "other", "inapp"), or "none".</summary>
    public string Place => where.Place;
    public bool IsIos => where.Ios;
    public bool IsPhone => where.Phone;
    public bool IsMirrored => where.Mirrored;

    /// <summary>On a phone that doesn't have it yet.</summary>
    public bool CanAdd => where.Phone && Place is not ("app" or "installed" or "none");

    /// <summary>In the app on the Home Screen, until its first card is answered.</summary>
    public bool IsNew { get; private set; }

    private bool HasNext => CanAdd || !IsPhone;

    public Task LoadAsync() => loading ??= ReadAsync();

    private async Task ReadAsync()
    {
        try
        {
            IsNew = await js.InvokeAsync<string?>("localStorage.getItem", WelcomeKey) is null;
            self = DotNetObjectReference.Create(this);
            where = await js.InvokeAsync<Where>("nxtweekInstall.watch", self);
        }
        catch (JSException) { /* Settings then says to look in the browser's menu */ }
        await offers.LoadAsync(where.Known);
        try
        {
            if (await js.InvokeAsync<string?>("sessionStorage.getItem", SignedInKey) is not null)
            {
                await js.InvokeVoidAsync("sessionStorage.removeItem", SignedInKey);
                OpenNext();
            }
        }
        catch (JSException) { }
        Changed?.Invoke();
    }

    [JSInvokable]
    public void Refresh(Where now)
    {
        where = now;
        if (DateTime.UtcNow < nextUntil) OpenNext();
        Changed?.Invoke();
    }

    public async Task OpenAsync()
    {
        await LoadAsync();
        CloseNext();
        IsOpen = true;
        Changed?.Invoke();
    }

    public void Close()
    {
        IsOpen = false;
        Changed?.Invoke();
    }

    /// <summary>Somebody just signed in or protected the account. That answers the offers for today; the steps are the exception.</summary>
    /// <param name="restarts">The app starts again right after this, and shows the steps then.</param>
    public async Task SignedInAsync(bool restarts)
    {
        await LoadAsync();
        await offers.AnswerAsync();
        if (!restarts) OpenNext();
        else try { await js.InvokeVoidAsync("sessionStorage.setItem", SignedInKey, "1"); } catch (JSException) { }
        Changed?.Invoke();
    }

    // Only with something to do on this device. On Android the browser says a moment after the start whether it can install.
    private void OpenNext()
    {
        if (HasNext) (IsNextOpen, nextUntil) = (true, default);
        else if (nextUntil == default) nextUntil = DateTime.UtcNow + Patience;
    }

    public void CloseNext()
    {
        (IsNextOpen, nextUntil) = (false, default);
        Changed?.Invoke();
    }

    /// <summary>Asks the browser's own question. Call it straight from a tap. A no counts as an answer to the offer too.</summary>
    public async Task AskAsync()
    {
        switch (await js.InvokeAsync<string>("nxtweekInstall.ask"))
        {
            case "dismissed": await offers.RefuseInstallAsync(); break;
            case "accepted": await offers.AnswerAsync(); break;
        }
        Close();
    }

    public async Task WelcomedAsync()
    {
        IsNew = false;
        await offers.AnswerAsync();
        try { await js.InvokeVoidAsync("localStorage.setItem", WelcomeKey, "1"); } catch (JSException) { }
    }

    public void Dispose() => self?.Dispose();
}
