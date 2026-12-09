using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MealPlanner.Shared.Services;
using MealPlanner.Web;
using Microsoft.Extensions.DependencyInjection;
using MealPlanner.Web.Services;
using Nxt.UI;
using Microsoft.JSInterop;
using Microsoft.Extensions.Configuration;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Which Firebase to use: wwwroot/appsettings.json (production) or, for `dotnet run` (Development), the local
// emulator in wwwroot/appsettings.Development.json. See docs/security.md.
var section = builder.Configuration.GetSection("Firebase");
var firebase = new FirebaseOptions
{
    DatabaseUrl = section["DatabaseUrl"] ?? "",
    ApiKey = section["ApiKey"] ?? "",
    AuthDomain = section["AuthDomain"] ?? "",
    ProjectId = section["ProjectId"] ?? "",
    AppId = section["AppId"] ?? "",
    Namespace = section["Namespace"] ?? "",
    AuthEmulatorUrl = section["AuthEmulatorUrl"] ?? ""
};
if (string.IsNullOrWhiteSpace(firebase.DatabaseUrl)) throw new InvalidOperationException("Firebase:DatabaseUrl is missing from wwwroot/appsettings.json.");
builder.Services.AddSingleton(firebase);

// Database requests go through the offline handler (reads are remembered, writes wait in an outbox without a
// connection) and then the auth handler, which adds the device's Firebase ID token at the moment of sending.
builder.Services.AddScoped<IFirebaseTokenSource, BrowserFirebaseTokenSource>();
builder.Services.AddScoped<MealPlanner.Shared.Offline.OfflineState>();
builder.Services.AddScoped(sp => new MealPlanner.Shared.Offline.OfflineHandler(
    sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>(), sp.GetRequiredService<FirebaseOptions>(), sp.GetRequiredService<MealPlanner.Shared.Offline.OfflineState>())
{
    InnerHandler = new FirebaseAuthHandler(sp.GetRequiredService<IFirebaseTokenSource>(), sp.GetRequiredService<FirebaseOptions>())
    { InnerHandler = new HttpClientHandler() }
});
builder.Services.AddScoped(sp => new HttpClient(sp.GetRequiredService<MealPlanner.Shared.Offline.OfflineHandler>(), disposeHandler: false)
{ BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });

builder.Services.AddScoped<FirebaseUserService>();
builder.Services.AddScoped<IUserService>(sp => sp.GetRequiredService<FirebaseUserService>());
builder.Services.AddScoped<FirebaseMealCatalogService>();
builder.Services.AddScoped<IMealCatalogService>(sp => sp.GetRequiredService<FirebaseMealCatalogService>());
builder.Services.AddScoped<FirebaseRest>();
builder.Services.AddScoped<IAccountAccess, AccountAccess>();
builder.Services.AddScoped<UndoService>();
builder.Services.AddScoped<IShoppingListOwner, SyncedListOwner>();
builder.Services.AddScoped<IShoppingListService, FirebaseShoppingListService>();
builder.Services.AddScoped<IShoppingStoreService, FirebaseShoppingStoreService>();
builder.Services.AddScoped<IWorkerAi, WorkerAiClient>();
builder.Services.AddScoped<IStoreLogoService, StoreLogoService>();
builder.Services.AddScoped<ICatalogSeeder, CatalogSeeder>();
builder.Services.AddScoped<IWeekFillService, WeekFillService>();
builder.Services.AddScoped<IMealAssignService, MealAssignService>();
builder.Services.AddScoped<INutritionStore, FirebaseNutritionStore>();
builder.Services.AddScoped<IDayPlanService>(sp => new DayPlanService(sp.GetRequiredService<INutritionStore>()));
builder.Services.AddScoped<ISyncService, FirebaseSyncService>();
builder.Services.AddScoped<LiveWatch>();
builder.Services.AddScoped<IMealDetailsService, MealDetailsService>();
builder.Services.AddScoped<INutritionEstimator, AiNutritionEstimator>();
builder.Services.AddScoped<IAuthService, LocalAuthService>();
builder.Services.AddScoped<ILanguageService, BrowserPreferenceService>();
builder.Services.AddScoped<ILocalizationService, LocalizationService>();
builder.Services.AddScoped<INxtLocale, MakdousLocale>();
builder.Services.AddNxtUi(o =>
{
    o.App = NxtAppId.Makdous;
    o.LogoUrl = "logo.png";
    o.Description = new()
    {
        ["ar"] = "خطّط وجبات أسبوعك وقائمة مشترياتك مع العائلة والأصدقاء.",
        ["en"] = "Plan your week's meals and shopping with family and friends.",
        ["de"] = "Plane die Mahlzeiten und Einkäufe deiner Woche mit Familie und Freunden."
    };
    o.LegacyStorageKeys = new()
    {
        [Nxt.UI.Ai.AiSettingsService.ApiKeyKey] = "nxtweek.geminiApiKey",
        [Nxt.UI.Ai.AiSettingsService.ModelKey] = "nxtweek.geminiModel",
        [ThemeService.StorageKey] = "nxtweek.theme"
    };
});
builder.Services.AddScoped<IMealImageService, MealImageService>();
builder.Services.AddSingleton(new MealPhotoOptions());
builder.Services.AddScoped<IMealPhotoService, MealPhotoService>();
builder.Services.AddScoped<IRecipeService, RecipeService>();
builder.Services.AddSingleton<IAisleService, AisleService>();

var host = builder.Build();
// Starts Firebase Auth in the browser (anonymous sign-in); without it requests simply go without a token.
try { await host.Services.GetRequiredService<IJSRuntime>().InvokeVoidAsync("nxtweek.firebase.init", firebase); }
catch (JSException ex) { Console.WriteLine($"[Program] Firebase Auth did not start: {ex.Message}"); }
await host.RunAsync();
