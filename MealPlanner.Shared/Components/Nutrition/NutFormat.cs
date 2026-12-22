using System.Globalization;
using MealPlanner.Shared.Services;

namespace MealPlanner.Shared.Components.Nutrition;

/// <summary>Number formatting for nutrition values.</summary>
public static class NutFormat
{
    private static readonly CultureInfo Latin = CultureInfo.GetCultureInfo("en-US");

    // Arabic screens keep Western digits and separators, as everywhere else in the app.
    public static CultureInfo NumberCulture(this ILocalizationService loc) => loc.IsArabic ? Latin : loc.Culture;

    /// <summary>Whole number with the language's grouping: "1,950" / "1.950".</summary>
    public static string Num(this ILocalizationService loc, double value) =>
        Math.Round(value, MidpointRounding.AwayFromZero).ToString("N0", NumberCulture(loc));

    /// <summary>One decimal: "69.4" / "69,4".</summary>
    public static string Dec1(this ILocalizationService loc, double value) => value.ToString("N1", NumberCulture(loc));

    /// <summary>Servings: "1", "1.5" / "1,5".</summary>
    public static string Servings(this ILocalizationService loc, double value) =>
        value % 1 == 0 ? value.ToString("0", NumberCulture(loc)) : value.ToString("0.#", NumberCulture(loc));

    /// <summary>A value for an input field: no grouping, at most one decimal ("1950", "12,5").</summary>
    public static string Input(this ILocalizationService loc, double value) => value.ToString("0.#", NumberCulture(loc));

    /// <summary>
    /// Wraps a signed number ("−0.3", "+150") in left-to-right isolate marks, so in Arabic text the
    /// sign stays in front of the number instead of jumping to its end.
    /// </summary>
    public static string Isolate(string signedNumber) => "\u2066" + signedNumber + "\u2069";

    /// <summary>Somebody's words inside a sentence of the app: they keep their own direction.</summary>
    public static string IsolateText(string text) => "\u2068" + text + "\u2069";

    /// <summary>"×1.5" that stays "×1.5" inside right-to-left text.</summary>
    public static string Times(string value) => Isolate("×" + value);

    /// <summary>Parses what a user typed, accepting either decimal separator. Empty or invalid is null.</summary>
    public static double? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null;
    }
}
