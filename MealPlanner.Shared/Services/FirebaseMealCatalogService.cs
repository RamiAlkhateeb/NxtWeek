using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>
/// The shared meal library. While the app is open it is kept in memory (<see cref="CatalogMemory"/>): the first read
/// downloads it, later reads are answered at once (and read again in the background once a few minutes old), and every
/// write here updates the memory, so pages never wait for the whole catalog twice.
/// </summary>
public sealed class FirebaseMealCatalogService(FirebaseRest db, IAuthService auth) : IMealCatalogService
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private const string CatalogPath = "MealCatalog";
    private static string MealPath(string id) => $"{CatalogPath}/{FirebaseRest.Key(id)}";

    private readonly CatalogMemory memory = new();
    private Task<List<MealCatalogItem>>? reading;

    public async Task<List<MealCatalogItem>> GetAllMealsAsync()
    {
        if (memory.Snapshot() is { } remembered)
        {
            if (memory.IsStale(DateTime.UtcNow)) _ = RefreshQuietlyAsync();
            return remembered;
        }
        await ReadAsync();
        return memory.Snapshot() ?? new List<MealCatalogItem>();
    }

    public async Task<List<MealCatalogItem>> RefreshAllMealsAsync()
    {
        await ReadAsync();
        return memory.Snapshot() ?? new List<MealCatalogItem>();
    }

    // One download at a time: callers that ask meanwhile share it.
    private Task<List<MealCatalogItem>> ReadAsync() => reading ??= ReadOnceAsync();

    private async Task<List<MealCatalogItem>> ReadOnceAsync()
    {
        try
        {
            var all = await db.GetAsync<Dictionary<string, MealCatalogItemDto>>(CatalogPath);
            var list = all?.Select(kvp => kvp.Value.ToModel(kvp.Key)).ToList() ?? new List<MealCatalogItem>();
            memory.Remember(list, DateTime.UtcNow);
            return list;
        }
        finally { reading = null; }
    }

    private async Task RefreshQuietlyAsync()
    {
        try { await ReadAsync(); } catch { /* the remembered catalog stays */ }
    }

    public async Task<MealCatalogItem?> GetMealByIdAsync(string id)
    {
        var dto = await db.GetAsync<MealCatalogItemDto>(MealPath(id));
        var meal = dto?.ToModel(id);
        if (meal is not null) memory.Saved(meal);
        return meal;
    }

    public async Task UpsertMealAsync(MealCatalogItem meal)
    {
        if (string.IsNullOrWhiteSpace(meal.Id)) throw new ArgumentException("A meal ID is required.", nameof(meal));
        var dto = MealCatalogItemDto.FromModel(meal);
        await db.PutAsync(MealPath(meal.Id), dto);
        memory.Saved(dto.ToModel(meal.Id));
    }

    public async Task<MealCatalogItem> CreateMealAsync(MealCatalogItem meal)
    {
        meal.Name = NormalizeDisplayName(meal.Name);
        if (string.IsNullOrWhiteSpace(meal.Name)) throw new ArgumentException("Meal name is required.", nameof(meal));
        var existing = (await GetAllMealsAsync()).FirstOrDefault(x => NormalizeName(x.Name) == NormalizeName(meal.Name));
        if (existing is not null) return existing;
        meal.Id = string.IsNullOrWhiteSpace(meal.Id) ? Guid.NewGuid().ToString("N") : meal.Id;
        meal.CreatedAt = meal.CreatedAt == default ? DateTimeOffset.UtcNow : meal.CreatedAt;
        await UpsertMealAsync(meal);
        return meal;
    }

    // Of a meal somebody else added the database takes only the fields that were empty, so the rest must not travel along;
    // and what another phone changed meanwhile stays.
    public async Task UpdateMealAsync(MealCatalogItem meal)
    {
        if (string.IsNullOrWhiteSpace(meal.Id)) throw new ArgumentException("A meal ID is required.", nameof(meal));
        var before = memory.Find(meal.Id) ?? (await db.GetAsync<MealCatalogItemDto>(MealPath(meal.Id)))?.ToModel(meal.Id);
        if (before is null) { await UpsertMealAsync(meal); return; }
        var changes = Changes(before, meal);
        if (changes.Count == 0) return;
        await db.PatchAsync(MealPath(meal.Id), changes);
        memory.Saved(meal);
    }

    // The fields of the second that differ, as they are stored; null for one that is empty now.
    private static Dictionary<string, JsonNode?> Changes(MealCatalogItem before, MealCatalogItem after)
    {
        static JsonObject Stored(MealCatalogItem meal) => JsonSerializer.SerializeToNode(MealCatalogItemDto.FromModel(meal), Web)!.AsObject();
        // Firebase does not keep empty lists.
        static JsonNode? Value(JsonNode? node) => node is JsonArray { Count: 0 } ? null : node;
        var old = Stored(before);
        return Stored(after).Where(f => !JsonNode.DeepEquals(Value(f.Value), Value(old[f.Key]))).ToDictionary(f => f.Key, f => Value(f.Value)?.DeepClone());
    }

    private Task<bool?>? admin;

    public async Task<bool> MayChangeAsync(MealCatalogItem meal)
    {
        if ((await auth.GetCurrentUserAsync())?.Uid is not { Length: > 0 } user) return false;
        return meal.CreatedBy == user || !await auth.IsDatabaseProtectedAsync() || await IsAdminAsync();
    }

    // admins/{uid} is written by hand in the Firebase console (docs/accounts.md).
    private async Task<bool> IsAdminAsync()
    {
        if (admin is null or { IsCompletedSuccessfully: true, Result: null }) admin = AskWhetherAdminAsync();
        return await admin == true;
    }

    // Null when it could not be asked, which is not kept.
    private async Task<bool?> AskWhetherAdminAsync()
    {
        try { return auth.Uid is { } uid && await db.GetAsync<bool?>($"admins/{FirebaseRest.Key(uid)}") == true; }
        catch (HttpRequestException ex)
        {
            return ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? false : null;
        }
    }

    public async Task SaveStepsAsync(string mealId, List<RecipeStep> steps)
    {
        await db.PatchAsync(MealPath(mealId), new { steps });
        memory.StepsSaved(mealId, steps);
    }

    public async Task SeedCatalogAsync(List<MealCatalogItem> meals)
    {
        var existing = await GetAllMealsAsync();
        var existingNames = existing.Select(x => NormalizeName(x.Name)).ToHashSet(StringComparer.Ordinal);
        var existingIds = existing.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var patched = false;
        foreach (var seed in meals)
        {
            if (existingIds.Contains(seed.Id) || existingNames.Contains(NormalizeName(seed.Name)))
            {
                patched |= await BackfillNutritionAsync(existing, seed);
                continue;
            }
            seed.IsSeed = true;
            seed.CreatedAt = seed.CreatedAt == default ? DateTimeOffset.UtcNow : seed.CreatedAt;
            await UpsertMealAsync(seed);
        }
        if (patched) memory.Forget();   // backfills changed rows in place: read it all again next time
    }

    // A seed meal that already exists (same id, or a same-named older seed row) gets the
    // seed's nutrition, measured ingredients and slots, but only where it has none yet,
    // so values a user entered are never overwritten.
    private async Task<bool> BackfillNutritionAsync(List<MealCatalogItem> existing, MealCatalogItem seed)
    {
        if (seed.Nutrition is null && seed.IngredientLines.Count == 0) return false;
        var row = existing.FirstOrDefault(x => x.Id == seed.Id)
            ?? existing.FirstOrDefault(x => x.IsSeed && x.Language == seed.Language && NormalizeName(x.Name) == NormalizeName(seed.Name));
        if (row is null) return false;

        var patch = new Dictionary<string, object>();
        if (row.Nutrition is null && seed.Nutrition is not null) patch["nutrition"] = seed.Nutrition;
        if (row.IngredientLines.Count == 0 && seed.IngredientLines.Count > 0)
        {
            patch["ingredientLines"] = seed.IngredientLines;
            patch["servingsYield"] = seed.ServingsYield;
        }
        if (row.SuitableSlots.Count == 0 && seed.SuitableSlots.Count > 0) patch["suitableSlots"] = seed.SuitableSlots;
        if (row.PreparationMinutes is null && seed.PreparationMinutes is not null) patch["preparationMinutes"] = seed.PreparationMinutes;
        if (patch.Count == 0) return false;

        await db.PatchAsync(MealPath(row.Id), patch);
        // A later seed with the same name (an older row matched twice) must see this row as filled.
        if (patch.ContainsKey("nutrition")) row.Nutrition = seed.Nutrition;
        if (patch.ContainsKey("ingredientLines")) row.IngredientLines = seed.IngredientLines;
        return true;
    }

    private class MealCatalogItemDto
    {
        public string Name { get; set; } = string.Empty;
        public MealType MealType { get; set; }
        public List<string>? Ingredients { get; set; }
        public List<string>? SideDishes { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public bool IsSeed { get; set; }
        public List<string>? Tags { get; set; }
        public string PhotoUrl { get; set; } = string.Empty;
        public int? PreparationMinutes { get; set; }
        public bool IsArchived { get; set; }
        public string? Language { get; set; }
        public NutritionInfo? Nutrition { get; set; }
        public int? ServingsYield { get; set; }
        public List<IngredientLine>? IngredientLines { get; set; }
        public List<RecipeStep>? Steps { get; set; }
        public List<MealSlot>? SuitableSlots { get; set; }

        public static MealCatalogItemDto FromModel(MealCatalogItem m) => new()
        {
            Name = m.Name,
            MealType = m.MealType,
            Ingredients = m.Ingredients,
            SideDishes = m.SideDishes,
            CreatedAt = m.CreatedAt,
            CreatedBy = m.CreatedBy,
            IsSeed = m.IsSeed,
            Tags = m.Tags,
            PhotoUrl = m.PhotoUrl,
            PreparationMinutes = m.PreparationMinutes,
            IsArchived = m.IsArchived,
            Language = string.IsNullOrWhiteSpace(m.Language) ? "ar" : m.Language,
            Nutrition = m.Nutrition,
            ServingsYield = m.ServingsYield,
            IngredientLines = m.IngredientLines,
            Steps = m.Steps.Count > 0 ? m.Steps : null,
            SuitableSlots = m.SuitableSlots
        };

        public MealCatalogItem ToModel(string id) => new()
        {
            Id = id,
            Name = Name,
            MealType = MealType,
            Ingredients = Ingredients ?? new(),
            SideDishes = SideDishes ?? new(),
            CreatedAt = CreatedAt,
            CreatedBy = CreatedBy,
            IsSeed = IsSeed,
            Tags = Tags ?? new(),
            PhotoUrl = PhotoUrl,
            PreparationMinutes = PreparationMinutes,
            IsArchived = IsArchived,
            Language = string.IsNullOrWhiteSpace(Language) ? "ar" : Language,
            Nutrition = Nutrition,
            ServingsYield = ServingsYield is > 0 ? ServingsYield.Value : 1,
            IngredientLines = IngredientLines ?? new(),
            Steps = Steps ?? new(),
            SuitableSlots = SuitableSlots ?? new()
        };
    }

    private static string NormalizeName(string value) => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
    private static string NormalizeDisplayName(string value) => string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
