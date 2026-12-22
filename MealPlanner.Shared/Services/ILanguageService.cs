namespace MealPlanner.Shared.Services;
public interface ILanguageService
{
    Task<string> GetAsync();
    Task SetAsync(string language);
    /// <summary>False until a language was picked on this device; <see cref="GetAsync"/> answers Arabic until then.</summary>
    Task<bool> HasChosenAsync();
}
