using MealPlanner.Shared.Offline;

namespace MealPlanner.Shared.Services;

/// <summary>The device's Firebase Authentication session (anonymous unless upgraded). Null values when Auth is unavailable.</summary>
public interface IFirebaseTokenSource
{
    /// <summary>A current ID token for database requests; Firebase refreshes it before it expires.</summary>
    ValueTask<string?> GetIdTokenAsync();
    /// <summary>The device's Firebase uid: what the security rules call <c>auth.uid</c>.</summary>
    ValueTask<string?> GetUidAsync();
}

/// <summary>
/// Adds the ID token (<c>auth=</c>) and, against the emulator, the database namespace (<c>ns=</c>) to every database
/// request. It sits inside <see cref="OfflineHandler"/>, so remembered reads and the outbox never hold a token: a
/// write waiting offline gets a fresh one when it is finally sent.
/// </summary>
public sealed class FirebaseAuthHandler(IFirebaseTokenSource tokens, FirebaseOptions options) : DelegatingHandler
{
    private readonly Uri root = new(options.DatabaseUrl);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri && OfflineMerge.PathOf(uri, root) is not null)
        {
            string? token = null;
            try { token = await tokens.GetIdTokenAsync(); }
            catch { /* no session: the request goes without a token and the rules decide */ }
            request.RequestUri = Decorate(uri, token, options.Namespace);
        }
        return await base.SendAsync(request, cancellationToken);
    }

    /// <summary>The URL with <c>auth</c> and <c>ns</c> set (any old values replaced); everything else in the query is kept as it was.</summary>
    public static Uri Decorate(Uri url, string? token, string? ns)
    {
        var query = url.Query.TrimStart('?');
        var kept = query.Length == 0 ? new List<string>() : query.Split('&')
            .Where(p => p.Length > 0 && !p.StartsWith("auth=", StringComparison.Ordinal) && !p.StartsWith("ns=", StringComparison.Ordinal))
            .ToList();
        if (!string.IsNullOrWhiteSpace(ns)) kept.Add("ns=" + Uri.EscapeDataString(ns));
        if (!string.IsNullOrWhiteSpace(token)) kept.Add("auth=" + Uri.EscapeDataString(token));
        var path = url.GetLeftPart(UriPartial.Path);
        return new Uri(kept.Count == 0 ? path : $"{path}?{string.Join('&', kept)}");
    }
}
