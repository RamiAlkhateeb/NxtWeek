using System.Net;
using MealPlanner.Shared.Offline;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Sends the account's key with every database request. It sits below <see cref="OfflineHandler"/>, so the key is never
/// part of what the phone remembers or of a change that waits; without a connection it fails like the request itself.
/// </summary>
public sealed class AuthHandler(AccountSession session, FirebaseOptions options) : DelegatingHandler
{
    private readonly Uri root = new(options.DatabaseUrl);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.RequestUri is not { } uri || OfflineMerge.PathOf(uri, root) is not { } path) return await base.SendAsync(request, token);

        await session.EnsureAsync();
        var key = await session.GetTokenAsync();
        // Not a refusal: a change that waits to be sent must stay until somebody has signed in again, or until the app has
        // started again under the new username.
        if (session.State == AccountState.Expired || await session.HasMovedAsync()) return NotNow(request);

        var response = await SendWithAsync(request, uri, key, token);
        if (response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)) return response;

        // Turned away: the key ran out (a phone whose clock is wrong), or the rules say no.
        if (key is not null && !(await response.Content.ReadAsStringAsync(token)).Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            response.Dispose();
            key = await session.GetTokenAsync(refresh: true);
            if (session.State == AccountState.Expired) return NotNow(request);
            response = await SendWithAsync(request, uri, key, token);
            if (response.IsSuccessStatusCode) return response;
        }
        if (request.Method == HttpMethod.Get)
        {
            if (session.IsMine(path)) await session.RefusedAsync(path);
            return response;
        }
        // A locked or taken account may open again (an unlock, a sign-in), so its changes stay as well. With an account of
        // my own the rules mean this very change, and it would be refused forever.
        if ((key is null || path.Length == 0 || path.StartsWith("users/", StringComparison.Ordinal)) && await session.RefusedAsync(path))
        {
            response.Dispose();
            return NotNow(request);
        }
        return response;
    }

    private static HttpResponseMessage NotNow(HttpRequestMessage request) => new(HttpStatusCode.ServiceUnavailable) { RequestMessage = request };

    private async Task<HttpResponseMessage> SendWithAsync(HttpRequestMessage request, Uri uri, string? key, CancellationToken token)
    {
        if (key is null) return await base.SendAsync(request, token);
        request.RequestUri = WithKey(uri, key);
        try { return await base.SendAsync(request, token); }
        finally { request.RequestUri = uri; } // the offline handler goes on with the address it knows
    }

    public static Uri WithKey(Uri uri, string key) => new($"{uri.AbsoluteUri}{(uri.Query.Length > 1 ? "&" : "?")}auth={Uri.EscapeDataString(key)}");
}
