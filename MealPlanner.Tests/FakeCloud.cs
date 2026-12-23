using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Services;
using Microsoft.JSInterop;

namespace MealPlanner.Tests;

/// <summary>localStorage as a dictionary, and <c>nxtweek.forgetAccount</c>, <c>offlineStore</c> and <c>turn</c> as they are in nxtweek.js.</summary>
internal sealed class FakeStorage : IJSRuntime
{
    public Dictionary<string, string> Items { get; } = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> turns = new();

    private sealed class Turn(SemaphoreSlim gate) : IJSObjectReference
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier != "release") throw new JSException(identifier);
            gate.Release();
            return ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private async ValueTask<TValue> TurnAsync<TValue>(string name)
    {
        var gate = turns.GetOrAdd(name, _ => new(1, 1));
        await gate.WaitAsync();
        return (TValue)(object)new Turn(gate);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        if (identifier == "nxtweek.turn") return TurnAsync<TValue>((string)args![0]!);
        object? result = null;
        switch (identifier)
        {
            case "localStorage.getItem": result = Items.GetValueOrDefault((string)args![0]!); break;
            case "localStorage.setItem": Items[(string)args![0]!] = (string)args[1]!; break;
            case "localStorage.removeItem": Items.Remove((string)args![0]!); break;
            case "nxtweek.offlineStore": Items[(string)args![1]!] = (string)args[2]!; break;
            case "nxtweek.forgetAccount": foreach (var k in Items.Keys.Where(k => k.StartsWith("nxtweek.offline.") || k is "nxtweek.shell" or "nxt.ai.key").ToList()) Items.Remove(k); break;
            default: throw new JSException(identifier);
        }
        return ValueTask.FromResult((TValue)result!);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
}

/// <summary>
/// A tiny Firebase: accounts (identitytoolkit, securetoken) and a database in memory. A token is "{uid}.{number}" and
/// only the newest of an account counts. <see cref="Refuse"/> stands in for the rules, which have tests of their own.
/// </summary>
internal sealed class FakeCloud : HttpMessageHandler
{
    public JsonObject Db { get; } = new();
    public List<(string Method, string Url, string Body)> Seen { get; } = new();
    public Dictionary<string, (string Uid, string Password, bool Confirmed)> Emails { get; } = new();
    /// <summary>Requests to turn down, by uid (null without a token), method and path.</summary>
    public Func<string?, string, string, bool> Refuse { get; set; } = (_, _, _) => false;
    /// <summary>Paths the server answers with 503.</summary>
    public Func<string, bool> Trouble { get; set; } = _ => false;
    public bool Offline { get; set; }
    /// <summary>Requests (method, path) that arrive and are carried out, but whose answer is lost on the way back.</summary>
    public Func<string, string, bool> LoseAnswer { get; set; } = (_, _) => false;
    /// <summary>Awaited before a new account is made, to let two tabs meet there.</summary>
    public Func<Task> BeforeSignUp { get; set; } = () => Task.CompletedTask;
    public HashSet<string> Revoked { get; } = new();
    /// <summary>What every account request is answered with, such as a sign-in method that is switched off in the console.</summary>
    public string? AccountsOff { get; set; }
    public int Issued { get; private set; }

    public static FirebaseOptions Options => new() { DatabaseUrl = "https://db.example/", ApiKey = "key" };
    public HttpClient Client() => new(this, disposeHandler: false);

    public JsonNode? At(string path)
    {
        JsonNode? node = Db;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) node = (node as JsonObject)?[part];
        return node;
    }

    public void Set(string path, JsonNode? value)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var node = Db;
        foreach (var part in parts[..^1]) node = (JsonObject)(node[part] ??= new JsonObject());
        if (value is null) node.Remove(parts[^1]); else node[parts[^1]] = value.DeepClone();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (Offline) throw new HttpRequestException("offline");
        var url = request.RequestUri!;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
        Seen.Add((request.Method.Method, url.PathAndQuery, body));
        if (url.Host == "db.example")
        {
            var answer = Database(request.Method.Method, url, body);
            return LoseAnswer(request.Method.Method, Uri.UnescapeDataString(url.AbsolutePath)[1..^5]) ? throw new HttpRequestException("answer lost") : answer;
        }
        if (url.AbsolutePath.EndsWith("accounts:signUp")) await BeforeSignUp();
        if (url.Host.StartsWith("securetoken"))
        {
            var uid = body.Split("refresh_token=").Last();
            return Revoked.Contains(uid) ? Answer(400, """{"error":{"message":"TOKEN_EXPIRED"}}""") : Answer(200, $$"""{"user_id":"{{uid}}","id_token":"{{NewToken(uid)}}","refresh_token":"{{uid}}","expires_in":"3600"}""");
        }
        return Account(url.Segments[^1], JsonNode.Parse(body)!.AsObject());
    }

    private string NewToken(string uid) => $"{uid}.{++Issued}";

    private HttpResponseMessage Keys(string uid) => Answer(200, $$"""{"localId":"{{uid}}","idToken":"{{NewToken(uid)}}","refreshToken":"{{uid}}","expiresIn":"3600"}""");

    private HttpResponseMessage Account(string method, JsonObject body)
    {
        string? Text(string name) => (string?)body[name];
        HttpResponseMessage Fail(string code) => Answer(400, $$$"""{"error":{"message":"{{{code}}}"}}""");
        if (AccountsOff is not null) return Fail(AccountsOff);
        switch (method)
        {
            case "accounts:signUp":
                var uid = Text("idToken")?.Split('.')[0] ?? $"uid{Emails.Count + Issued + 1}";
                if (Text("email") is not { } email) return Keys(uid);
                if (Emails.ContainsKey(email)) return Fail("EMAIL_EXISTS");
                Emails[email] = (uid, Text("password")!, false);
                return Keys(uid);
            case "accounts:signInWithPassword":
                return Emails.TryGetValue(Text("email")!, out var known) && known.Password == Text("password") ? Keys(known.Uid) : Fail("INVALID_LOGIN_CREDENTIALS");
            case "accounts:lookup":
                var mine = Emails.FirstOrDefault(e => e.Value.Uid == Text("idToken")!.Split('.')[0]);
                return Answer(200, new JsonObject { ["users"] = new JsonArray(new JsonObject { ["email"] = mine.Key, ["emailVerified"] = mine.Value.Confirmed }) }.ToJsonString());
            default:
                return Answer(200, "{}");
        }
    }

    private HttpResponseMessage Database(string method, Uri url, string body)
    {
        var path = Uri.UnescapeDataString(url.AbsolutePath)[1..^5];
        var query = url.Query.TrimStart('?').Split('&');
        var token = query.FirstOrDefault(q => q.StartsWith("auth="))?[5..];
        if (token is not null && !token.EndsWith("." + Issued) && token.Split('.')[1] == "0") return Answer(401, """{"error":"Auth token is expired"}""");
        if (Trouble(path)) return Answer(503, "");
        if (Refuse(token?.Split('.')[0], method, path)) return Answer(401, """{"error":"Permission denied"}""");
        switch (method)
        {
            case "GET":
                var node = At(path);
                if (query.Contains("shallow=true") && node is JsonObject o) node = new JsonObject(o.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)true)));
                return Answer(200, node?.ToJsonString() ?? "null");
            case "PATCH":
                foreach (var (key, value) in JsonNode.Parse(body)!.AsObject()) Set($"{path}/{key}", value);
                break;
            case "DELETE": Set(path, null); break;
            default: Set(path, JsonNode.Parse(body)); break;
        }
        return Answer(200, "null");
    }

    private static HttpResponseMessage Answer(int status, string text) =>
        new((HttpStatusCode)status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
}
