namespace MealPlanner.Shared.Services;

public class FirebaseOptions
{
    public string DatabaseUrl { get; set; } = "https://YOUR-PROJECT-ID-default-rtdb.firebaseio.com";

    /// <summary>
    /// The project's Web API key (Firebase console, Project settings). It says which project a sign-in is for and is
    /// public by design: what may be read is decided by <c>database.rules.json</c>. Without it nobody can sign in and
    /// requests carry no key.
    /// </summary>
    public string ApiKey { get; set; } = "";

    public string AuthUrl { get; set; } = "https://identitytoolkit.googleapis.com/v1";
    public string TokenUrl { get; set; } = "https://securetoken.googleapis.com/v1";
}
