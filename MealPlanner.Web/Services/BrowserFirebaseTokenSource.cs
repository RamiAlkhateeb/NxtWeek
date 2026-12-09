using MealPlanner.Shared.Services;
using Microsoft.JSInterop;

namespace MealPlanner.Web.Services;

/// <summary>The Firebase Auth session kept by the JS SDK (<c>nxtweek.firebase</c> in firebase-email-auth.js).</summary>
public sealed class BrowserFirebaseTokenSource(IJSRuntime js) : IFirebaseTokenSource
{
    public async ValueTask<string?> GetIdTokenAsync()
    {
        try { return await js.InvokeAsync<string?>("nxtweek.firebase.idToken"); }
        catch (JSException) { return null; }
    }

    public async ValueTask<string?> GetUidAsync()
    {
        try { return await js.InvokeAsync<string?>("nxtweek.firebase.uid"); }
        catch (JSException) { return null; }
    }
}
