namespace MealPlanner.Shared.Services;

/// <summary>
/// Where the app's Firebase lives. Read from the <c>Firebase</c> section of <c>wwwroot/appsettings.json</c>
/// (production) and <c>wwwroot/appsettings.Development.json</c> (local runs, which use the emulator by default).
/// See docs/security.md.
/// </summary>
public class FirebaseOptions
{
    public string DatabaseUrl { get; set; } = "https://YOUR-PROJECT-ID-default-rtdb.firebaseio.com";

    /// <summary>The Web App's public config (Firebase Console → Project settings → Your apps). Not secrets.</summary>
    public string ApiKey { get; set; } = "";
    public string AuthDomain { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string AppId { get; set; } = "";

    /// <summary>
    /// The emulator's database namespace (sent as <c>ns=</c> on every request), for example
    /// <c>demo-makdous-default-rtdb</c>. Empty for a real database.
    /// </summary>
    public string Namespace { get; set; } = "";

    /// <summary>The Auth emulator, for example <c>http://127.0.0.1:9099</c>. Empty for real Firebase Auth.</summary>
    public string AuthEmulatorUrl { get; set; } = "";

    public bool UsesEmulator => !string.IsNullOrWhiteSpace(Namespace) || !string.IsNullOrWhiteSpace(AuthEmulatorUrl);
}
