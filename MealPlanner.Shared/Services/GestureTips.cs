using System.Text.Json;
using Microsoft.JSInterop;

namespace MealPlanner.Shared.Services;

/// <summary>
/// One-time tips that teach a gesture (swipe to buy, hold the water ring, drag a meal, fold a store). Each shows until the
/// user taps "Got it" or uses the gesture, then never again on this device (<c>nxtweek.tipsSeen</c>, a convenience only:
/// a cleared browser shows the tips once more).
/// </summary>
public sealed class GestureTips(IJSRuntime js)
{
    public const string SwipeBuy = "swipe-buy";
    public const string FoldStore = "fold-store";
    public const string HoldWater = "hold-water";
    public const string DragMeal = "drag-meal";
    private const string StorageKey = "nxtweek.tipsSeen";

    private HashSet<string>? seen;

    /// <summary>False until the seen list has been read, so no tip flashes for someone who has seen it.</summary>
    public bool IsLoaded => seen is not null;

    public event Action? Changed;

    public async Task LoadAsync()
    {
        if (seen is not null) return;
        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            seen = string.IsNullOrEmpty(json) ? new() : JsonSerializer.Deserialize<HashSet<string>>(json) ?? new();
        }
        catch { seen = new(); }
    }

    public bool ShouldShow(string id) => seen is not null && !seen.Contains(id);

    /// <summary>The first of <paramref name="ids"/> still to show, or null.</summary>
    public string? FirstToShow(params string?[] ids) => ids.FirstOrDefault(id => id is not null && ShouldShow(id));

    public async Task MarkSeenAsync(string id)
    {
        if (seen is null || !seen.Add(id)) return;
        Changed?.Invoke();
        try { await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(seen)); }
        catch { /* shown again next visit at worst */ }
    }
}
