using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using MealPlanner.Shared.Models;

namespace MealPlanner.Shared.Services;

/// <summary>
/// Dictionary-backed UI translation. Every user-facing string in the app belongs in
/// <see cref="Translations"/> with an entry for each supported language — never write an
/// inline `Loc.IsArabic ? "..." : "..."` ternary in a component, it silently breaks every
/// language that is not one of those two.
/// </summary>
public class LocalizationService : ILocalizationService
{
    public const string DefaultLanguage = "ar";

    private static readonly LanguageOption[] Languages =
    [
        new("ar", "العربية", "🇸🇾", "rtl"),
        new("en", "English", "🇬🇧", "ltr"),
        new("de", "Deutsch", "🇩🇪", "ltr")
    ];

    /// <summary>Every language code the app ships, for callers that need the set
    /// without depending on an instance (catalog seeding, for example).</summary>

    /// <summary>Tried in order when a key has no entry for the active language.</summary>
    private static readonly string[] FallbackChain = ["en", "ar"];

    private readonly ILanguageService? _languageService;
    private string _currentLanguage = DefaultLanguage;
    private bool _initialized;

    public LocalizationService(ILanguageService? languageService = null)
    {
        _languageService = languageService;
    }

    public string CurrentLanguage => _currentLanguage;
    public IReadOnlyList<LanguageOption> AvailableLanguages => Languages;

    public bool IsArabic => _currentLanguage == "ar";
    public bool IsRtl => Direction == "rtl";
    public string Direction => Current.Direction;
    public CultureInfo Culture => CultureFor(_currentLanguage);

    public event Action? OnLanguageChanged;

    private LanguageOption Current =>
        Languages.FirstOrDefault(l => l.Code == _currentLanguage) ?? Languages[0];

    public static bool IsSupported(string? language) =>
        !string.IsNullOrWhiteSpace(language) && Languages.Any(l => l.Code == language);

    public string this[string key] => T(key);

    public string T(string key)
    {
        if (!Translations.TryGetValue(key, out var dict)) return key;
        if (dict.TryGetValue(_currentLanguage, out var val) && !string.IsNullOrEmpty(val)) return val;
        foreach (var fallback in FallbackChain)
        {
            if (dict.TryGetValue(fallback, out var alt) && !string.IsNullOrEmpty(alt)) return alt;
        }
        return key;
    }

    /// <summary>
    /// Formats a translation that carries positional placeholders. Word order differs
    /// between the supported languages, so translated sentences use {0}/{1} rather than
    /// string concatenation at the call site.
    /// </summary>
    public string T(string key, params object[] args)
    {
        var template = T(key);
        if (args is null || args.Length == 0) return template;
        try { return string.Format(Culture, template, args); }
        catch (FormatException) { return template; }
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        if (_languageService is not null)
        {
            try
            {
                var saved = await _languageService.GetAsync();
                if (IsSupported(saved)) _currentLanguage = saved;
            }
            catch
            {
                _currentLanguage = DefaultLanguage;
            }
        }
        _initialized = true;
    }

    public async Task SetLanguageAsync(string language)
    {
        if (!IsSupported(language)) language = DefaultLanguage;
        if (_currentLanguage == language && _initialized) return;

        _currentLanguage = language;
        _initialized = true;

        if (_languageService is not null)
        {
            try { await _languageService.SetAsync(language); }
            catch { /* ignore storage failures in tests/ssr */ }
        }

        OnLanguageChanged?.Invoke();
    }

    // ---------------------------------------------------------------- dates

    private static readonly string[] ArabicDays = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];
    private static readonly string[] EnglishDays = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    private static readonly string[] GermanDays = ["Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag"];

    private static readonly string[] ArabicShortDays = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];
    private static readonly string[] EnglishShortDays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    private static readonly string[] GermanShortDays = ["So", "Mo", "Di", "Mi", "Do", "Fr", "Sa"];

    private static readonly string[] ArabicMonths = ["كانون الثاني", "شباط", "آذار", "نيسان", "أيار", "حزيران", "تموز", "آب", "أيلول", "تشرين الأول", "تشرين الثاني", "كانون الأول"];
    private static readonly string[] EnglishMonths = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    private static readonly string[] GermanMonths = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    private static readonly string[] EnglishShortMonths = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    private static readonly string[] GermanShortMonths = ["Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sep.", "Okt.", "Nov.", "Dez."];

    private static CultureInfo CultureFor(string code) => code switch
    {
        "ar" => ArabicCulture,
        "de" => GermanCulture,
        _ => EnglishCulture
    };

    private static readonly CultureInfo ArabicCulture = CultureInfo.GetCultureInfo("ar-EG");
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    private string[] Days => _currentLanguage switch { "ar" => ArabicDays, "de" => GermanDays, _ => EnglishDays };
    private string[] ShortDays => _currentLanguage switch { "ar" => ArabicShortDays, "de" => GermanShortDays, _ => EnglishShortDays };
    private string[] Months => _currentLanguage switch { "ar" => ArabicMonths, "de" => GermanMonths, _ => EnglishMonths };

    public string GetDayName(DayOfWeek day) => Days[(int)day];
    public string GetDayName(DateOnly date) => GetDayName(date.DayOfWeek);
    public string GetShortDayName(DayOfWeek day) => ShortDays[(int)day];

    public string GetDayAbbr(DayOfWeek day, int length = 3)
    {
        var name = _currentLanguage == "ar" ? ArabicDays[(int)day] : ShortDays[(int)day];
        // Arabic day names all start with the article "ال"; the letters after it are what tell days apart.
        if (_currentLanguage == "ar" && name.StartsWith("ال")) name = name[2..];
        return name.Length <= length ? name : name[..length];
    }
    public string GetMonthName(int month) => Months[Math.Clamp(month, 1, 12) - 1];

    public string FormatDayDate(DateOnly date) => _currentLanguage switch
    {
        "ar" => $"{ArabicDays[(int)date.DayOfWeek]} {date.Day} {ArabicMonths[date.Month - 1]}",
        "de" => $"{GermanDays[(int)date.DayOfWeek]}, {date.Day}. {GermanShortMonths[date.Month - 1]}",
        _ => $"{EnglishDays[(int)date.DayOfWeek]}, {EnglishShortMonths[date.Month - 1]} {date.Day}"
    };

    public string FormatMonthYear(DateOnly date) => $"{GetMonthName(date.Month)} {date.Year}";

    public string GetMealTypeName(MealType type) => type switch
    {
        MealType.Meat => this["meal_meat"],
        MealType.Chicken => this["meal_chicken"],
        MealType.Fish => this["meal_fish"],
        MealType.Vegetarian => this["meal_vegetarian"],
        _ => type.ToString()
    };

    // ---------------------------------------------------------- translations

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.OrdinalIgnoreCase)
    {
        // Brand & shared
        ["app_title"] = new() { ["ar"] = "مكدوس", ["en"] = "Makdous", ["de"] = "Makdous" },
        ["loading"] = new() { ["ar"] = "جارِ التحميل...", ["en"] = "Loading...", ["de"] = "Wird geladen …" },
        ["save"] = new() { ["ar"] = "حفظ", ["en"] = "Save", ["de"] = "Speichern" },
        ["cancel"] = new() { ["ar"] = "إلغاء", ["en"] = "Cancel", ["de"] = "Abbrechen" },
        ["delete"] = new() { ["ar"] = "حذف", ["en"] = "Delete", ["de"] = "Löschen" },
        ["copy"] = new() { ["ar"] = "نسخ", ["en"] = "Copy", ["de"] = "Kopieren" },
        ["add"] = new() { ["ar"] = "إضافة", ["en"] = "Add", ["de"] = "Hinzufügen" },
        ["back"] = new() { ["ar"] = "السابق", ["en"] = "Back", ["de"] = "Zurück" },
        ["next"] = new() { ["ar"] = "التالي", ["en"] = "Next", ["de"] = "Weiter" },
        ["done"] = new() { ["ar"] = "تم ✓", ["en"] = "Done ✓", ["de"] = "Fertig ✓" },
        ["search"] = new() { ["ar"] = "بحث", ["en"] = "Search", ["de"] = "Suchen" },

        // Nav
        ["nav_week"] = new() { ["ar"] = "الأسبوع", ["en"] = "Week", ["de"] = "Woche" },
        ["nav_meals"] = new() { ["ar"] = "الوجبات", ["en"] = "Meals", ["de"] = "Gerichte" },
        // {0} = number of pending friend requests

        // Settings
        ["settings_title"] = new() { ["ar"] = "الإعدادات", ["en"] = "Settings", ["de"] = "Einstellungen" },
        ["settings_theme_title"] = new() { ["ar"] = "المظهر", ["en"] = "Appearance", ["de"] = "Darstellung" },
        ["settings_theme_system"] = new() { ["ar"] = "تلقائي", ["en"] = "Auto", ["de"] = "Automatisch" },
        ["settings_theme_light"] = new() { ["ar"] = "فاتح", ["en"] = "Light", ["de"] = "Hell" },
        ["settings_theme_dark"] = new() { ["ar"] = "داكن", ["en"] = "Dark", ["de"] = "Dunkel" },
        ["settings_advanced"] = new() { ["ar"] = "متقدم", ["en"] = "Advanced", ["de"] = "Erweitert" },
        ["settings_advanced_hint"] = new() { ["ar"] = "مفتاح Gemini، النموذج، حول التطبيق والإصدار.", ["en"] = "Gemini key, model, About and version.", ["de"] = "Gemini-Schlüssel, Modell, Info und Version." },
        ["settings_lang_title"] = new() { ["ar"] = "لغة التطبيق", ["en"] = "App Language", ["de"] = "App-Sprache" },
        ["settings_username_title"] = new() { ["ar"] = "اسم المستخدم", ["en"] = "Username", ["de"] = "Benutzername" },
        ["settings_username_prompt"] = new() { ["ar"] = "اختر اسماً قبل إرسال أو قبول طلبات الصداقة.", ["en"] = "Choose a name before sending or accepting friend requests.", ["de"] = "Wähle einen Namen, bevor du Freundschaftsanfragen sendest oder annimmst." },
        ["settings_username_change"] = new() { ["ar"] = "تغيير اسم المستخدم", ["en"] = "Change username", ["de"] = "Benutzernamen ändern" },
        ["settings_username_choose"] = new() { ["ar"] = "اختر اسم مستخدم", ["en"] = "Choose username", ["de"] = "Benutzernamen wählen" },
        ["settings_username_placeholder"] = new() { ["ar"] = "مثال: rami_food", ["en"] = "e.g. rami_food", ["de"] = "z. B. rami_food" },
        ["settings_username_available"] = new() { ["ar"] = "اسم المستخدم متاح ✓", ["en"] = "Username is available ✓", ["de"] = "Benutzername ist frei ✓" },
        ["settings_username_taken"] = new() { ["ar"] = "اسم المستخدم مستخدم بالفعل.", ["en"] = "Username is already taken.", ["de"] = "Dieser Benutzername ist bereits vergeben." },
        ["settings_username_saved"] = new() { ["ar"] = "تم حفظ اسم المستخدم ✨", ["en"] = "Username saved successfully ✨", ["de"] = "Benutzername gespeichert ✨" },
        ["settings_username_copied"] = new() { ["ar"] = "تم نسخ اسم المستخدم.", ["en"] = "Username copied.", ["de"] = "Benutzername kopiert." },
        ["settings_install_title"] = new() { ["ar"] = "تثبيت على الشاشة الرئيسية", ["en"] = "Install on Home Screen", ["de"] = "Zum Startbildschirm hinzufügen" },
        ["settings_install_desc"] = new() { ["ar"] = "أضف مكدوس إلى شاشة هاتفك الرئيسية لفتحه كتطبيق سريع على أندرويد وiPhone.", ["en"] = "Add Makdous to your home screen for quick access on Android & iPhone.", ["de"] = "Füge Makdous zu deinem Startbildschirm hinzu — schneller Zugriff auf Android und iPhone." },

        // Week page
        // {0} = weekday name
        ["week_add_meal"] = new() { ["ar"] = "أضف وجبة", ["en"] = "Add a meal", ["de"] = "Gericht hinzufügen" },
        // {0} = the past weekdays, already joined
        // joins a list of names: "Mon, Tue" / "الاثنين والثلاثاء"
        ["meal_remove_favorite_short"] = new() { ["ar"] = "إزالة من المفضلة", ["en"] = "Remove from favorites", ["de"] = "Aus Favoriten entfernen" },
        ["week_prev"] = new() { ["ar"] = "الأسبوع السابق", ["en"] = "Previous Week", ["de"] = "Vorige Woche" },
        ["week_next"] = new() { ["ar"] = "الأسبوع القادم", ["en"] = "Next Week", ["de"] = "Nächste Woche" },

        // Month page
        ["month_prev"] = new() { ["ar"] = "الشهر السابق", ["en"] = "Previous Month", ["de"] = "Voriger Monat" },
        ["month_next"] = new() { ["ar"] = "الشهر القادم", ["en"] = "Next Month", ["de"] = "Nächster Monat" },
        ["month_seg_week"] = new() { ["ar"] = "أسبوع", ["en"] = "Week", ["de"] = "Woche" },
        ["month_seg_month"] = new() { ["ar"] = "شهر", ["en"] = "Month", ["de"] = "Monat" },
        ["month_today"] = new() { ["ar"] = "اليوم", ["en"] = "today", ["de"] = "heute" },
        ["month_open_details"] = new() { ["ar"] = "فتح التفاصيل", ["en"] = "Open details", ["de"] = "Details öffnen" },

        // Meals page
        ["meals_title"] = new() { ["ar"] = "الوجبات", ["en"] = "Meals", ["de"] = "Gerichte" },
        ["meals_search_placeholder"] = new() { ["ar"] = "ابحث عن وجبة أو مكون...", ["en"] = "Search meals or ingredients...", ["de"] = "Gericht oder Zutat suchen …" },
        ["meals_filter_all"] = new() { ["ar"] = "الكل", ["en"] = "All", ["de"] = "Alle" },
        ["meal_meat"] = new() { ["ar"] = "لحوم", ["en"] = "Meat", ["de"] = "Fleisch" },
        ["meal_chicken"] = new() { ["ar"] = "دواجن", ["en"] = "Chicken", ["de"] = "Geflügel" },
        ["meal_fish"] = new() { ["ar"] = "مأكولات بحرية", ["en"] = "Fish & Seafood", ["de"] = "Fisch & Meeresfrüchte" },
        ["meal_vegetarian"] = new() { ["ar"] = "نباتي", ["en"] = "Vegetarian", ["de"] = "Vegetarisch" },
        // {0} = number of meals shown
        ["meals_empty_title"] = new() { ["ar"] = "لم يتم العثور على وجبات", ["en"] = "No meals found", ["de"] = "Keine Gerichte gefunden" },
        ["meals_empty_desc"] = new() { ["ar"] = "جرّب تغيير كلمات البحث أو الفلاتر", ["en"] = "Try changing your search terms or filters", ["de"] = "Ändere deine Suchbegriffe oder Filter" },
        ["meals_new_meal"] = new() { ["ar"] = "وجبة جديدة", ["en"] = "New Meal", ["de"] = "Neues Gericht" },
        ["meals_new_meal_eyebrow"] = new() { ["ar"] = "أضفها مرة واحدة لتصبح متاحة للجميع", ["en"] = "Add it once to make it available to all", ["de"] = "Einmal anlegen — für alle verfügbar" },
        // {0} = day, e.g. "الجمعة 9"
        ["meals_pick_for_day"] = new() { ["ar"] = "اختر وجبة ليوم {0}", ["en"] = "Pick a meal for {0}", ["de"] = "Gericht für {0} wählen" },
        // {0} = day
        ["meals_add_to_named_day"] = new() { ["ar"] = "أضف إلى {0}", ["en"] = "Add to {0}", ["de"] = "Zu {0} hinzufügen" },
        ["done_action"] = new() { ["ar"] = "تم", ["en"] = "Done", ["de"] = "Fertig" },
        ["meals_meal_name"] = new() { ["ar"] = "اسم الوجبة", ["en"] = "Meal name", ["de"] = "Name des Gerichts" },
        ["meals_meal_type"] = new() { ["ar"] = "نوع الوجبة", ["en"] = "Meal type", ["de"] = "Art des Gerichts" },
        ["meals_name_required"] = new() { ["ar"] = "أدخل اسم الوجبة.", ["en"] = "Enter meal name.", ["de"] = "Bitte einen Namen eingeben." },
        ["meals_save_and_select"] = new() { ["ar"] = "حفظ واختيار الوجبة", ["en"] = "Save and Select Meal", ["de"] = "Speichern und auswählen" },
        ["meals_edit_meal"] = new() { ["ar"] = "تعديل الوجبة", ["en"] = "Edit Meal", ["de"] = "Gericht bearbeiten" },
        ["meals_edit_eyebrow"] = new() { ["ar"] = "عدّل التفاصيل أو استخدمها في خطتك", ["en"] = "Edit details or use it in your plan", ["de"] = "Details ändern oder ins Wochenmenü übernehmen" },
        ["meals_save_changes"] = new() { ["ar"] = "حفظ التعديلات", ["en"] = "Save Changes", ["de"] = "Änderungen speichern" },
        ["meals_hide_meal"] = new() { ["ar"] = "إخفاء الوجبة من المكتبة", ["en"] = "Hide meal from library", ["de"] = "Gericht aus der Bibliothek ausblenden" },
        ["meals_meal_updated"] = new() { ["ar"] = "تم حفظ تعديلات الوجبة ✨", ["en"] = "Meal updated successfully ✨", ["de"] = "Gericht aktualisiert ✨" },
        ["meals_add_to_day"] = new() { ["ar"] = "أضف هذه الوجبة لأي يوم؟", ["en"] = "Add this meal to which day?", ["de"] = "An welchem Tag soll es gekocht werden?" },
        // {0} = meal name, {1} = day name
        ["meals_added_toast"] = new() { ["ar"] = "تمت إضافة {0} إلى {1}", ["en"] = "Added {0} to {1}", ["de"] = "{0} für {1} eingeplant" },
        // {0} = error message
        ["meals_assign_error"] = new() { ["ar"] = "حدث خطأ أثناء الإضافة: {0}", ["en"] = "Error assigning meal: {0}", ["de"] = "Fehler beim Einplanen: {0}" },

        // Meal card / details
        ["meal_ingredients"] = new() { ["ar"] = "المكونات", ["en"] = "Ingredients", ["de"] = "Zutaten" },
        ["meal_favorite"] = new() { ["ar"] = "المفضلة", ["en"] = "Favorite", ["de"] = "Favorit" },
        ["meal_no_ingredients"] = new() { ["ar"] = "لم يتم تحديد مكونات بعد لهذه الوجبة.", ["en"] = "No ingredients specified yet.", ["de"] = "Für dieses Gericht sind noch keine Zutaten hinterlegt." },
        ["meal_ingredients_hint"] = new() { ["ar"] = "أضف للمشتريات بلمسة", ["en"] = "Add to shopping with a tap", ["de"] = "Mit einem Tipp zum Einkauf" },
        ["meal_on_list"] = new() { ["ar"] = "على قائمتك", ["en"] = "On your list", ["de"] = "Auf deiner Liste" },
        // {0} = ingredient
        ["meal_add_ingredient_to_list"] = new() { ["ar"] = "أضف {0} إلى المشتريات", ["en"] = "Add {0} to shopping", ["de"] = "{0} zum Einkauf hinzufügen" },
        // {0} = ingredient, {1} = shopping list name
        ["meal_ingredient_added"] = new() { ["ar"] = "أُضيف {0} إلى {1}", ["en"] = "Added {0} to {1}", ["de"] = "{0} zu {1} hinzugefügt" },
        ["meal_serves_with"] = new() { ["ar"] = "يُقدَّم مع", ["en"] = "Serves with", ["de"] = "Dazu passt" },
        ["meal_add_to_day_label"] = new() { ["ar"] = "أضف إلى يوم", ["en"] = "Add to a day", ["de"] = "Zu einem Tag hinzufügen" },
        // {0} = day, e.g. "الأربعاء 14"
        ["meal_add_photo"] = new() { ["ar"] = "إضافة صورة", ["en"] = "Add photo", ["de"] = "Foto hinzufügen" },
        ["meal_change_photo"] = new() { ["ar"] = "تغيير الصورة", ["en"] = "Change photo", ["de"] = "Foto ändern" },
        ["meal_remove_photo"] = new() { ["ar"] = "حذف الصورة", ["en"] = "Remove photo", ["de"] = "Foto entfernen" },
        ["meal_photo_failed"] = new() { ["ar"] = "تعذّر حفظ الصورة.", ["en"] = "Couldn't save the photo.", ["de"] = "Das Foto konnte nicht gespeichert werden." },
        ["meal_photo_private"] = new() { ["ar"] = "الصورة تظهر لك فقط", ["en"] = "Only you see this photo", ["de"] = "Nur du siehst dieses Foto" },
        ["meal_edit"] = new() { ["ar"] = "تعديل", ["en"] = "Edit", ["de"] = "Bearbeiten" },
        ["meal_close"] = new() { ["ar"] = "إغلاق", ["en"] = "Close", ["de"] = "Schließen" },
        ["meal_not_found"] = new() { ["ar"] = "لم يتم العثور على تفاصيل الوجبة.", ["en"] = "Meal details not found.", ["de"] = "Details zum Gericht nicht gefunden." },
        ["meal_back_home"] = new() { ["ar"] = "العودة للرئيسية", ["en"] = "Back to Home", ["de"] = "Zurück zur Startseite" },

        // Selected day header

        // Shopping
        // {0} = number of ingredients added, {1} = shopping list name
        ["shopping_title"] = new() { ["ar"] = "المشتريات", ["en"] = "Shopping", ["de"] = "Einkauf" },
        ["shopping_add_store"] = new() { ["ar"] = "أضف متجرًا", ["en"] = "Add Store", ["de"] = "Geschäft hinzufügen" },
        // {0} = store name
        ["shopping_delete_store_named"] = new() { ["ar"] = "حذف {0}", ["en"] = "Delete {0}", ["de"] = "{0} löschen" },
        // {0} = store name
        ["shopping_add_item"] = new() { ["ar"] = "أضف عنصرًا", ["en"] = "Add item", ["de"] = "Artikel hinzufügen" },
        ["shopping_new_store"] = new() { ["ar"] = "متجر جديد", ["en"] = "New Store", ["de"] = "Neues Geschäft" },
        ["shopping_new_store_eyebrow"] = new() { ["ar"] = "رتّب مشترياتك بالطريقة التي تناسبك", ["en"] = "Organize your shopping the way you like", ["de"] = "Ordne deinen Einkauf so, wie es dir passt" },
        ["shopping_store_placeholder"] = new() { ["ar"] = "اسم المتجر، مثل كارفور أو بنده", ["en"] = "Store name, e.g. Walmart", ["de"] = "Name des Geschäfts, z. B. REWE" },
        // {0} = items left to buy, {1} = number of stores
        // {0} = bought count, {1} = total
        // {0} = bought count
        ["shopping_store_options"] = new() { ["ar"] = "خيارات المتجر", ["en"] = "Store options", ["de"] = "Geschäftsoptionen" },
        ["shopping_which_store"] = new() { ["ar"] = "أي متجر؟", ["en"] = "Which store?", ["de"] = "Welches Geschäft?" },
        ["shopping_item_name"] = new() { ["ar"] = "اسم العنصر", ["en"] = "Item name", ["de"] = "Artikelname" },
        ["shopping_quantity"] = new() { ["ar"] = "الكمية", ["en"] = "Quantity", ["de"] = "Menge" },
        ["shopping_unit"] = new() { ["ar"] = "الوحدة", ["en"] = "Unit", ["de"] = "Einheit" },
        ["shopping_unit_placeholder"] = new() { ["ar"] = "الوحدة (كغ، لتر، حزمة…)", ["en"] = "Unit (kg, l, bunch…)", ["de"] = "Einheit (kg, l, Bund …)" },
        ["shopping_increase"] = new() { ["ar"] = "زيادة", ["en"] = "Increase", ["de"] = "Mehr" },
        ["shopping_decrease"] = new() { ["ar"] = "إنقاص", ["en"] = "Decrease", ["de"] = "Weniger" },
        // {0} = meal name
        // {0} = number added, {1} = store name
        ["aisle_produce"] = new() { ["ar"] = "خضار وفواكه", ["en"] = "Fruit and vegetables", ["de"] = "Obst und Gemüse" },
        ["aisle_bakery"] = new() { ["ar"] = "مخبوزات", ["en"] = "Bakery", ["de"] = "Backwaren" },
        ["aisle_dairy"] = new() { ["ar"] = "ألبان وبيض", ["en"] = "Dairy and eggs", ["de"] = "Milch und Eier" },
        ["aisle_meat"] = new() { ["ar"] = "لحوم وأسماك", ["en"] = "Meat and fish", ["de"] = "Fleisch und Fisch" },
        ["aisle_pantry"] = new() { ["ar"] = "مواد جافة", ["en"] = "Pantry", ["de"] = "Vorrat" },
        ["aisle_other"] = new() { ["ar"] = "أخرى", ["en"] = "Other", ["de"] = "Sonstiges" },

        // Friends
        ["friends_title"] = new() { ["ar"] = "الأصدقاء", ["en"] = "Friends", ["de"] = "Freunde" },
        ["friends_subtitle"] = new() { ["ar"] = "خطّطوا أسبوعكم معاً", ["en"] = "Plan your week together", ["de"] = "Plant eure Woche gemeinsam" },

        // Recover
        // {0} = username

        // The Home Screen: the offer, the guide (button names between asterisks), and the steps after signing in (Components/Install)
        ["offer_install_title"] = new() { ["ar"] = "مكدوس على بُعد نقرة", ["en"] = "Keep Makdous one tap away", ["de"] = "Makdous mit einem Tipp öffnen" },
        ["offer_install_text"] = new() { ["ar"] = "بملء الشاشة، وخطتك أمامك حتى دون اتصال.", ["en"] = "It opens full screen and shows your plan even offline.", ["de"] = "Im Vollbild, und deinen Plan siehst du auch offline." },
        ["offer_install_later"] = new() { ["ar"] = "يمكنك إضافته في أي وقت من الإعدادات.", ["en"] = "You can add it any time in Settings.", ["de"] = "Das geht jederzeit in den Einstellungen." },
        ["offer_account_title"] = new() { ["ar"] = "حافظ على خطتك", ["en"] = "Keep your plan safe", ["de"] = "Damit dein Plan nicht verloren geht" },
        ["offer_account_text"] = new() { ["ar"] = "لا يفتحها إلا هذا الجهاز. بالبريد وكلمة المرور تفتحها على جهاز جديد أيضاً.", ["en"] = "Only this device can open it. An email and a password open it on a new one too.", ["de"] = "Nur dieses Gerät kann ihn öffnen. Mit E-Mail und Passwort öffnest du ihn auch auf einem neuen." },
        ["offer_account_later"] = new() { ["ar"] = "يمكنك حماية حسابك في أي وقت من الإعدادات.", ["en"] = "You can protect your account any time in Settings.", ["de"] = "Dein Konto kannst du jederzeit in den Einstellungen schützen." },
        ["inst_show"] = new() { ["ar"] = "أرني الطريقة", ["en"] = "Show me how", ["de"] = "So geht's" },
        ["inst_install"] = new() { ["ar"] = "تثبيت", ["en"] = "Install", ["de"] = "Installieren" },
        ["inst_four"] = new() { ["ar"] = "أربع خطوات في {0}", ["en"] = "Four taps in {0}", ["de"] = "Vier Schritte in {0}" },
        ["inst_three"] = new() { ["ar"] = "ثلاث خطوات في {0}", ["en"] = "Three taps in {0}", ["de"] = "Drei Schritte in {0}" },
        ["inst_menu"] = new() { ["ar"] = "أضفه من قائمة المتصفح", ["en"] = "Add it from your browser's menu", ["de"] = "Über das Menü des Browsers hinzufügen" },
        ["inst_inapp"] = new() { ["ar"] = "افتح هذه الصفحة في Safari أولاً", ["en"] = "First, open this page in Safari", ["de"] = "Öffne diese Seite zuerst in Safari" },
        ["inst_button"] = new() { ["ar"] = "تثبيت مكدوس", ["en"] = "Install Makdous", ["de"] = "Makdous installieren" },
        ["inst_installed"] = new() { ["ar"] = "تم تثبيت مكدوس", ["en"] = "Makdous is installed", ["de"] = "Makdous ist installiert" },
        ["inst_video"] = new() { ["ar"] = "إضافة مكدوس إلى الشاشة الرئيسية في Safari", ["en"] = "Adding Makdous to the Home Screen in Safari", ["de"] = "Makdous in Safari zum Home-Bildschirm hinzufügen" },
        ["inst_play"] = new() { ["ar"] = "تشغيل الفيديو أو إيقافه", ["en"] = "Play or pause the video", ["de"] = "Video abspielen oder anhalten" },
        ["inst_step_lines"] = new() { ["ar"] = "اضغط *الخطوط* بجانب العنوان", ["en"] = "Tap the *lines* next to the address", ["de"] = "Tippe auf die *Linien* neben der Adresse" },
        ["inst_step_dots"] = new() { ["ar"] = "اضغط *النقاط الثلاث* بجانب العنوان", ["en"] = "Tap the *three dots* next to the address", ["de"] = "Tippe auf die *drei Punkte* neben der Adresse" },
        ["inst_step_share"] = new() { ["ar"] = "اضغط *مشاركة*", ["en"] = "Tap *Share*", ["de"] = "Tippe auf *Teilen*" },
        ["inst_step_share_bar"] = new() { ["ar"] = "اضغط *مشاركة* في الشريط أسفل الشاشة", ["en"] = "Tap *Share* in the bar at the bottom", ["de"] = "Tippe unten in der Leiste auf *Teilen*" },
        ["inst_step_share_top"] = new() { ["ar"] = "اضغط *مشاركة* أعلى الشاشة", ["en"] = "Tap *Share* at the top of the screen", ["de"] = "Tippe oben auf *Teilen*" },
        ["inst_step_share_address"] = new() { ["ar"] = "اضغط *مشاركة* بجانب العنوان", ["en"] = "Tap *Share* next to the address", ["de"] = "Tippe neben der Adresse auf *Teilen*" },
        ["inst_step_share_menu"] = new() { ["ar"] = "افتح قائمة المتصفح واضغط *مشاركة*", ["en"] = "Open the browser's menu and tap *Share*", ["de"] = "Öffne das Menü des Browsers und tippe auf *Teilen*" },
        ["inst_step_add"] = new() { ["ar"] = "انزل في القائمة واضغط *إضافة إلى الشاشة الرئيسية*", ["en"] = "Scroll down and tap *Add to Home Screen*", ["de"] = "Scrolle nach unten und tippe auf *Zum Home-Bildschirm*" },
        ["inst_step_confirm"] = new() { ["ar"] = "اضغط *إضافة*", ["en"] = "Tap *Add*", ["de"] = "Tippe auf *Hinzufügen*" },
        ["inst_step_confirm_app"] = new() { ["ar"] = "اترك *فتح كتطبيق ويب* مفعّلاً واضغط *إضافة*", ["en"] = "Leave *Open as Web App* on and tap *Add*", ["de"] = "Lass *Als Web-App öffnen* an und tippe auf *Hinzufügen*" },
        ["inst_step_app_menu"] = new() { ["ar"] = "افتح قائمة التطبيق الذي أنت فيه، وغالباً تكون *ثلاث نقاط*", ["en"] = "Open the menu of the app you are in, often *three dots*", ["de"] = "Öffne das Menü der App, in der du gerade bist, oft *drei Punkte*" },
        ["inst_step_open_safari"] = new() { ["ar"] = "اختر *فتح في Safari* أو *فتح في المتصفح*", ["en"] = "Choose *Open in Safari* or *Open in browser*", ["de"] = "Wähle *In Safari öffnen* oder *Im Browser öffnen*" },
        ["inst_step_again"] = new() { ["ar"] = "هناك في الإعدادات، اضغط *تثبيت على الشاشة الرئيسية*", ["en"] = "There, open Settings and tap *Install on Home Screen*", ["de"] = "Öffne dort die Einstellungen und tippe auf *Zum Startbildschirm hinzufügen*" },
        ["inst_tip_lines"] = new() { ["ar"] = "لا ترى الخطوط؟ اضغط «مشاركة» مباشرة. القائمة قصيرة؟ اضغط «عرض المزيد».", ["en"] = "No lines? Tap Share instead. Short list? Tap View More.", ["de"] = "Keine Linien? Tippe gleich auf „Teilen“. Kurze Liste? Tippe auf „Mehr anzeigen“." },
        ["inst_tip_dots"] = new() { ["ar"] = "لا ترى النقاط الثلاث؟ اضغط «مشاركة» مباشرة.", ["en"] = "No three dots? Tap Share instead.", ["de"] = "Keine drei Punkte? Tippe gleich auf „Teilen“." },
        ["inst_tip_edit"] = new() { ["ar"] = "ليست في القائمة؟ اضغط «تعديل الإجراءات» في آخرها.", ["en"] = "Not in the list? Tap Edit Actions at the end of it.", ["de"] = "Nicht in der Liste? Tippe ganz unten auf „Aktionen bearbeiten“." },
        ["inst_plan"] = new() { ["ar"] = "يبدأ التطبيق على الشاشة الرئيسية فارغاً. لنقل خطتك إليه، احمِ حسابك هنا أولاً ثم سجّل الدخول هناك.", ["en"] = "The Home Screen app starts empty. To bring your plan along, protect your account here first, then sign in there.", ["de"] = "Die App auf dem Home-Bildschirm ist zuerst leer. Damit dein Plan mitkommt, schütze hier dein Konto und melde dich dann dort an." },
        ["inst_plan_signed_in"] = new() { ["ar"] = "في التطبيق على الشاشة الرئيسية، سجّل الدخول مرة أخرى لتظهر خطتك.", ["en"] = "In the Home Screen app, sign in once more to see your plan.", ["de"] = "Melde dich in der App auf dem Home-Bildschirm noch einmal an, dann ist dein Plan da." },
        ["inst_none_text"] = new() { ["ar"] = "ابحث في قائمة المتصفح عن «تثبيت التطبيق» أو «إضافة إلى الشاشة الرئيسية». إن لم تجدها، افتح مكدوس في Chrome أو Edge أو Safari. وإذا كان مثبتاً بالفعل فلن يعرضه المتصفح مرة أخرى.", ["en"] = "Look for Install app or Add to Home Screen. If it isn't there, open Makdous in Chrome, Edge or Safari. If it's already installed, the browser doesn't offer it again.", ["de"] = "Suche nach „App installieren“ oder „Zum Startbildschirm hinzufügen“. Fehlt das, öffne Makdous in Chrome, Edge oder Safari. Ist es schon installiert, bietet der Browser es nicht noch einmal an." },
        ["inst_button_text"] = new() { ["ar"] = "تصبح له أيقونته الخاصة، ويفتح في نافذته، وترى خطتك حتى دون اتصال.", ["en"] = "It gets its own icon, opens in its own window and shows your plan even offline.", ["de"] = "Es bekommt ein eigenes Symbol, öffnet sich im eigenen Fenster und zeigt deinen Plan auch offline." },
        ["inst_installed_text"] = new() { ["ar"] = "افتحه من أيقونته الخاصة.", ["en"] = "Open it from its own icon.", ["de"] = "Öffne es über sein eigenes Symbol." },
        ["next_title"] = new() { ["ar"] = "ماذا بعد؟", ["en"] = "What to do next", ["de"] = "So geht es weiter" },
        ["next_signed_in"] = new() { ["ar"] = "تم تسجيل الدخول بالبريد {0}.", ["en"] = "You're signed in as {0}.", ["de"] = "Du bist als {0} angemeldet." },
        ["next_add"] = new() { ["ar"] = "أضف مكدوس إلى الشاشة الرئيسية", ["en"] = "Add Makdous to your Home Screen", ["de"] = "Füge Makdous zum Home-Bildschirm hinzu" },
        ["next_open"] = new() { ["ar"] = "افتحه من هناك", ["en"] = "Open it from there", ["de"] = "Öffne es von dort" },
        ["next_again"] = new() { ["ar"] = "سجّل الدخول هناك مرة أخرى لتظهر خطتك", ["en"] = "Sign in once more there, and your plan appears", ["de"] = "Melde dich dort noch einmal an, dann ist dein Plan da" },
        ["next_phone"] = new() { ["ar"] = "على هاتفك، افتح {0} وسجّل الدخول بالحساب نفسه", ["en"] = "On your phone, open {0} and sign in with the same account", ["de"] = "Öffne auf deinem Handy {0} und melde dich mit demselben Konto an" },
        ["welc_title"] = new() { ["ar"] = "لديك خطة بالفعل؟", ["en"] = "Already have a plan?", ["de"] = "Hast du schon einen Plan?" },
        ["welc_text"] = new() { ["ar"] = "لهذا التطبيق بياناته الخاصة، منفصلة عن Safari. سجّل الدخول بالحساب نفسه لتظهر خطتك هنا. ليس لديك حساب؟ افتح مكدوس في Safari واحمِ حسابك أولاً.", ["en"] = "This app keeps its own data, apart from Safari. Sign in with the same account and your plan shows up here. No account yet? Protect it in Safari first.", ["de"] = "Diese App hat eigene Daten, getrennt von Safari. Melde dich mit demselben Konto an, dann ist dein Plan da. Noch kein Konto? Schütze es zuerst in Safari." },

        ["guest_name"] = new() { ["ar"] = "ضيف", ["en"] = "Guest", ["de"] = "Gast" },
        ["not_found"] = new() { ["ar"] = "عذراً، لا يوجد شيء على هذا العنوان.", ["en"] = "Sorry, there's nothing at this address.", ["de"] = "Unter dieser Adresse gibt es leider nichts." },
        ["friends_discoverable"] = new() { ["ar"] = "أشخاص على مكدوس", ["en"] = "People on Makdous", ["de"] = "Leute bei Makdous" },

        // Friends page

        // Friend week sync
        // {0} = friend's display name, {1} = the week's date range (e.g. "5 Oct – 11 Oct")
        // {0} = friend's display name
        // {0} = friend's display name
        ["friends_add_placeholder"] = new() { ["ar"] = "اسم أو رابط دعوة", ["en"] = "Username or invite link", ["de"] = "Name oder Einladungslink" },
        ["friends_send_request"] = new() { ["ar"] = "إرسال طلب", ["en"] = "Send request", ["de"] = "Anfrage senden" },
        ["friends_your_username"] = new() { ["ar"] = "اسم المستخدم الخاص بك", ["en"] = "Your username", ["de"] = "Dein Benutzername" },
        ["friends_need_username"] = new() { ["ar"] = "اختر اسم مستخدم من الإعدادات أولاً لتتمكن من إضافة الأصدقاء.", ["en"] = "Pick a username in Settings first so you can add friends.", ["de"] = "Wähle zuerst in den Einstellungen einen Benutzernamen, um Freunde hinzuzufügen." },
        ["friends_go_settings"] = new() { ["ar"] = "اذهب إلى الإعدادات", ["en"] = "Go to Settings", ["de"] = "Zu den Einstellungen" },
        ["friends_wants_to_add"] = new() { ["ar"] = "تريد إضافتك", ["en"] = "wants to add you", ["de"] = "möchte dich hinzufügen" },
        ["friends_accept"] = new() { ["ar"] = "قبول", ["en"] = "Accept", ["de"] = "Annehmen" },
        ["friends_decline"] = new() { ["ar"] = "رفض", ["en"] = "Decline", ["de"] = "Ablehnen" },
        ["friends_empty"] = new() { ["ar"] = "أرسل دعوة وابدآ التخطيط معاً.", ["en"] = "Send an invitation and start planning together.", ["de"] = "Schick eine Einladung und plant gemeinsam." },
        ["friends_planned_days"] = new() { ["ar"] = "{0} من 7 أيام مخططة", ["en"] = "{0} of 7 days planned", ["de"] = "{0} von 7 Tagen geplant" },
        ["friends_discover_hint"] = new() { ["ar"] = "أضفهم وشاهد أسبوعهم", ["en"] = "Add them to see their week", ["de"] = "Füge sie hinzu und sieh ihre Woche" },
        ["friends_add_named"] = new() { ["ar"] = "إضافة {0}", ["en"] = "Add {0}", ["de"] = "{0} hinzufügen" },
        ["friends_request_sent"] = new() { ["ar"] = "تم إرسال طلب الصداقة ✨", ["en"] = "Friend request sent ✨", ["de"] = "Freundschaftsanfrage gesendet ✨" },
        ["friends_request_sent_to"] = new() { ["ar"] = "تم إرسال طلب الصداقة إلى @{0} ✨", ["en"] = "Friend request sent to @{0} ✨", ["de"] = "Freundschaftsanfrage an @{0} gesendet ✨" },
        ["friends_now_friends"] = new() { ["ar"] = "صرتما أصدقاء الآن 🎉", ["en"] = "You're friends now 🎉", ["de"] = "Ihr seid jetzt befreundet 🎉" },
        ["friends_username_copied"] = new() { ["ar"] = "تم نسخ اسم المستخدم. أرسله لصديقك!", ["en"] = "Username copied. Send it to a friend!", ["de"] = "Benutzername kopiert. Schick ihn einem Freund!" },
        ["friends_copy_failed"] = new() { ["ar"] = "تعذر النسخ. يمكنك تحديد الاسم ونسخه.", ["en"] = "Couldn't copy. You can select the name and copy it.", ["de"] = "Kopieren fehlgeschlagen. Markiere den Namen und kopiere ihn." },
        ["signin_email"] = new() { ["ar"] = "البريد الإلكتروني", ["en"] = "Email", ["de"] = "E-Mail" },
        ["signin_invalid_email"] = new() { ["ar"] = "الرجاء إدخال بريد إلكتروني صحيح.", ["en"] = "Please enter a valid email address.", ["de"] = "Bitte gib eine gültige E-Mail-Adresse ein." },

        // AI assistant (a chat that discusses first, then proposes changes and saves them once the user agrees)
        ["ai_plan_default_shop_name"] = new() { ["ar"] = "قائمة التسوق", ["en"] = "Shopping List", ["de"] = "Einkaufsliste" },
        ["ai_new_chat"] = new() { ["ar"] = "محادثة جديدة", ["en"] = "New chat", ["de"] = "Neuer Chat" },
        ["ai_thinking_label"] = new() { ["ar"] = "جارٍ التفكير…", ["en"] = "Thinking…", ["de"] = "Denke nach …" },
        // {0} = number of changes
        // {0} = meal or item name
        // {0} = meals with their days
        // {0} = meal, {1} = weekday
        // {0} = items
        // {0} = shopping list name
        // {0} = shopping list name

        // AI assistant settings card

        // Nutrition on meals (3.0): values are per serving; estimates always show their badge
        ["nut_kcal"] = new() { ["ar"] = "سعرة", ["en"] = "kcal", ["de"] = "kcal" },
        ["nut_g"] = new() { ["ar"] = "غ", ["en"] = "g", ["de"] = "g" },
        ["nut_calories"] = new() { ["ar"] = "السعرات", ["en"] = "Calories", ["de"] = "Kalorien" },
        ["nut_protein"] = new() { ["ar"] = "بروتين", ["en"] = "Protein", ["de"] = "Eiweiß" },
        ["nut_carbs"] = new() { ["ar"] = "كربوهيدرات", ["en"] = "Carbs", ["de"] = "Kohlenhydrate" },
        ["nut_fat"] = new() { ["ar"] = "دهون", ["en"] = "Fat", ["de"] = "Fett" },
        ["nut_fibre"] = new() { ["ar"] = "ألياف", ["en"] = "Fibre", ["de"] = "Ballaststoffe" },
        ["nut_servings"] = new() { ["ar"] = "الحصص", ["en"] = "Servings", ["de"] = "Portionen" },
        ["nut_per_serving"] = new() { ["ar"] = "للحصة", ["en"] = "per serving", ["de"] = "pro Portion" },
        ["nut_none"] = new() { ["ar"] = "لا توجد قيم غذائية", ["en"] = "No nutrition yet", ["de"] = "Noch keine Nährwerte" },
        ["nut_none_body"] = new() { ["ar"] = "هذه الوجبة بلا قيم غذائية. قدّرها من المكوّنات أو أدخلها بنفسك.", ["en"] = "This meal has no nutrition values. Estimate them from the ingredients or enter them yourself.", ["de"] = "Dieses Gericht hat keine Nährwerte. Schätze sie aus den Zutaten oder trage sie selbst ein." },
        ["nut_estimate"] = new() { ["ar"] = "تقدير", ["en"] = "Estimate", ["de"] = "Schätzung" },
        ["nut_est_short"] = new() { ["ar"] = "تقديري", ["en"] = "est.", ["de"] = "gesch." },
        ["nut_manual"] = new() { ["ar"] = "أدخلتها بنفسك", ["en"] = "Entered by you", ["de"] = "Von dir eingegeben" },
        ["nut_edit"] = new() { ["ar"] = "تعديل", ["en"] = "Edit", ["de"] = "Bearbeiten" },
        ["nut_estimate_from"] = new() { ["ar"] = "قدّر من المكوّنات", ["en"] = "Estimate from ingredients", ["de"] = "Aus Zutaten schätzen" },
        ["nut_enter_manual"] = new() { ["ar"] = "أدخل يدوياً", ["en"] = "Enter manually", ["de"] = "Manuell eingeben" },
        ["nut_estimating"] = new() { ["ar"] = "جارٍ التقدير…", ["en"] = "Estimating…", ["de"] = "Schätze …" },
        // {0} = number of ingredients
        ["nut_estimate_note"] = new() { ["ar"] = "تقدير بالذكاء الاصطناعي من {0} مكوّنات. راجع القيم وعدّلها.", ["en"] = "AI estimate from {0} ingredients. Check the values and adjust them.", ["de"] = "KI-Schätzung aus {0} Zutaten. Prüfe die Werte und passe sie an." },
        // {0} = kcal from 4·protein + 4·carbs + 9·fat
        ["nut_macros_sum"] = new() { ["ar"] = "مجموع الماكروز {0} سعرة", ["en"] = "Macros add up to {0} kcal", ["de"] = "Makros ergeben {0} kcal" },
        ["nut_yield"] = new() { ["ar"] = "الوصفة تكفي", ["en"] = "Recipe makes", ["de"] = "Rezept ergibt" },
        // {0} = preparation minutes
        ["nut_minutes"] = new() { ["ar"] = "{0} د", ["en"] = "{0} min", ["de"] = "{0} Min." },
        ["nut_saved"] = new() { ["ar"] = "تم الحفظ", ["en"] = "Saved", ["de"] = "Gespeichert" },

        // Slots, targets panel, slot and quick-add sheets, profile and account (3.0)
        ["nut_slot_Meal1"] = new() { ["ar"] = "الوجبة 1", ["en"] = "Meal 1", ["de"] = "Mahlzeit 1" },
        ["nut_slot_PostWorkout"] = new() { ["ar"] = "سناك العصر", ["en"] = "Afternoon snack", ["de"] = "Nachmittagssnack" },
        ["nut_slot_Dinner"] = new() { ["ar"] = "العشاء", ["en"] = "Dinner", ["de"] = "Abendessen" },
        ["nut_slot_Snack"] = new() { ["ar"] = "سناك المساء", ["en"] = "Evening snack", ["de"] = "Abendsnack" },
        ["nut_today"] = new() { ["ar"] = "اليوم", ["en"] = "Today", ["de"] = "Heute" },
        ["nut_over"] = new() { ["ar"] = "فوق", ["en"] = "Over", ["de"] = "Darüber" },
        ["nut_add_meal"] = new() { ["ar"] = "أضف وجبة", ["en"] = "Add a meal", ["de"] = "Gericht hinzufügen" },
        ["nut_quick_add"] = new() { ["ar"] = "إضافة سريعة", ["en"] = "Quick add", ["de"] = "Schnell erfassen" },
        ["nut_mark_eaten"] = new() { ["ar"] = "أكلتها", ["en"] = "Mark as eaten", ["de"] = "Als gegessen markieren" },
        ["nut_undo"] = new() { ["ar"] = "تراجع", ["en"] = "Undo", ["de"] = "Rückgängig" },
        // {0} = kcal still open, {1} = grams of protein still open
        ["nut_aim"] = new() { ["ar"] = "الهدف: 30–40 غ بروتين لكل وجبة", ["en"] = "Aim for 30–40 g protein per meal", ["de"] = "Ziel: 30–40 g Eiweiß pro Mahlzeit" },
        ["nut_next_week"] = new() { ["ar"] = "الأسبوع القادم", ["en"] = "Next week", ["de"] = "Nächste Woche" },
        ["nut_quick_title"] = new() { ["ar"] = "إضافة سريعة", ["en"] = "Quick add", ["de"] = "Schnell erfassen" },
        ["nut_what_is"] = new() { ["ar"] = "ما هو؟", ["en"] = "What is it?", ["de"] = "Was ist es?" },
        ["nut_amount"] = new() { ["ar"] = "الكمية", ["en"] = "Amount", ["de"] = "Menge" },
        ["nut_recent"] = new() { ["ar"] = "الأخيرة", ["en"] = "Recent", ["de"] = "Zuletzt" },
        ["nut_quick_hint"] = new() { ["ar"] = "بدون وصفة. أضف السعرات والبروتين إن عرفتها.", ["en"] = "No recipe needed. Add calories and protein if you know them.", ["de"] = "Kein Rezept nötig. Trage Kalorien und Eiweiß ein, wenn du sie kennst." },
        ["nut_also_eaten"] = new() { ["ar"] = "سجّلها كمأكولة الآن", ["en"] = "Mark as eaten now", ["de"] = "Gleich als gegessen markieren" },
        // {0} = slot name
        ["nut_add_to"] = new() { ["ar"] = "أضف إلى {0}", ["en"] = "Add to {0}", ["de"] = "Zu {0} hinzufügen" },
        ["nut_servings_label"] = new() { ["ar"] = "الحصص", ["en"] = "Servings", ["de"] = "Portionen" },
        ["nut_prep"] = new() { ["ar"] = "تحضير مسبق", ["en"] = "Meal prep", ["de"] = "Meal Prep" },
        ["nut_prep_hint"] = new() { ["ar"] = "اطبخ مرة وكُل 2–3 مرات", ["en"] = "Cook once, eat 2–3 times", ["de"] = "Einmal kochen, 2–3 Mal essen" },
        ["nut_off"] = new() { ["ar"] = "إيقاف", ["en"] = "Off", ["de"] = "Aus" },
        ["nut_replace"] = new() { ["ar"] = "غيّر الوجبة", ["en"] = "Change meal", ["de"] = "Gericht ändern" },
        ["nut_remove"] = new() { ["ar"] = "إزالة", ["en"] = "Remove", ["de"] = "Entfernen" },
        // {0} = slot name
        ["nut_added_toast"] = new() { ["ar"] = "تمت الإضافة إلى {0}", ["en"] = "Added to {0}", ["de"] = "Zu {0} hinzugefügt" },
        ["nut_removed_toast"] = new() { ["ar"] = "تمت الإزالة", ["en"] = "Removed", ["de"] = "Entfernt" },
        // {0} = slot name
        ["nut_time_for"] = new() { ["ar"] = "وقت {0}", ["en"] = "Time for {0}", ["de"] = "Zeit für {0}" },
        // {0} = slot name
        ["nut_pick_for"] = new() { ["ar"] = "اختر وجبة: {0}", ["en"] = "Choose for {0}", ["de"] = "Auswahl für {0}" },
        // {0} = kcal open, {1} = grams of protein open
        ["nut_budget"] = new() { ["ar"] = "غير مخطط: {0} سعرة و{1} غ بروتين", ["en"] = "{0} kcal and {1} g protein open", ["de"] = "Noch offen: {0} kcal und {1} g Eiweiß" },
        ["nut_profile"] = new() { ["ar"] = "الملف والأهداف", ["en"] = "Profile & targets", ["de"] = "Profil & Ziele" },
        ["nut_sex"] = new() { ["ar"] = "الجنس", ["en"] = "Sex", ["de"] = "Geschlecht" },
        ["nut_male"] = new() { ["ar"] = "ذكر", ["en"] = "Male", ["de"] = "Männlich" },
        ["nut_female"] = new() { ["ar"] = "أنثى", ["en"] = "Female", ["de"] = "Weiblich" },
        ["nut_age"] = new() { ["ar"] = "العمر", ["en"] = "Age", ["de"] = "Alter" },
        ["nut_height"] = new() { ["ar"] = "الطول", ["en"] = "Height", ["de"] = "Größe" },
        ["nut_weight"] = new() { ["ar"] = "الوزن", ["en"] = "Weight", ["de"] = "Gewicht" },
        ["nut_activity"] = new() { ["ar"] = "مستوى النشاط", ["en"] = "Activity level", ["de"] = "Aktivitätslevel" },
        ["nut_activity_0"] = new() { ["ar"] = "جلوس معظم الوقت", ["en"] = "Mostly sitting", ["de"] = "Meist sitzend" },
        ["nut_activity_1"] = new() { ["ar"] = "نشاط خفيف: تتحرك أحياناً", ["en"] = "Lightly active: on your feet sometimes", ["de"] = "Leicht aktiv: ab und zu auf den Beinen" },
        ["nut_activity_2"] = new() { ["ar"] = "نشط: على قدميك معظم اليوم", ["en"] = "Active: on your feet most of the day", ["de"] = "Aktiv: meist auf den Beinen" },
        ["nut_activity_3"] = new() { ["ar"] = "نشط جداً: عمل بدني", ["en"] = "Very active: physical work", ["de"] = "Sehr aktiv: körperliche Arbeit" },
        ["nut_goal"] = new() { ["ar"] = "الهدف", ["en"] = "Goal", ["de"] = "Ziel" },
        ["nut_goal_Lose"] = new() { ["ar"] = "خسارة الدهون", ["en"] = "Lose fat", ["de"] = "Fett verlieren" },
        ["nut_goal_Keep"] = new() { ["ar"] = "الحفاظ", ["en"] = "Maintain", ["de"] = "Halten" },
        ["nut_goal_Gain"] = new() { ["ar"] = "زيادة", ["en"] = "Gain", ["de"] = "Zunehmen" },
        ["nut_calc"] = new() { ["ar"] = "الأهداف المحسوبة", ["en"] = "Calculated targets", ["de"] = "Berechnete Ziele" },
        ["nut_bmr"] = new() { ["ar"] = "معدل الأيض الأساسي", ["en"] = "Resting energy (BMR)", ["de"] = "Grundumsatz (BMR)" },
        ["nut_tdee"] = new() { ["ar"] = "إجمالي الحرق اليومي", ["en"] = "Daily energy use (TDEE)", ["de"] = "Tagesumsatz (TDEE)" },
        ["nut_adjust"] = new() { ["ar"] = "تعديل الهدف", ["en"] = "Goal adjustment", ["de"] = "Zielanpassung" },
        ["nut_adjust_check"] = new() { ["ar"] = "تعديل الفحص الأسبوعي", ["en"] = "Weekly check adjustment", ["de"] = "Anpassung aus dem Wochencheck" },
        ["nut_custom"] = new() { ["ar"] = "مخصص", ["en"] = "Custom", ["de"] = "Eigener Wert" },
        ["nut_calculated"] = new() { ["ar"] = "محسوب", ["en"] = "Calculated", ["de"] = "Berechnet" },
        ["nut_reset"] = new() { ["ar"] = "استرجاع المحسوب", ["en"] = "Reset to calculated", ["de"] = "Auf berechnet zurücksetzen" },
        // {0} = grams of protein per kg
        ["nut_per_kg"] = new() { ["ar"] = "{0} غ لكل كغ من وزن الجسم", ["en"] = "{0} g per kg body weight", ["de"] = "{0} g pro kg Körpergewicht" },
        ["nut_meal_on_for"] = new() { ["ar"] = "تضمين {0}", ["en"] = "Include {0}", ["de"] = "{0} einbeziehen" },
        ["nut_meal_times"] = new() { ["ar"] = "أوقات الوجبات", ["en"] = "Meal times", ["de"] = "Mahlzeiten-Zeiten" },
        ["nut_meal_times_hint"] = new() { ["ar"] = "فعّل الوجبات التي تأكلها وحدّد أوقاتها المعتادة. تُرتَّب الوجبات حسب الوقت. يبقى ما خطّطته في وجبة تطفئها محفوظًا.", ["en"] = "Turn on the meals you eat and set your usual times. Meals are sorted by time. Food planned in a meal you turn off is kept.", ["de"] = "Schalte die Mahlzeiten ein, die du isst, und stelle deine üblichen Zeiten ein. Die Mahlzeiten werden nach Zeit sortiert. Geplantes Essen in einer ausgeschalteten Mahlzeit bleibt erhalten." },
        ["nut_save_error"] = new() { ["ar"] = "تعذّر الحفظ. تحقّق من الاتصال وحاول مرة أخرى.", ["en"] = "Couldn't save. Check your connection and try again.", ["de"] = "Speichern fehlgeschlagen. Prüfe deine Verbindung und versuch es erneut." },
        ["settings_you"] = new() { ["ar"] = "أنت", ["en"] = "You", ["de"] = "Du" },
        ["settings_help"] = new() { ["ar"] = "المساعدة", ["en"] = "Help", ["de"] = "Hilfe" },
        ["settings_app"] = new() { ["ar"] = "التطبيق", ["en"] = "App", ["de"] = "App" },
        ["settings_meals_a_day"] = new() { ["ar"] = "عدد الوجبات في اليوم: {0}", ["en"] = "Meals a day: {0}", ["de"] = "Mahlzeiten am Tag: {0}" },
        ["settings_track_macros"] = new() { ["ar"] = "تتبّع الكربوهيدرات والدهون", ["en"] = "Track carbs and fat", ["de"] = "Kohlenhydrate und Fett erfassen" },
        ["settings_track_macros_hint"] = new() { ["ar"] = "عند الإيقاف: ترى السعرات والبروتين فقط.", ["en"] = "Off: you see calories and protein only.", ["de"] = "Aus: du siehst nur Kalorien und Eiweiß." },
        ["settings_ramadan"] = new() { ["ar"] = "وضع رمضان", ["en"] = "Ramadan mode", ["de"] = "Ramadan-Modus" },
        ["settings_ramadan_hint"] = new() { ["ar"] = "أوقات السحور والإفطار، واقتراحات لطيفة للإفطار.", ["en"] = "Suhoor and iftar times, and gentle suggestions for breaking the fast.", ["de"] = "Zeiten für Suhur und Iftar und sanfte Vorschläge zum Fastenbrechen." },
        ["settings_setup_again"] = new() { ["ar"] = "أعد الإعداد", ["en"] = "Run setup again", ["de"] = "Einrichtung wiederholen" },
        ["settings_setup_again_sub"] = new() { ["ar"] = "الهدف والجسم وأوقات الوجبات", ["en"] = "Goal, body and meal times", ["de"] = "Ziel, Körper und Essenszeiten" },
        ["setup_step_of"] = new() { ["ar"] = "الخطوة {0} من 3", ["en"] = "Step {0} of 3", ["de"] = "Schritt {0} von 3" },
        ["setup_goal_q"] = new() { ["ar"] = "ما هدفك؟", ["en"] = "What is your goal?", ["de"] = "Was ist dein Ziel?" },
        ["setup_goal_Lose"] = new() { ["ar"] = "ببطء، حوالي 0.2–0.5 كغ أسبوعياً", ["en"] = "Slowly, about 0.2–0.5 kg a week", ["de"] = "Langsam, etwa 0,2–0,5 kg pro Woche" },
        ["setup_goal_Keep"] = new() { ["ar"] = "حافظ على وزنك", ["en"] = "Keep your weight steady", ["de"] = "Gewicht halten" },
        ["setup_goal_Gain"] = new() { ["ar"] = "ببطء، مع بروتين كافٍ", ["en"] = "Slowly, with enough protein", ["de"] = "Langsam, mit genug Eiweiß" },
        ["setup_about_q"] = new() { ["ar"] = "عنك", ["en"] = "About you", ["de"] = "Über dich" },
        ["setup_about_body"] = new() { ["ar"] = "نستخدم هذه البيانات لحساب سعراتك وبروتينك اليومي. يمكنك تغييرها في أي وقت.", ["en"] = "We use this to work out your daily calories and protein. You can change it any time.", ["de"] = "Daraus berechnen wir deine täglichen Kalorien und dein Eiweiß. Du kannst es jederzeit ändern." },
        ["setup_times_q"] = new() { ["ar"] = "متى تأكل عادةً؟", ["en"] = "When do you usually eat?", ["de"] = "Wann isst du meistens?" },
        ["setup_times_body"] = new() { ["ar"] = "فعّل الوجبات التي تأكلها وحدد أوقاتها.", ["en"] = "Turn on the meals you eat and set the times.", ["de"] = "Schalte die Mahlzeiten ein, die du isst, und stelle die Zeiten ein." },
        ["setup_done"] = new() { ["ar"] = "أهدافك اليومية", ["en"] = "Your daily targets", ["de"] = "Deine Tagesziele" },
        ["setup_done_body"] = new() { ["ar"] = "خطط وجبات تصل إلى هذه الأرقام. يعدّلها مكدوس كل أسبوع حسب اتجاه وزنك.", ["en"] = "Plan meals that add up to these numbers. Makdous adjusts them each week from your weight trend.", ["de"] = "Plane Gerichte, die zu diesen Werten passen. Makdous passt sie jede Woche an deinen Gewichtstrend an." },
        ["setup_start"] = new() { ["ar"] = "ابدأ التخطيط", ["en"] = "Start planning", ["de"] = "Mit der Planung beginnen" },
        ["setup_guest_note"] = new() { ["ar"] = "لحفظ هذه الأهداف تحتاج إلى حساب. بدون حساب تعمل الأهداف بالقيم الافتراضية.", ["en"] = "Saving these targets needs an account. Without one, the targets use the default values.", ["de"] = "Zum Speichern dieser Ziele brauchst du ein Konto. Ohne Konto gelten die Standardwerte." },
        ["nut_plan_day"] = new() { ["ar"] = "خطّط يومي", ["en"] = "Plan my day", ["de"] = "Meinen Tag planen" },
        ["nut_slot_time"] = new() { ["ar"] = "{0} · {1}", ["en"] = "{0} · {1}", ["de"] = "{0} · {1}" },
        ["nut_eaten_tag"] = new() { ["ar"] = "تم تناولها", ["en"] = "Eaten", ["de"] = "Gegessen" },
        ["nut_change_for"] = new() { ["ar"] = "غيّر وجبة {0}", ["en"] = "Change {0}", ["de"] = "{0} ändern" },
        ["nut_open_title"] = new() { ["ar"] = "غير مخطط", ["en"] = "Open", ["de"] = "Offen" },
        ["nut_search_none"] = new() { ["ar"] = "لا توجد وجبة تطابق «{0}». جرّب إضافة سريعة.", ["en"] = "No meal matches \"{0}\". Try a quick add.", ["de"] = "Kein Gericht passt zu „{0}“. Versuche Schnell erfassen." },
        ["nut_rediscover"] = new() { ["ar"] = "أعد اكتشافها", ["en"] = "Rediscover", ["de"] = "Wiederentdecken" },
        ["nut_not_had"] = new() { ["ar"] = "لم تتناولها منذ 3 أسابيع", ["en"] = "Not had in 3 weeks", ["de"] = "Seit 3 Wochen nicht gegessen" },
        ["nut_move"] = new() { ["ar"] = "انقلها إلى يوم آخر", ["en"] = "Move to another day", ["de"] = "Auf anderen Tag verschieben" },
        ["nut_copy_to_day"] = new() { ["ar"] = "انسخها إلى يوم آخر", ["en"] = "Copy to another day", ["de"] = "Auf anderen Tag kopieren" },
        ["nut_move_title"] = new() { ["ar"] = "انقل إلى…", ["en"] = "Move to…", ["de"] = "Verschieben nach …" },
        ["nut_copy_title"] = new() { ["ar"] = "انسخ إلى…", ["en"] = "Copy to…", ["de"] = "Kopieren nach …" },
        ["nut_move_this_week"] = new() { ["ar"] = "هذا الأسبوع", ["en"] = "This week", ["de"] = "Diese Woche" },
        ["nut_move_here"] = new() { ["ar"] = "الوجبة هنا الآن", ["en"] = "The meal is here now", ["de"] = "Das Gericht ist gerade hier" },
        ["nut_move_free"] = new() { ["ar"] = "فارغة", ["en"] = "Free", ["de"] = "Frei" },
        ["nut_move_swaps"] = new() { ["ar"] = "تبديل مع {0}", ["en"] = "Swaps with {0}", ["de"] = "Tauscht mit {0}" },
        ["nut_copy_replaces"] = new() { ["ar"] = "تستبدل {0}", ["en"] = "Replaces {0}", ["de"] = "Ersetzt {0}" },
        ["nut_a_meal"] = new() { ["ar"] = "وجبة", ["en"] = "a meal", ["de"] = "ein Gericht" },
        ["nut_slot_on_day"] = new() { ["ar"] = "{0} يوم {1}", ["en"] = "{0} on {1}", ["de"] = "{0} am {1}" },
        ["nut_moved_toast"] = new() { ["ar"] = "تم النقل إلى {0}", ["en"] = "Moved to {0}", ["de"] = "Verschoben nach: {0}" },
        ["nut_copied_toast"] = new() { ["ar"] = "تم النسخ إلى {0}", ["en"] = "Copied to {0}", ["de"] = "Kopiert nach: {0}" },
        ["nut_assistant_for"] = new() { ["ar"] = "اختر طلبًا في الأسفل لتخطيط {0}.", ["en"] = "Choose a request below to plan {0}.", ["de"] = "Wähle unten eine Anfrage, um {0} zu planen." },
        ["nut_top_meals"] = new() { ["ar"] = "أكثر وجباتك أكلاً", ["en"] = "Your top meals", ["de"] = "Deine Top-Gerichte" },
        ["nut_times_eaten"] = new() { ["ar"] = "{0}×", ["en"] = "{0}×", ["de"] = "{0}×" },
        ["nut_top_meal_label"] = new() { ["ar"] = "{0}، أُكلت {1} مرات", ["en"] = "{0}, eaten {1} times", ["de"] = "{0}, {1}-mal gegessen" },
        ["meals_load_error"] = new() { ["ar"] = "تعذّر تحميل الوجبات.", ["en"] = "Couldn't load the meals.", ["de"] = "Gerichte konnten nicht geladen werden." },
        ["nut_badges"] = new() { ["ar"] = "الأوسمة", ["en"] = "Badges", ["de"] = "Abzeichen" },
        ["nut_badge_FirstFullWeek"] = new() { ["ar"] = "أول أسبوع كامل", ["en"] = "First full week", ["de"] = "Erste volle Woche" },
        ["nut_badge_Protein7"] = new() { ["ar"] = "هدف البروتين 7 أيام متتالية", ["en"] = "Protein 7 days in a row", ["de"] = "7 Tage Eiweißziel in Folge" },
        ["nut_badge_TenMeals"] = new() { ["ar"] = "10 وجبات مختلفة", ["en"] = "10 different meals", ["de"] = "10 verschiedene Gerichte" },
        ["nut_badge_FirstBatch"] = new() { ["ar"] = "أول طبخ مسبق", ["en"] = "First batch cook", ["de"] = "Erstes Meal Prep" },
        ["nut_badge_SharedWeek"] = new() { ["ar"] = "شاركت أسبوعاً", ["en"] = "Shared a week", ["de"] = "Eine Woche geteilt" },
        ["nut_badge_earned"] = new() { ["ar"] = "حصلت عليه", ["en"] = "Earned", ["de"] = "Erreicht" },
        ["nut_badge_progress"] = new() { ["ar"] = "{0} / {1}", ["en"] = "{0} / {1}", ["de"] = "{0} / {1}" },
        ["nut_photo"] = new() { ["ar"] = "صورة أسبوعية", ["en"] = "Weekly photo", ["de"] = "Wochenfoto" },
        ["nut_photo_private"] = new() { ["ar"] = "اختياري. أنت فقط ترى هذه الصور. تُحفظ في حسابك ولا تُشارك أبداً.", ["en"] = "Optional. Only you can see these photos. They are stored in your account, never shared.", ["de"] = "Freiwillig. Nur du siehst diese Fotos. Sie liegen in deinem Konto und werden nie geteilt." },
        ["nut_photo_add"] = new() { ["ar"] = "أضف صورة هذا الأسبوع", ["en"] = "Add this week's photo", ["de"] = "Foto dieser Woche hinzufügen" },
        ["nut_photo_none"] = new() { ["ar"] = "لا صورة", ["en"] = "No photo", ["de"] = "Kein Foto" },
        ["nut_photo_compare"] = new() { ["ar"] = "تفتح المقارنة جنباً إلى جنب بعد 4 صور أسبوعية ({0} من 4).", ["en"] = "Side-by-side comparison unlocks after 4 weekly photos ({0} of 4).", ["de"] = "Der Vergleich nebeneinander startet nach 4 Wochenfotos ({0} von 4)." },
        ["nut_photo_replace"] = new() { ["ar"] = "غيّر صورة أسبوع {0}", ["en"] = "Replace the photo for the week of {0}", ["de"] = "Foto der Woche vom {0} ersetzen" },
        ["nut_photo_alt"] = new() { ["ar"] = "صورتك لأسبوع {0}", ["en"] = "Your photo for the week of {0}", ["de"] = "Dein Foto der Woche vom {0}" },
        ["nut_photo_saving"] = new() { ["ar"] = "جارٍ الحفظ…", ["en"] = "Saving…", ["de"] = "Speichern …" },
        ["nut_photo_saved"] = new() { ["ar"] = "حُفظت الصورة في حسابك", ["en"] = "Photo saved to your account", ["de"] = "Foto in deinem Konto gespeichert" },
        ["nut_stamp_line"] = new() { ["ar"] = "سجّلت {0} من 7 أيام هذا الأسبوع", ["en"] = "{0} of 7 days logged this week", ["de"] = "{0} von 7 Tagen diese Woche eingetragen" },
        ["nut_stamp_hint"] = new() { ["ar"] = "اليوم الفائت لا يمسح أختامك أبداً.", ["en"] = "A missed day never resets your stamps.", ["de"] = "Ein verpasster Tag setzt deine Stempel nie zurück." },
        ["nut_cele_day"] = new() { ["ar"] = "اكتمل يومك", ["en"] = "Day complete", ["de"] = "Tag geschafft" },
        ["nut_cele_day_body"] = new() { ["ar"] = "{0} سعرة و{1} غ بروتين. سجّلت {2} من 7 أيام هذا الأسبوع.", ["en"] = "{0} kcal and {1} g protein. That is {2} of 7 days logged this week.", ["de"] = "{0} kcal und {1} g Eiweiß. Damit sind {2} von 7 Tagen diese Woche eingetragen." },
        ["nut_cele_protein"] = new() { ["ar"] = "وصلت لهدف البروتين", ["en"] = "Protein reached", ["de"] = "Eiweißziel erreicht" },
        ["nut_cele_protein_body"] = new() { ["ar"] = "{0} غ اليوم. صحتين وعافية!", ["en"] = "{0} g today. Enjoy your meal!", ["de"] = "{0} g heute. Guten Appetit!" },
        ["nut_cele_close"] = new() { ["ar"] = "اضغط للإغلاق", ["en"] = "Tap to close", ["de"] = "Zum Schließen tippen" },
        ["nut_review"] = new() { ["ar"] = "أسبوعك", ["en"] = "Your week", ["de"] = "Deine Woche" },
        ["nut_review_of"] = new() { ["ar"] = "أسبوع {0}", ["en"] = "Week of {0}", ["de"] = "Woche vom {0}" },
        ["nut_review_ready"] = new() { ["ar"] = "ملخص أسبوعك جاهز", ["en"] = "Your week in review is ready", ["de"] = "Dein Wochenrückblick ist da" },
        ["nut_days_logged"] = new() { ["ar"] = "أيام مسجّلة", ["en"] = "Days logged", ["de"] = "Eingetragene Tage" },
        ["nut_best_meal"] = new() { ["ar"] = "الأكثر تناولاً", ["en"] = "Most eaten", ["de"] = "Am häufigsten" },
        ["nut_eaten_x"] = new() { ["ar"] = "تناولتها {0} مرات", ["en"] = "eaten {0}×", ["de"] = "{0}× gegessen" },
        ["nut_review_nothing"] = new() { ["ar"] = "لم تسجّل أي وجبة في هذا الأسبوع بعد. ضع علامة على ما أكلته في الصفحة الرئيسية لتملأ ملخصك.", ["en"] = "Nothing was logged that week. Tick what you ate on Home to fill your review.", ["de"] = "In dieser Woche wurde nichts eingetragen. Hake auf der Startseite ab, was du gegessen hast, um deinen Rückblick zu füllen." },
        ["nut_review_new_badge"] = new() { ["ar"] = "وسام جديد", ["en"] = "New badge", ["de"] = "Neues Abzeichen" },
        ["nut_share_week"] = new() { ["ar"] = "شارك مع الأصدقاء", ["en"] = "Share with friends", ["de"] = "Mit Freunden teilen" },
        ["nut_share_week_note"] = new() { ["ar"] = "يرى أصدقاؤك عدد الأيام المسجّلة ووجبتك الأكثر تناولاً فقط، لا السعرات ولا الوزن.", ["en"] = "Friends see only the days logged and your most eaten meal, never calories or weight.", ["de"] = "Freunde sehen nur die eingetragenen Tage und dein häufigstes Gericht, nie Kalorien oder Gewicht." },
        ["nut_shared_toast"] = new() { ["ar"] = "تمت المشاركة مع أصدقائك", ["en"] = "Shared with your friends", ["de"] = "Mit deinen Freunden geteilt" },
        ["nut_plan_next"] = new() { ["ar"] = "خطّط الأسبوع القادم", ["en"] = "Plan next week", ["de"] = "Nächste Woche planen" },
        ["nut_copy_week"] = new() { ["ar"] = "انسخ هذا الأسبوع", ["en"] = "Copy this week", ["de"] = "Diese Woche übernehmen" },
        ["nut_week_copied"] = new() { ["ar"] = "تم نسخ الأسبوع. بدّل أي وجبة تريدها.", ["en"] = "Week copied. Swap any meal you like.", ["de"] = "Woche übernommen. Tausche Gerichte nach Lust." },
        ["nut_nothing_copied"] = new() { ["ar"] = "لا شيء للنسخ: هذه الأيام مخطّطة مسبقاً.", ["en"] = "Nothing to copy: those days are already planned.", ["de"] = "Nichts zu übernehmen: Diese Tage sind schon geplant." },
        ["nut_ramadan_Meal1"] = new() { ["ar"] = "السحور", ["en"] = "Suhoor", ["de"] = "Suhur" },
        ["nut_ramadan_Dinner"] = new() { ["ar"] = "الإفطار", ["en"] = "Iftar", ["de"] = "Iftar" },
        ["nut_ramadan_Snack"] = new() { ["ar"] = "سناك متأخر", ["en"] = "Late snack", ["de"] = "Später Snack" },
        ["nut_iftar_in"] = new() { ["ar"] = "الإفطار الساعة {0} · بعد {1}", ["en"] = "Iftar at {0} · in {1}", ["de"] = "Iftar um {0} · in {1}" },
        ["nut_iftar_tip"] = new() { ["ar"] = "افطر على الماء و2–3 تمرات، ثم طبق فيه بروتين وخضار.", ["en"] = "Break the fast with water and 2–3 dates, then a plate with protein and vegetables.", ["de"] = "Brich das Fasten mit Wasser und 2–3 Datteln, dann ein Teller mit Eiweiß und Gemüse." },
        ["nut_dur"] = new() { ["ar"] = "{0} س {1} د", ["en"] = "{0} h {1} min", ["de"] = "{0} Std. {1} Min." },
        ["nut_dur_min"] = new() { ["ar"] = "{0} د", ["en"] = "{0} min", ["de"] = "{0} Min." },
        ["nut_last_review"] = new() { ["ar"] = "ملخص الأسبوع الماضي", ["en"] = "Last week in review", ["de"] = "Rückblick letzte Woche" },
        ["nut_shopping_list"] = new() { ["ar"] = "قائمة المشتريات", ["en"] = "Shopping list", ["de"] = "Einkaufsliste" },
        ["nut_aisle_items"] = new() { ["ar"] = "{0} عناصر", ["en"] = "{0} items", ["de"] = "{0} Artikel" },
        ["nut_clear_bought"] = new() { ["ar"] = "احذف ما اشتريته ({0})", ["en"] = "Clear bought items ({0})", ["de"] = "Gekauftes entfernen ({0})" },
        ["nut_shop_auto_note"] = new() { ["ar"] = "أُضيف من وجباتك المخططة.", ["en"] = "Added from your planned meals.", ["de"] = "Aus deinen geplanten Gerichten hinzugefügt." },
        ["nut_edit_item"] = new() { ["ar"] = "تعديل", ["en"] = "Edit", ["de"] = "Bearbeiten" },
        ["nut_aisle_item_one"] = new() { ["ar"] = "عنصر واحد", ["en"] = "1 item", ["de"] = "1 Artikel" },
        ["nut_sync_request_body"] = new() { ["ar"] = "يريد مزامنة الوجبات والمشتريات معك", ["en"] = "wants to sync meals and shopping with you", ["de"] = "möchte Gerichte und Einkauf mit dir synchronisieren" },
        ["nut_sync_button"] = new() { ["ar"] = "زامن الوجبات والمشتريات", ["en"] = "Sync meals and shopping", ["de"] = "Gerichte und Einkauf synchronisieren" },
        ["nut_sync_hint"] = new() { ["ar"] = "الوجبات تظهر لكما معاً وتتشاركان قائمة مشتريات واحدة. الحصص وما أكلته تبقى لك.", ["en"] = "Meals show up for both of you and you share one shopping list. Servings and what you ate stay yours.", ["de"] = "Gerichte erscheinen bei euch beiden und ihr teilt eine Einkaufsliste. Portionen und was du gegessen hast, bleiben deins." },
        ["nut_sync_sent"] = new() { ["ar"] = "تم إرسال طلب المزامنة", ["en"] = "Sync request sent", ["de"] = "Synchronisierungsanfrage gesendet" },
        ["nut_sync_cancel"] = new() { ["ar"] = "إلغاء الطلب", ["en"] = "Cancel request", ["de"] = "Anfrage zurückziehen" },
        ["nut_synced"] = new() { ["ar"] = "متزامن", ["en"] = "Synced", ["de"] = "Synchronisiert" },
        ["nut_syncing_with"] = new() { ["ar"] = "مزامنة مع {0}", ["en"] = "Syncing with {0}", ["de"] = "Synchronisiert mit {0}" },
        ["nut_syncing_body"] = new() { ["ar"] = "الوجبات التي يخططها أحدكما تظهر للآخر فوراً، وتتشاركان قائمة مشتريات واحدة. الحصص وما أكلته تبقى لك.", ["en"] = "Meals either of you plans show up for the other right away, and you share one shopping list. Servings and what you ate stay yours.", ["de"] = "Gerichte, die einer von euch plant, erscheinen sofort beim anderen, und ihr teilt eine Einkaufsliste. Portionen und was du gegessen hast, bleiben deins." },
        ["nut_sync_stop"] = new() { ["ar"] = "إيقاف المزامنة", ["en"] = "Stop syncing", ["de"] = "Synchronisierung beenden" },
        ["nut_sync_accept_title"] = new() { ["ar"] = "المزامنة مع {0}؟", ["en"] = "Sync with {0}?", ["de"] = "Mit {0} synchronisieren?" },
        ["nut_sync_accept_body"] = new() { ["ar"] = "ستأخذ {0} من أيامك من اليوم فصاعداً وجبات {1}. ما أكلته يبقى، وكذلك حصصك.", ["en"] = "{0} of your days from today on will take {1}'s meals. What you already ate stays, and so do your servings.", ["de"] = "{0} deiner Tage ab heute übernehmen die Gerichte von {1}. Was du schon gegessen hast, bleibt, ebenso deine Portionen." },
        ["nut_sync_accept_none"] = new() { ["ar"] = "خطتك من اليوم فصاعداً تطابق خطة {0} أصلاً.", ["en"] = "Your plan from today on already matches {0}'s.", ["de"] = "Dein Plan ab heute stimmt schon mit dem von {0} überein." },
        ["nut_sync_accept_list"] = new() { ["ar"] = "ستستخدمان قائمة مشتريات {0}، وتنضم إليها العناصر التي لم تشترِها بعد.", ["en"] = "You will both use {0}'s shopping list, and your open items join it.", ["de"] = "Ihr nutzt beide die Einkaufsliste von {0}, und deine offenen Artikel kommen dazu." },
        ["nut_sync_start"] = new() { ["ar"] = "ابدأ المزامنة", ["en"] = "Start syncing", ["de"] = "Synchronisierung starten" },
        ["nut_sync_stop_title"] = new() { ["ar"] = "إيقاف المزامنة مع {0}؟", ["en"] = "Stop syncing with {0}?", ["de"] = "Synchronisierung mit {0} beenden?" },
        ["nut_sync_stop_body"] = new() { ["ar"] = "يحتفظ كل منكما بوجباته الحالية وبنسخة من قائمة المشتريات.", ["en"] = "You both keep your current meals and a copy of the shopping list.", ["de"] = "Ihr behaltet beide eure aktuellen Gerichte und eine Kopie der Einkaufsliste." },
        ["nut_sync_started"] = new() { ["ar"] = "أنت و{0} متزامنان الآن", ["en"] = "You and {0} are now in sync", ["de"] = "Du und {0} seid jetzt synchron" },
        ["nut_sync_stopped"] = new() { ["ar"] = "توقفت المزامنة", ["en"] = "Sync stopped", ["de"] = "Synchronisierung beendet" },
        ["nut_sync_already"] = new() { ["ar"] = "أنت تزامن مع شخص آخر. أوقف ذلك أولاً.", ["en"] = "You already sync with someone. Stop that first.", ["de"] = "Du synchronisierst schon mit jemandem. Beende das zuerst." },
        ["nut_sync_partner_busy"] = new() { ["ar"] = "{0} يزامن مع شخص آخر.", ["en"] = "{0} already syncs with someone else.", ["de"] = "{0} synchronisiert schon mit jemand anderem." },
        ["nut_challenge"] = new() { ["ar"] = "تحدي البروتين", ["en"] = "Protein challenge", ["de"] = "Eiweiß-Challenge" },
        ["nut_challenge_body"] = new() { ["ar"] = "كلاكما يصل لهدف البروتين {0} أيام هذا الأسبوع.", ["en"] = "Both of you hit protein on {0} days this week.", ["de"] = "Ihr beide erreicht euer Eiweißziel an {0} Tagen dieser Woche." },
        ["nut_you"] = new() { ["ar"] = "أنت", ["en"] = "You", ["de"] = "Du" },
        ["nut_no_friends"] = new() { ["ar"] = "لا أصدقاء بعد.", ["en"] = "No friends yet.", ["de"] = "Noch keine Freunde." },
        ["nut_shop_shared_with"] = new() { ["ar"] = "مشتركة مع {0}", ["en"] = "Shared with {0}", ["de"] = "Geteilt mit {0}" },
        ["nut_photo_make"] = new() { ["ar"] = "اصنع صورة", ["en"] = "Make a photo", ["de"] = "Foto erstellen" },
        ["nut_photo_remake"] = new() { ["ar"] = "صورة جديدة", ["en"] = "New photo", ["de"] = "Neues Foto" },
        ["nut_photo_making"] = new() { ["ar"] = "جارٍ الرسم…", ["en"] = "Drawing…", ["de"] = "Wird gezeichnet…" },
        ["nut_photo_made"] = new() { ["ar"] = "صورة جديدة للوجبة، يراها الجميع", ["en"] = "New photo for this meal, seen by everyone", ["de"] = "Neues Foto für dieses Gericht, für alle sichtbar" },
        ["nut_photo_failed"] = new() { ["ar"] = "تعذّر صنع الصورة: {0}", ["en"] = "Couldn't make a photo: {0}", ["de"] = "Foto konnte nicht erstellt werden: {0}" },
        ["nut_plan_chip_label"] = new() { ["ar"] = "{0}، {1}، الحصص: {2}", ["en"] = "{0}, {1}, servings: {2}", ["de"] = "{0}, {1}, Portionen: {2}" },
        ["nut_photos_bulk_title"] = new() { ["ar"] = "صور الوجبات", ["en"] = "Meal photos", ["de"] = "Fotos der Gerichte" },
        ["nut_photos_bulk_hint"] = new() { ["ar"] = "اصنع صوراً بالذكاء الاصطناعي للوجبات التي ليس لها صورة. مجانية ومشتركة مع الجميع؛ لكل حساب 10 صور في الأسبوع.", ["en"] = "Make AI photos for meals that have none yet. They are free and shared with everyone; each account can make 10 a week.", ["de"] = "Erstelle KI-Fotos für Gerichte, die noch keins haben. Sie sind kostenlos und für alle sichtbar; jedes Konto kann 10 pro Woche erstellen." },
        ["nut_photos_bulk_check"] = new() { ["ar"] = "ابحث عن الوجبات بلا صور", ["en"] = "Find meals without a photo", ["de"] = "Gerichte ohne Foto suchen" },
        ["nut_photos_bulk_start"] = new() { ["ar"] = "اصنع {0} صورة", ["en"] = "Make {0} photos", ["de"] = "{0} Fotos erstellen" },
        ["nut_photos_bulk_progress"] = new() { ["ar"] = "{0} من {1}: {2}", ["en"] = "{0} of {1}: {2}", ["de"] = "{0} von {1}: {2}" },
        ["nut_photos_bulk_stop"] = new() { ["ar"] = "توقف", ["en"] = "Stop", ["de"] = "Anhalten" },
        ["nut_photos_bulk_none"] = new() { ["ar"] = "كل الوجبات بهذه اللغة لها صور.", ["en"] = "Every meal in this language has a photo.", ["de"] = "Alle Gerichte in dieser Sprache haben ein Foto." },
        ["nut_photos_bulk_done"] = new() { ["ar"] = "تم صنع {0} صورة.", ["en"] = "Made {0} photos.", ["de"] = "{0} Fotos erstellt." },
        ["nut_photo_err_daily"] = new() { ["ar"] = "انتهت صور اليوم المجانية. حاول غداً.", ["en"] = "Today's free photos are used up. Try again tomorrow.", ["de"] = "Die kostenlosen Fotos für heute sind aufgebraucht. Versuch es morgen wieder." },
        ["nut_photo_err_busy"] = new() { ["ar"] = "صور كثيرة دفعة واحدة. انتظر دقيقة وحاول مجدداً.", ["en"] = "Too many photos at once. Wait a minute and try again.", ["de"] = "Zu viele Fotos auf einmal. Warte eine Minute und versuch es erneut." },
        ["nut_photo_err_failed"] = new() { ["ar"] = "تعذّر رسم هذا الطبق. حاول لاحقاً.", ["en"] = "This dish could not be drawn. Try again later.", ["de"] = "Dieses Gericht konnte nicht gezeichnet werden. Versuch es später." },
        ["nut_photo_err_unavailable"] = new() { ["ar"] = "خدمة الصور غير متاحة الآن.", ["en"] = "The photo service can't be reached right now.", ["de"] = "Der Fotodienst ist gerade nicht erreichbar." },
        ["nut_photo_err_weekly"] = new() { ["ar"] = "استخدمت صور هذا الأسبوع ({0}). يمكنك صنع المزيد من يوم الاثنين.", ["en"] = "You've used this week's {0} photos. You can make more from Monday.", ["de"] = "Du hast die {0} Fotos dieser Woche verbraucht. Ab Montag kannst du wieder welche erstellen." },
        ["nut_photos_left_week"] = new() { ["ar"] = "بقي لك {0} من {1} صور هذا الأسبوع.", ["en"] = "{0} of {1} photos left this week.", ["de"] = "Diese Woche noch {0} von {1} Fotos." },
        ["nut_store_empty"] = new() { ["ar"] = "لا شيء في هذا المتجر.", ["en"] = "Nothing for this store.", ["de"] = "Nichts für dieses Geschäft." },
        ["nut_store_name"] = new() { ["ar"] = "اسم المتجر", ["en"] = "Store name", ["de"] = "Name des Geschäfts" },
        ["nut_store_exists"] = new() { ["ar"] = "يوجد متجر بهذا الاسم.", ["en"] = "There is already a store with this name.", ["de"] = "Es gibt schon ein Geschäft mit diesem Namen." },
        ["nut_store_delete_note"] = new() { ["ar"] = "تنتقل عناصره إلى {0}.", ["en"] = "Its items move to {0}.", ["de"] = "Seine Artikel kommen zu {0}." },
        ["nut_owner_code"] = new() { ["ar"] = "رمز المالك", ["en"] = "Owner code", ["de"] = "Besitzer-Code" },
        ["nut_owner_code_hint"] = new() { ["ar"] = "للمالك فقط: يرفع حد الصور الأسبوعي على هذا الجهاز. يُحفظ هنا فقط.", ["en"] = "Owner only: lifts the weekly photo limit on this device. Kept on this device only.", ["de"] = "Nur für den Besitzer: hebt das wöchentliche Fotolimit auf diesem Gerät auf. Wird nur hier gespeichert." },
        ["nut_owner_code_saved"] = new() { ["ar"] = "تم حفظ رمز المالك.", ["en"] = "Owner code saved.", ["de"] = "Besitzer-Code gespeichert." },
        ["nut_owner_code_on"] = new() { ["ar"] = "رمز المالك محفوظ: لا حد أسبوعي إذا كان صحيحاً.", ["en"] = "Owner code saved: no weekly limit if it is correct.", ["de"] = "Besitzer-Code gespeichert: kein Wochenlimit, wenn er stimmt." },
        ["nut_share_list"] = new() { ["ar"] = "شارك القائمة", ["en"] = "Share the list", ["de"] = "Liste teilen" },
        ["nut_share_list_title"] = new() { ["ar"] = "قائمة المشتريات", ["en"] = "Shopping list", ["de"] = "Einkaufsliste" },
        ["nut_share_list_copied"] = new() { ["ar"] = "تم نسخ القائمة. الصقها في واتساب أو أي محادثة.", ["en"] = "List copied. Paste it into WhatsApp or any chat.", ["de"] = "Liste kopiert. Füge sie in WhatsApp oder einen Chat ein." },
        ["nut_steps"] = new() { ["ar"] = "طريقة التحضير", ["en"] = "Steps", ["de"] = "Zubereitung" },
        ["nut_steps_none"] = new() { ["ar"] = "لا توجد خطوات لهذه الوجبة بعد.", ["en"] = "No steps for this meal yet.", ["de"] = "Für dieses Gericht gibt es noch keine Schritte." },
        ["nut_steps_get"] = new() { ["ar"] = "احصل على الخطوات", ["en"] = "Get steps", ["de"] = "Schritte holen" },
        ["nut_steps_get_again"] = new() { ["ar"] = "احصل على خطوات جديدة", ["en"] = "Get new steps", ["de"] = "Neue Schritte holen" },
        ["nut_steps_fetching"] = new() { ["ar"] = "جارٍ الكتابة…", ["en"] = "Writing…", ["de"] = "Wird geschrieben…" },
        ["nut_steps_write"] = new() { ["ar"] = "اكتبها بنفسك", ["en"] = "Write them", ["de"] = "Selbst schreiben" },
        ["nut_steps_hint"] = new() { ["ar"] = "خطوة في كل سطر. وقت مثل «10 دقائق» يضيف مؤقتاً.", ["en"] = "One step per line. A time like “10 min” adds a timer.", ["de"] = "Ein Schritt pro Zeile. Eine Zeit wie „10 Min.“ fügt einen Timer hinzu." },
        ["nut_cook_start"] = new() { ["ar"] = "ابدأ الطبخ", ["en"] = "Start cooking", ["de"] = "Kochen starten" },
        ["nut_cook_step_of"] = new() { ["ar"] = "الخطوة {0} من {1}", ["en"] = "Step {0} of {1}", ["de"] = "Schritt {0} von {1}" },
        ["nut_cook_screen_on"] = new() { ["ar"] = "الشاشة تبقى مضاءة", ["en"] = "screen stays on", ["de"] = "Bildschirm bleibt an" },
        ["nut_cook_back"] = new() { ["ar"] = "عودة إلى الوجبة", ["en"] = "Back to the meal", ["de"] = "Zurück zum Gericht" },
        ["nut_cook_ingredients"] = new() { ["ar"] = "المكونات", ["en"] = "Ingredients", ["de"] = "Zutaten" },
        ["nut_cook_timer"] = new() { ["ar"] = "مؤقت", ["en"] = "Timer", ["de"] = "Timer" },
        ["nut_cook_start_timer"] = new() { ["ar"] = "شغّل المؤقت", ["en"] = "Start timer", ["de"] = "Timer starten" },
        ["nut_cook_resume"] = new() { ["ar"] = "تابع", ["en"] = "Resume", ["de"] = "Weiter" },
        ["nut_cook_pause"] = new() { ["ar"] = "إيقاف مؤقت", ["en"] = "Pause", ["de"] = "Pause" },
        ["nut_cook_reset"] = new() { ["ar"] = "إعادة", ["en"] = "Reset", ["de"] = "Zurücksetzen" },
        ["nut_cook_times_up"] = new() { ["ar"] = "انتهى الوقت!", ["en"] = "Time's up!", ["de"] = "Die Zeit ist um!" },
        ["nut_cook_timer_for"] = new() { ["ar"] = "مؤقت الخطوة {0}: {1}", ["en"] = "Timer for step {0}: {1}", ["de"] = "Timer für Schritt {0}: {1}" },
        ["nut_cook_prev"] = new() { ["ar"] = "السابق", ["en"] = "Back", ["de"] = "Zurück" },
        ["nut_cook_next"] = new() { ["ar"] = "التالي", ["en"] = "Next", ["de"] = "Weiter" },
        ["nut_cook_done"] = new() { ["ar"] = "انتهيت", ["en"] = "Done", ["de"] = "Fertig" },
        ["nut_offline"] = new() { ["ar"] = "أنت غير متصل. ما تراه محفوظ على الجهاز.", ["en"] = "You're offline. You're seeing what's saved on this device.", ["de"] = "Du bist offline. Du siehst, was auf diesem Gerät gespeichert ist." },
        ["nut_offline_pending"] = new() { ["ar"] = "أنت غير متصل. تغييرات بانتظار الإرسال: {0}", ["en"] = "You're offline. Changes waiting to send: {0}", ["de"] = "Du bist offline. Wartende Änderungen: {0}" },
        ["nut_offline_sending"] = new() { ["ar"] = "جارٍ إرسال التغييرات: {0}", ["en"] = "Sending changes: {0}", ["de"] = "Änderungen werden gesendet: {0}" },
        ["nut_steps_minutes"] = new() { ["ar"] = "{0} دقيقة", ["en"] = "{0} min", ["de"] = "{0} Min." },
        ["nut_clear_list"] = new() { ["ar"] = "امسح القائمة", ["en"] = "Clear list", ["de"] = "Liste leeren" },
        ["nut_clear_list_q"] = new() { ["ar"] = "مسح القائمة كلها؟", ["en"] = "Clear the whole list?", ["de"] = "Ganze Liste leeren?" },
        ["nut_clear_list_note"] = new() { ["ar"] = "ستُحذف كل العناصر، المشتراة وغير المشتراة. تبقى المتاجر.", ["en"] = "Every item goes, bought or not. Your stores stay.", ["de"] = "Alle Artikel werden entfernt, gekauft oder nicht. Deine Läden bleiben." },
        ["nut_clear_list_done"] = new() { ["ar"] = "تم مسح القائمة", ["en"] = "List cleared", ["de"] = "Liste geleert" },
        ["nut_item_removed"] = new() { ["ar"] = "تمت إزالة {0}", ["en"] = "{0} removed", ["de"] = "{0} entfernt" },
        ["nut_water"] = new() { ["ar"] = "الماء", ["en"] = "Water", ["de"] = "Wasser" },
        ["meals_delete_meal"] = new() { ["ar"] = "حذف الوجبة", ["en"] = "Delete meal", ["de"] = "Gericht löschen" },
        ["meals_delete_confirm"] = new() { ["ar"] = "ستُحذف هذه الوجبة من قائمة وجباتك. الأيام التي خطّطتها بها تبقى كما هي.", ["en"] = "This meal leaves your meals list. Days you already planned with it stay as they are.", ["de"] = "Dieses Gericht verschwindet aus deiner Liste. Bereits geplante Tage bleiben, wie sie sind." },
        ["meals_hide_confirm"] = new() { ["ar"] = "هذه وجبة مدمجة يشاركها الجميع. إخفاؤها يزيلها من مكتبة الوجبات للجميع.", ["en"] = "This is a built-in meal everyone shares. Hiding it removes it from the meals library for everyone.", ["de"] = "Dies ist ein eingebautes Gericht für alle. Ausblenden entfernt es für alle aus der Bibliothek." },
        ["meals_meal_deleted"] = new() { ["ar"] = "حُذفت {0}", ["en"] = "{0} deleted", ["de"] = "{0} gelöscht" },
        ["meals_meal_hidden_named"] = new() { ["ar"] = "أُخفيت {0}", ["en"] = "{0} hidden", ["de"] = "{0} ausgeblendet" },
        ["nut_edit_meal"] = new() { ["ar"] = "تعديل الوجبة", ["en"] = "Edit meal", ["de"] = "Gericht bearbeiten" },
        ["nut_recalc_q"] = new() { ["ar"] = "هل نعيد حساب المكونات والقيم الغذائية لـ «{0}»؟", ["en"] = "Recalculate ingredients and nutrition for “{0}”?", ["de"] = "Zutaten und Nährwerte für „{0}“ neu berechnen?" },
        ["nut_recalc"] = new() { ["ar"] = "أعد الحساب", ["en"] = "Recalculate", ["de"] = "Neu berechnen" },
        ["nut_recalc_keep"] = new() { ["ar"] = "أبقِها كما هي", ["en"] = "Keep as is", ["de"] = "So lassen" },
        ["nut_recalc_manual_note"] = new() { ["ar"] = "القيم الغذائية التي أدخلتها بنفسك تبقى كما هي.", ["en"] = "Your own nutrition numbers stay.", ["de"] = "Deine eigenen Nährwerte bleiben." },
        ["nut_recalc_done"] = new() { ["ar"] = "أُعيد حساب القيم الغذائية", ["en"] = "Nutrition recalculated", ["de"] = "Nährwerte neu berechnet" },
        ["nut_recalc_failed"] = new() { ["ar"] = "تعذّرت إعادة الحساب. تبقى المكونات والقيم الغذائية السابقة.", ["en"] = "Couldn’t recalculate. The meal keeps its earlier ingredients and nutrition.", ["de"] = "Neuberechnung nicht möglich. Das Gericht behält seine bisherigen Zutaten und Nährwerte." },
        ["nut_ai_key_optional"] = new() { ["ar"] = "اختياري. بدون مفتاح يستخدم مكدوس ذكاءه الاصطناعي المجاني، والمفتاح يعطي تقديرات غذائية أدق.", ["en"] = "Optional. Without a key, Makdous uses its free AI. A key gives better nutrition estimates.", ["de"] = "Optional. Ohne Schlüssel nutzt Makdous seine kostenlose KI. Mit Schlüssel werden die Nährwerte genauer geschätzt." },
        ["nut_item_bought"] = new() { ["ar"] = "تم شراء {0}", ["en"] = "{0} bought", ["de"] = "{0} gekauft" },
        ["nut_buy_again"] = new() { ["ar"] = "اشترِ مجدداً", ["en"] = "Buy again", ["de"] = "Wieder kaufen" },
        ["nut_buy_again_add"] = new() { ["ar"] = "أضف {0}", ["en"] = "Add {0}", ["de"] = "{0} hinzufügen" },
        ["nut_buy_again_add_due"] = new() { ["ar"] = "أضف {0}، حان وقت شرائه عادةً", ["en"] = "Add {0}, usually bought about now", ["de"] = "{0} hinzufügen, wird meist um diese Zeit gekauft" },
        ["nut_buy_again_hide"] = new() { ["ar"] = "أزل {0} من الاقتراحات", ["en"] = "Remove {0} from suggestions", ["de"] = "{0} aus den Vorschlägen entfernen" },
        ["nut_buy_again_hidden"] = new() { ["ar"] = "لن يُقترح {0} بعد الآن", ["en"] = "{0} won't be suggested any more", ["de"] = "{0} wird nicht mehr vorgeschlagen" },
        ["nut_buy_again_none"] = new() { ["ar"] = "لا اقتراحات الآن", ["en"] = "No suggestions right now", ["de"] = "Gerade keine Vorschläge" },
        ["nut_staples"] = new() { ["ar"] = "خبز,حليب,بيض,لبن,جبنة,بندورة,خيار,موز,زيت زيتون,رز", ["en"] = "Bread,Milk,Eggs,Yogurt,Cheese,Tomatoes,Cucumbers,Bananas,Olive oil,Rice", ["de"] = "Brot,Milch,Eier,Joghurt,Käse,Tomaten,Gurken,Bananen,Olivenöl,Reis" },
        ["nut_buy_later"] = new() { ["ar"] = "اشترِه لاحقاً", ["en"] = "Buy later", ["de"] = "Später kaufen" },
        ["nut_buy_later_note"] = new() { ["ar"] = "يبقى في «لاحقاً» أسفل القائمة ولا يُحسب في هذه الجولة.", ["en"] = "It waits under Later at the end and isn't part of this trip.", ["de"] = "Er wartet unten unter „Später“ und gehört nicht zu diesem Einkauf." },
        ["nut_later_count"] = new() { ["ar"] = "لاحقاً ({0})", ["en"] = "Later ({0})", ["de"] = "Später ({0})" },
        ["nut_later_back"] = new() { ["ar"] = "أعده للقائمة", ["en"] = "Move to list", ["de"] = "Zurück auf die Liste" },
        ["nut_later_back_named"] = new() { ["ar"] = "أعد {0} للقائمة", ["en"] = "Move {0} to the list", ["de"] = "{0} zurück auf die Liste" },
        ["nut_later_all_back"] = new() { ["ar"] = "أعدها كلها", ["en"] = "Move all back", ["de"] = "Alle zurück" },
        ["nut_later_moved"] = new() { ["ar"] = "نُقل {0} إلى لاحقاً", ["en"] = "{0} moved to Later", ["de"] = "{0} auf später verschoben" },
        ["nut_later_back_done"] = new() { ["ar"] = "عاد {0} إلى القائمة", ["en"] = "{0} is back on the list", ["de"] = "{0} ist wieder auf der Liste" },
        ["nut_later_all_back_done"] = new() { ["ar"] = "عادت {0} عناصر إلى القائمة", ["en"] = "{0} items are back on the list", ["de"] = "{0} Artikel sind wieder auf der Liste" },
        ["nut_plan_add_all"] = new() { ["ar"] = "أضف كل المكوّنات", ["en"] = "Add all ingredients", ["de"] = "Alle Zutaten hinzufügen" },
        ["nut_plan_add_meal"] = new() { ["ar"] = "أضف المكوّنات إلى القائمة ({0})", ["en"] = "Add ingredients to the list ({0})", ["de"] = "Zutaten auf die Liste ({0})" },
        ["nut_plan_add_none_meal"] = new() { ["ar"] = "لا مكوّنات لهذه الوجبة بعد. أضفها من صفحة الوجبة.", ["en"] = "This meal has no ingredients yet. Add them on the meal's page.", ["de"] = "Dieses Gericht hat noch keine Zutaten. Füge sie auf seiner Seite hinzu." },
        ["nut_plan_added"] = new() { ["ar"] = "أُضيف إلى القائمة: {0}", ["en"] = "Added {0} items to the list", ["de"] = "{0} Artikel auf die Liste gesetzt" },
        ["nut_plan_add_nothing"] = new() { ["ar"] = "كل المكوّنات موجودة في القائمة", ["en"] = "Everything is already on the list", ["de"] = "Alles steht schon auf der Liste" },
        ["nut_shop_menu"] = new() { ["ar"] = "خيارات القائمة", ["en"] = "List options", ["de"] = "Listenoptionen" },
        ["nut_plan_meals_week"] = new() { ["ar"] = "وجبات هذا الأسبوع: {0}", ["en"] = "Meals this week: {0}", ["de"] = "Gerichte diese Woche: {0}" },
        ["nut_plan_add_all_short"] = new() { ["ar"] = "أضف المكوّنات", ["en"] = "Add ingredients", ["de"] = "Zutaten hinzufügen" },
        ["nut_add_to_store"] = new() { ["ar"] = "يُضاف إلى {0}، غيّر المتجر", ["en"] = "Adding to {0}, change store", ["de"] = "Wird zu {0} hinzugefügt, Laden ändern" },
        ["nut_add_to_store_hint"] = new() { ["ar"] = "ما تكتبه يُضاف إلى هذا المتجر.", ["en"] = "What you type goes to this store.", ["de"] = "Was du eintippst, landet in diesem Laden." },
        ["nut_pick_title"] = new() { ["ar"] = "اختر المكوّنات", ["en"] = "Choose ingredients", ["de"] = "Zutaten auswählen" },
        ["nut_plan_week"] = new() { ["ar"] = "وجبات هذا الأسبوع", ["en"] = "This week's meals", ["de"] = "Gerichte dieser Woche" },
        ["nut_pick_hint"] = new() { ["ar"] = "حدّد ما تحتاج شراءه.", ["en"] = "Tick what you need to buy.", ["de"] = "Hake ab, was du kaufen musst." },
        ["nut_pick_all"] = new() { ["ar"] = "حدّد الكل", ["en"] = "Select all", ["de"] = "Alle auswählen" },
        ["nut_pick_none"] = new() { ["ar"] = "ألغِ التحديد", ["en"] = "Select none", ["de"] = "Keine auswählen" },
        ["nut_pick_on_list"] = new() { ["ar"] = "موجود في القائمة", ["en"] = "Already on the list", ["de"] = "Schon auf der Liste" },
        ["nut_pick_choose"] = new() { ["ar"] = "اختر مكوّنات لإضافتها", ["en"] = "Choose ingredients to add", ["de"] = "Wähle Zutaten zum Hinzufügen" },
        ["nut_pick_add"] = new() { ["ar"] = "أضف إلى القائمة ({0})", ["en"] = "Add to the list ({0})", ["de"] = "Auf die Liste ({0})" },
        ["nut_store_expand"] = new() { ["ar"] = "افتح {0}", ["en"] = "Show {0}", ["de"] = "{0} aufklappen" },
        ["nut_store_collapse"] = new() { ["ar"] = "اطوِ {0}", ["en"] = "Fold {0} away", ["de"] = "{0} zuklappen" },
        ["nut_stores_collapse_all"] = new() { ["ar"] = "اطوِ كل المتاجر", ["en"] = "Collapse all stores", ["de"] = "Alle Läden zuklappen" },
        ["nut_stores_expand_all"] = new() { ["ar"] = "افتح كل المتاجر", ["en"] = "Expand all stores", ["de"] = "Alle Läden aufklappen" },
        ["nut_tip_ok"] = new() { ["ar"] = "حسناً", ["en"] = "Got it", ["de"] = "Verstanden" },
        ["nut_tip_swipe_buy"] = new() { ["ar"] = "اسحب العنصر لليسار لتعليمه كمُشترى، ولليمين لحذفه.", ["en"] = "Swipe an item right to mark it bought, left to remove it.", ["de"] = "Wische einen Artikel nach rechts, um ihn als gekauft abzuhaken, nach links, um ihn zu entfernen." },
        ["nut_tip_fold_store"] = new() { ["ar"] = "اضغط على اسم المتجر لطيّ عناصره أو فتحها.", ["en"] = "Tap a store's name to fold its items away or open them.", ["de"] = "Tippe auf einen Laden, um seine Artikel ein- oder auszuklappen." },
        ["nut_tip_drag_meal"] = new() { ["ar"] = "اضغط مطولاً على وجبة ثم اسحبها إلى يوم أو وقت آخر.", ["en"] = "Hold a meal, then drag it to another day or time.", ["de"] = "Halte ein Gericht gedrückt und ziehe es auf einen anderen Tag oder eine andere Zeit." },
        ["home_menu"] = new() { ["ar"] = "القائمة", ["en"] = "Menu", ["de"] = "Menü" },
        ["nut_month_view"] = new() { ["ar"] = "عرض الشهر", ["en"] = "Month view", ["de"] = "Monatsansicht" },
        ["nut_copy_last_week"] = new() { ["ar"] = "انسخ الأسبوع الماضي", ["en"] = "Copy last week", ["de"] = "Letzte Woche übernehmen" },
        ["nut_shop_empty_title"] = new() { ["ar"] = "قائمتك فارغة", ["en"] = "Your list is empty", ["de"] = "Deine Liste ist leer" },
        ["nut_shop_empty_plan"] = new() { ["ar"] = "أضف ما تحتاجه وجبات هذا الأسبوع، أو اكتب عنصراً في الأعلى.", ["en"] = "Add what this week's meals need, or type an item above.", ["de"] = "Füge hinzu, was die Gerichte dieser Woche brauchen, oder tippe oben einen Artikel ein." },
        ["nut_shop_empty_type"] = new() { ["ar"] = "اكتب عنصراً في الأعلى، أو اختر مما تشتريه عادةً.", ["en"] = "Type an item above, or pick one you often buy.", ["de"] = "Tippe oben einen Artikel ein oder wähle einen, den du oft kaufst." },
        ["nut_plan_add_week"] = new() { ["ar"] = "أضف مكوّنات هذا الأسبوع", ["en"] = "Add this week's ingredients", ["de"] = "Zutaten dieser Woche hinzufügen" },
        ["nut_trip_start"] = new() { ["ar"] = "ابدأ التسوق", ["en"] = "Start shopping", ["de"] = "Einkauf starten" },
        ["nut_trip_now"] = new() { ["ar"] = "أنت تتسوق الآن", ["en"] = "Shopping now", ["de"] = "Du kaufst gerade ein" },
        ["nut_trip_progress"] = new() { ["ar"] = "اشتريت {0} من {1}", ["en"] = "{0} of {1} bought", ["de"] = "{0} von {1} gekauft" },
        ["nut_trip_all"] = new() { ["ar"] = "كل شيء في السلة", ["en"] = "Everything's in the basket", ["de"] = "Alles im Korb" },
        ["nut_trip_screen_on"] = new() { ["ar"] = "الشاشة تبقى مضاءة", ["en"] = "Screen stays on", ["de"] = "Bildschirm bleibt an" },
        ["nut_trip_done"] = new() { ["ar"] = "انتهيت", ["en"] = "Done", ["de"] = "Fertig" },
        ["nut_trip_left_title"] = new() { ["ar"] = "عناصر متبقية: {0}", ["en"] = "Items left: {0}", ["de"] = "Noch offen: {0}" },
        ["nut_trip_left_body"] = new() { ["ar"] = "انقلها إلى «لاحقاً» لجولتك القادمة، أو أبقها في القائمة.", ["en"] = "Move them to Later for your next trip, or keep them on the list.", ["de"] = "Verschiebe sie für den nächsten Einkauf auf „Später“ oder lass sie auf der Liste." },
        ["nut_trip_move_later"] = new() { ["ar"] = "انقلها إلى لاحقاً", ["en"] = "Move to Later", ["de"] = "Auf später verschieben" },
        ["nut_trip_keep"] = new() { ["ar"] = "أبقها في القائمة", ["en"] = "Keep on the list", ["de"] = "Auf der Liste lassen" },
        ["nut_trip_finished"] = new() { ["ar"] = "انتهى التسوق: اشتريت {0}", ["en"] = "Shopping done: {0} bought", ["de"] = "Einkauf beendet: {0} gekauft" },
        // 4.0: Home (today and the next two days), the Week grid and the tab bar
        ["nav_home"] = new() { ["ar"] = "الرئيسية", ["en"] = "Home", ["de"] = "Start" },
        ["nut_tomorrow"] = new() { ["ar"] = "غداً", ["en"] = "Tomorrow", ["de"] = "Morgen" },
        // {0} weekday, {1} day of the month, {2} month
        ["nut_day_date"] = new() { ["ar"] = "{0} {1} {2}", ["en"] = "{0} {1} {2}", ["de"] = "{0}, {1}. {2}" },
        ["nut_range_month"] = new() { ["ar"] = "{0} – {1} {2}", ["en"] = "{0} – {1} {2}", ["de"] = "{0}. – {1}. {2}" },
        ["nut_range_months"] = new() { ["ar"] = "{0} {1} – {2} {3}", ["en"] = "{0} {1} – {2} {3}", ["de"] = "{0}. {1} – {2}. {3}" },
        ["nut_x_of_y"] = new() { ["ar"] = "{0} من {1}", ["en"] = "{0} of {1}", ["de"] = "{0} von {1}" },
        ["nut_x_of_y_g"] = new() { ["ar"] = "{0} من {1} غ", ["en"] = "{0} of {1} g", ["de"] = "{0} von {1} g" },
        ["nut_x_of_y_glasses"] = new() { ["ar"] = "{0} من {1} أكواب", ["en"] = "{0} of {1} glasses", ["de"] = "{0} von {1} Gläsern" },
        ["nut_day_panel"] = new() { ["ar"] = "{0}: السعرات والبروتين والماء", ["en"] = "{0}: calories, protein and water", ["de"] = "{0}: Kalorien, Eiweiß und Wasser" },
        ["nut_glass_add"] = new() { ["ar"] = "أضف كوب ماء", ["en"] = "Add a glass of water", ["de"] = "Ein Glas Wasser hinzufügen" },
        ["nut_glass_remove"] = new() { ["ar"] = "أزل كوب ماء", ["en"] = "Remove a glass of water", ["de"] = "Ein Glas Wasser entfernen" },
        ["nut_targets_offline"] = new() { ["ar"] = "تظهر السعرات والبروتين عند عودة الاتصال.", ["en"] = "Calories and protein show again when you are online.", ["de"] = "Kalorien und Eiweiß erscheinen wieder, sobald du online bist." },
        ["nut_unknown_meal"] = new() { ["ar"] = "وجبة محذوفة", ["en"] = "Deleted meal", ["de"] = "Gelöschtes Gericht" },
        ["nut_week_this"] = new() { ["ar"] = "هذا الأسبوع", ["en"] = "This week", ["de"] = "Diese Woche" },
        ["nut_two_weeks_ago"] = new() { ["ar"] = "قبل أسبوعين", ["en"] = "2 weeks ago", ["de"] = "Vor 2 Wochen" },
        ["nut_weeks_ago"] = new() { ["ar"] = "قبل {0} أسابيع", ["en"] = "{0} weeks ago", ["de"] = "Vor {0} Wochen" },
        ["nut_col_snack"] = new() { ["ar"] = "سناك", ["en"] = "Snack", ["de"] = "Snack" },
        ["nut_col_snacks"] = new() { ["ar"] = "سناكات", ["en"] = "Snacks", ["de"] = "Snacks" },
        ["meals_show_all_languages"] = new() { ["ar"] = "أظهر وجبات كل اللغات", ["en"] = "Show meals in every language", ["de"] = "Gerichte in allen Sprachen zeigen" },
        ["meals_show_app_language"] = new() { ["ar"] = "أظهر وجبات لغتي فقط", ["en"] = "Only show meals in my language", ["de"] = "Nur Gerichte in meiner Sprache zeigen" },
        ["nut_open_meal"] = new() { ["ar"] = "تفاصيل {0}", ["en"] = "About {0}", ["de"] = "Mehr zu {0}" },
        ["nut_eaten_q"] = new() { ["ar"] = "أكلتها؟", ["en"] = "Eaten?", ["de"] = "Gegessen?" },
        ["nut_eaten_short"] = new() { ["ar"] = "أُكلت", ["en"] = "Eaten", ["de"] = "Gegessen" },
        ["nut_add_short"] = new() { ["ar"] = "أضف", ["en"] = "Add", ["de"] = "Hinzufügen" },
        ["nut_kcal_n"] = new() { ["ar"] = "{0} سعرة", ["en"] = "{0} kcal", ["de"] = "{0} kcal" },
        ["nut_grams"] = new() { ["ar"] = "{0} غ", ["en"] = "{0} g", ["de"] = "{0} g" },
        ["nut_protein_n"] = new() { ["ar"] = "{0} غ بروتين", ["en"] = "{0} g protein", ["de"] = "{0} g Eiweiß" },
        ["nut_kcal_g"] = new() { ["ar"] = "{0} سعرة · {1} غ", ["en"] = "{0} kcal · {1} g", ["de"] = "{0} kcal · {1} g" },
        ["nut_kcal_left"] = new() { ["ar"] = "باقي {0} سعرة", ["en"] = "{0} kcal left", ["de"] = "Noch {0} kcal" },
        ["nut_kcal_over"] = new() { ["ar"] = "فوق الهدف بـ {0} سعرة", ["en"] = "{0} kcal over", ["de"] = "{0} kcal darüber" },
        ["nut_kcal_eaten"] = new() { ["ar"] = "أكلت {0} سعرة", ["en"] = "{0} kcal eaten", ["de"] = "{0} kcal gegessen" },
        ["nut_protein_left"] = new() { ["ar"] = "باقي {0} غ بروتين", ["en"] = "{0} g protein left", ["de"] = "Noch {0} g Eiweiß" },
        ["nut_meals_eaten"] = new() { ["ar"] = "أُكلت {0} من {1}", ["en"] = "{0} of {1} eaten", ["de"] = "{0} von {1} gegessen" },
        ["nut_in"] = new() { ["ar"] = "بعد {0}", ["en"] = "in {0}", ["de"] = "in {0}" },
        ["nut_day_num"] = new() { ["ar"] = "{0} {1}", ["en"] = "{0} {1}", ["de"] = "{0}, {1}." },
        ["nut_day_slot_at"] = new() { ["ar"] = "{0}، {1} {2}", ["en"] = "{0}, {1} {2}", ["de"] = "{0}, {1} {2}" },
        ["nut_to_cook"] = new() { ["ar"] = "طبخ", ["en"] = "to cook", ["de"] = "Kochzeit" },
        ["nut_recipe"] = new() { ["ar"] = "الوصفة", ["en"] = "Recipe", ["de"] = "Rezept" },
        ["nut_more_options"] = new() { ["ar"] = "خيارات أكثر", ["en"] = "More options", ["de"] = "Weitere Optionen" },
        ["nut_fewer_options"] = new() { ["ar"] = "خيارات أقل", ["en"] = "Fewer options", ["de"] = "Weniger Optionen" },
        ["nut_nutrition"] = new() { ["ar"] = "القيم الغذائية", ["en"] = "Nutrition", ["de"] = "Nährwerte" },
        ["nut_meals_planned"] = new() { ["ar"] = "{0} من {1} وجبة مخططة", ["en"] = "{0} of {1} meals planned", ["de"] = "{0} von {1} Mahlzeiten geplant" },
        ["nut_fill_gaps"] = new() { ["ar"] = "املأ الفراغات", ["en"] = "Fill the gaps", ["de"] = "Lücken füllen" },
        ["nut_fill_body"] = new() { ["ar"] = "الأماكن الفارغة من الآن فصاعداً: {0}. نختار لكل منها وجبة تناسبها، وما خططت له يبقى كما هو.", ["en"] = "Empty places from now on: {0}. Each gets a random meal that suits it. What you planned stays as it is.", ["de"] = "Freie Plätze ab jetzt: {0}. Jeder bekommt ein zufälliges Gericht, das passt. Was du geplant hast, bleibt." },
        ["nut_filled_toast"] = new() { ["ar"] = "وجبات أُضيفت: {0}", ["en"] = "Meals added: {0}", ["de"] = "Gerichte hinzugefügt: {0}" },
        ["nut_fill_none"] = new() { ["ar"] = "لا توجد وجبة مناسبة للأماكن الفارغة.", ["en"] = "No meal in the library suits the empty places.", ["de"] = "Kein Gericht der Sammlung passt zu den freien Plätzen." },
        ["avatar_title"] = new() { ["ar"] = "صورتك الشخصية", ["en"] = "Your photo", ["de"] = "Dein Profilbild" },
        ["avatar_hint"] = new() { ["ar"] = "يراها أصدقاؤك بجانب اسمك.", ["en"] = "Your friends see it next to your name.", ["de"] = "Deine Freunde sehen es neben deinem Namen." },
        ["avatar_add"] = new() { ["ar"] = "أضف صورة أو اختر صورة رمزية", ["en"] = "Add a photo or pick an avatar", ["de"] = "Foto hinzufügen oder Avatar wählen" },
        ["avatar_change"] = new() { ["ar"] = "غيّر الصورة", ["en"] = "Change photo or avatar", ["de"] = "Foto oder Avatar ändern" },
        ["avatar_camera"] = new() { ["ar"] = "التقط صورة", ["en"] = "Take a photo", ["de"] = "Foto aufnehmen" },
        ["avatar_gallery"] = new() { ["ar"] = "اختر من الصور", ["en"] = "Choose a photo", ["de"] = "Foto auswählen" },
        ["avatar_pick"] = new() { ["ar"] = "أو اختر صورة رمزية", ["en"] = "Or pick an avatar", ["de"] = "Oder wähle einen Avatar" },
        ["avatar_none"] = new() { ["ar"] = "أظهر الحرف الأول من اسمي بدلاً منها", ["en"] = "Show my initial instead", ["de"] = "Stattdessen meinen Anfangsbuchstaben zeigen" },
        ["avatar_crop_title"] = new() { ["ar"] = "اضبط صورتك", ["en"] = "Position your photo", ["de"] = "Foto ausrichten" },
        ["avatar_crop_hint"] = new() { ["ar"] = "حرّك الصورة وكبّرها حتى تناسب الدائرة.", ["en"] = "Move and zoom it until it fits the circle.", ["de"] = "Verschiebe und zoome, bis es in den Kreis passt." },
        ["avatar_zoom"] = new() { ["ar"] = "التكبير", ["en"] = "Zoom", ["de"] = "Zoom" },
        ["avatar_save"] = new() { ["ar"] = "حفظ الصورة", ["en"] = "Save photo", ["de"] = "Foto speichern" },
        ["avatar_saved"] = new() { ["ar"] = "تم تحديث صورتك", ["en"] = "Your photo is updated", ["de"] = "Dein Profilbild ist aktualisiert" },
        ["avatar_removed"] = new() { ["ar"] = "أُزيلت صورتك", ["en"] = "Your photo is removed", ["de"] = "Dein Profilbild ist entfernt" },
        ["avatar_unreadable"] = new() { ["ar"] = "تعذّر فتح هذه الصورة. جرّب صورة أخرى.", ["en"] = "This picture couldn't be opened. Try another one.", ["de"] = "Dieses Bild konnte nicht geöffnet werden. Versuche ein anderes." },
        ["avatar_hijab-teal"] = new() { ["ar"] = "امرأة بحجاب أخضر", ["en"] = "Woman with a teal hijab", ["de"] = "Frau mit grünem Hidschab" },
        ["avatar_hijab-rose"] = new() { ["ar"] = "امرأة بحجاب وردي", ["en"] = "Woman with a pink hijab", ["de"] = "Frau mit rosa Hidschab" },
        ["avatar_long-hair"] = new() { ["ar"] = "امرأة بشعر طويل", ["en"] = "Woman with long hair", ["de"] = "Frau mit langen Haaren" },
        ["avatar_curly-hair"] = new() { ["ar"] = "امرأة بشعر مجعد", ["en"] = "Woman with curly hair", ["de"] = "Frau mit Locken" },
        ["avatar_bun-glasses"] = new() { ["ar"] = "امرأة بنظارة", ["en"] = "Woman with glasses", ["de"] = "Frau mit Brille" },
        ["avatar_beard"] = new() { ["ar"] = "رجل بلحية", ["en"] = "Man with a beard", ["de"] = "Mann mit Bart" },
        ["avatar_keffiyeh"] = new() { ["ar"] = "رجل بشماغ", ["en"] = "Man with a keffiyeh", ["de"] = "Mann mit Kufiya" },
        ["avatar_short-hair"] = new() { ["ar"] = "رجل بشعر قصير", ["en"] = "Man with short hair", ["de"] = "Mann mit kurzen Haaren" },
        ["avatar_fade"] = new() { ["ar"] = "رجل مبتسم", ["en"] = "Smiling man", ["de"] = "Lächelnder Mann" },
        ["avatar_cap"] = new() { ["ar"] = "ولد بقبعة", ["en"] = "Boy with a cap", ["de"] = "Junge mit Kappe" },
        ["avatar_grandma"] = new() { ["ar"] = "جدة", ["en"] = "Grandmother", ["de"] = "Großmutter" },
        ["avatar_grandpa"] = new() { ["ar"] = "جد", ["en"] = "Grandfather", ["de"] = "Großvater" },
        ["avatar_pomegranate"] = new() { ["ar"] = "رمانة", ["en"] = "Pomegranate", ["de"] = "Granatapfel" },
        ["avatar_lemon"] = new() { ["ar"] = "ليمونة", ["en"] = "Lemon", ["de"] = "Zitrone" },
        ["avatar_olives"] = new() { ["ar"] = "زيتون", ["en"] = "Olives", ["de"] = "Oliven" },
        ["avatar_eggplant"] = new() { ["ar"] = "باذنجان", ["en"] = "Eggplant", ["de"] = "Aubergine" },
        ["avatar_avocado"] = new() { ["ar"] = "أفوكادو", ["en"] = "Avocado", ["de"] = "Avocado" },
        ["avatar_strawberry"] = new() { ["ar"] = "فراولة", ["en"] = "Strawberry", ["de"] = "Erdbeere" },
        ["avatar_watermelon"] = new() { ["ar"] = "بطيخ", ["en"] = "Watermelon", ["de"] = "Wassermelone" },
        ["avatar_coffee"] = new() { ["ar"] = "قهوة", ["en"] = "Coffee", ["de"] = "Kaffee" },
        ["nut_added_by"] = new() { ["ar"] = "إضافة: {0}", ["en"] = "Added by {0}", ["de"] = "Hinzugefügt von {0}" },
        ["nut_added_by_you"] = new() { ["ar"] = "إضافتك", ["en"] = "Added by you", ["de"] = "Von dir hinzugefügt" },
        ["nut_bought_by"] = new() { ["ar"] = "شراء: {0}", ["en"] = "Bought by {0}", ["de"] = "Gekauft von {0}" },
        ["nut_bought_by_you"] = new() { ["ar"] = "اشتريته أنت", ["en"] = "Bought by you", ["de"] = "Von dir gekauft" }, // key + "_you" (ShoppingPage.PersonPicture)
        ["nut_bought_today"] = new() { ["ar"] = "مشتريات اليوم ({0})", ["en"] = "Bought today ({0})", ["de"] = "Heute gekauft ({0})" },
        ["nut_heart_give"] = new() { ["ar"] = "أرسل قلباً: {0}", ["en"] = "Give {0} a heart", ["de"] = "{0} ein Herz geben" },
        ["nut_heart_sent"] = new() { ["ar"] = "تم إرسال القلب إلى {0}", ["en"] = "Heart sent to {0}", ["de"] = "Herz an {0} gesendet" },
        ["nut_want"] = new() { ["ar"] = "أريدها أنا أيضاً", ["en"] = "I want this too", ["de"] = "Will ich auch" },
        ["nut_want_in"] = new() { ["ar"] = "في خطتك", ["en"] = "In your plan", ["de"] = "In deinem Plan" },
        ["nut_want_full"] = new() { ["ar"] = "لا مكان فارغ هذا الأسبوع ولا الأسبوع القادم.", ["en"] = "No free place this week or next.", ["de"] = "Diese und nächste Woche ist kein Platz frei." },
        ["nut_heart_one"] = new() { ["ar"] = "قلب من {0} على {1}", ["en"] = "A heart from {0} for {1}", ["de"] = "Ein Herz von {0} für {1}" },
        ["nut_heart_many"] = new() { ["ar"] = "قلوب جديدة: {0}", ["en"] = "{0} new hearts", ["de"] = "{0} neue Herzen" },
        ["nut_hearts"] = new() { ["ar"] = "قلوب على وجباتك", ["en"] = "Hearts for your meals", ["de"] = "Herzen für deine Gerichte" },
        ["nut_hearts_from"] = new() { ["ar"] = "قلب من {0}", ["en"] = "A heart from {0}", ["de"] = "Ein Herz von {0}" },
        ["invite_button"] = new() { ["ar"] = "ادعُ صديقاً برابط", ["en"] = "Invite a friend by link", ["de"] = "Freunde per Link einladen" },
        ["invite_share_title"] = new() { ["ar"] = "دعوة إلى مكدوس", ["en"] = "Invitation to Makdous", ["de"] = "Einladung zu Makdous" },
        ["invite_text"] = new() { ["ar"] = "دعوة من {0} إلى مكدوس لنخطط وجباتنا معاً:\n{1}", ["en"] = "{0} invites you to plan meals together on Makdous:\n{1}", ["de"] = "{0} lädt dich ein, bei Makdous gemeinsam Mahlzeiten zu planen:\n{1}" },
        ["invite_copied"] = new() { ["ar"] = "تم نسخ الدعوة. الصقها في واتساب أو أي محادثة.", ["en"] = "Invitation copied. Paste it into WhatsApp or any chat.", ["de"] = "Einladung kopiert. Füge sie in WhatsApp oder einen Chat ein." },
        ["invite_title"] = new() { ["ar"] = "دعوة من {0}", ["en"] = "{0} invites you", ["de"] = "{0} lädt dich ein" },
        ["invite_about"] = new() { ["ar"] = "مكدوس يخطط وجبات عائلتك للأسبوع ويجهز قائمة المشتريات.", ["en"] = "Makdous plans your family’s meals for the week and keeps the shopping list.", ["de"] = "Makdous plant die Mahlzeiten deiner Familie für die Woche und führt die Einkaufsliste." },
        ["invite_ready_body"] = new() { ["ar"] = "بعد القبول يرى كل منكما وجبات الآخر المخططة. الوزن لا يُشارَك أبداً.", ["en"] = "Once you accept, you see each other’s planned meals. Weight is never shared.", ["de"] = "Nach dem Annehmen seht ihr gegenseitig eure geplanten Gerichte. Gewicht wird nie geteilt." },
        ["invite_ask_body"] = new() { ["ar"] = "أرسل طلب صداقة إلى {0}. بعد قبوله يرى كل منكما وجبات الآخر المخططة.", ["en"] = "Send {0} a friend request. Once it is accepted, you see each other’s planned meals.", ["de"] = "Sende {0} eine Freundschaftsanfrage. Sobald sie angenommen ist, seht ihr gegenseitig eure geplanten Gerichte." },
        ["invite_name"] = new() { ["ar"] = "اختر اسماً يظهر لأصدقائك", ["en"] = "Choose a name your friends will see", ["de"] = "Wähle einen Namen, den deine Freunde sehen" },
        ["invite_name_rule"] = new() { ["ar"] = "من 3 إلى 20 حرفاً إنجليزياً أو رقماً أو _", ["en"] = "3 to 20 English letters, numbers or _", ["de"] = "3 bis 20 Buchstaben (a–z), Ziffern oder _" },
        ["invite_accept"] = new() { ["ar"] = "قبول الدعوة", ["en"] = "Accept invitation", ["de"] = "Einladung annehmen" },
        ["invite_asked_title"] = new() { ["ar"] = "تم إرسال الطلب", ["en"] = "Request sent", ["de"] = "Anfrage gesendet" },
        ["invite_asked_body"] = new() { ["ar"] = "بعد أن يقبله {0} يرى كل منكما وجبات الآخر المخططة.", ["en"] = "Once {0} accepts it, you see each other’s planned meals.", ["de"] = "Sobald {0} sie annimmt, seht ihr gegenseitig eure geplanten Gerichte." },
        ["invite_friends_title"] = new() { ["ar"] = "أنت و{0} صديقان", ["en"] = "You and {0} are friends", ["de"] = "Du und {0} seid befreundet" },
        ["invite_friends_body"] = new() { ["ar"] = "تجد أسبوع {0} في صفحة الأصدقاء.", ["en"] = "You find {0}’s week under Friends.", ["de"] = "Die Woche von {0} findest du unter Freunde." },
        ["invite_see_week"] = new() { ["ar"] = "شاهد أسبوع {0}", ["en"] = "See {0}’s week", ["de"] = "Woche von {0} ansehen" },
        ["invite_my_week"] = new() { ["ar"] = "خطّط أسبوعي", ["en"] = "Plan my week", ["de"] = "Meine Woche planen" },
        ["invite_own_title"] = new() { ["ar"] = "هذا رابط دعوتك", ["en"] = "This is your own invitation", ["de"] = "Das ist deine eigene Einladung" },
        ["invite_own_body"] = new() { ["ar"] = "أرسله إلى من تريد دعوته.", ["en"] = "Send it to the person you want to invite.", ["de"] = "Schick sie der Person, die du einladen möchtest." },
        ["invite_gone_title"] = new() { ["ar"] = "هذه الدعوة لم تعد تعمل", ["en"] = "This invitation no longer works", ["de"] = "Diese Einladung funktioniert nicht mehr" },
        ["invite_gone_body"] = new() { ["ar"] = "اطلب رابطاً جديداً.", ["en"] = "Ask for a new link.", ["de"] = "Bitte um einen neuen Link." },
        ["invite_open_app"] = new() { ["ar"] = "افتح مكدوس", ["en"] = "Open Makdous", ["de"] = "Makdous öffnen" },
        ["invite_have"] = new() { ["ar"] = "أستخدم مكدوس بالفعل", ["en"] = "I already use Makdous", ["de"] = "Ich nutze Makdous schon" },
        ["invite_have_body"] = new() { ["ar"] = "انسخ الرابط، ثم افتح مكدوس من شاشتك الرئيسية والصقه في أعلى صفحة الأصدقاء.", ["en"] = "Copy the link, open Makdous from your home screen and paste it at the top of Friends.", ["de"] = "Kopiere den Link, öffne Makdous vom Startbildschirm und füge ihn oben unter Freunde ein." },
        ["invite_copy_link"] = new() { ["ar"] = "نسخ الرابط", ["en"] = "Copy link", ["de"] = "Link kopieren" },
        ["invite_link_copied"] = new() { ["ar"] = "تم نسخ الرابط.", ["en"] = "Link copied.", ["de"] = "Link kopiert." },
        ["invite_sign_in"] = new() { ["ar"] = "أو سجّل الدخول ببريدك", ["en"] = "Or sign in with your email", ["de"] = "Oder mit deiner E-Mail anmelden" },
        ["nut_comment_on"] = new() { ["ar"] = "تعليق على {0}", ["en"] = "Comment on {0}", ["de"] = "{0} kommentieren" },
        ["nut_messages"] = new() { ["ar"] = "الرسائل", ["en"] = "Messages", ["de"] = "Nachrichten" },
        ["nut_chat_start"] = new() { ["ar"] = "ابدأ محادثة", ["en"] = "Start a chat", ["de"] = "Chat beginnen" },
        ["nut_chat_with"] = new() { ["ar"] = "محادثة مع {0}", ["en"] = "Chat with {0}", ["de"] = "Chat mit {0}" },
        ["nut_chat_new_from"] = new() { ["ar"] = "رسالة جديدة من {0}", ["en"] = "New message from {0}", ["de"] = "Neue Nachricht von {0}" },
        ["nut_chat_many"] = new() { ["ar"] = "محادثات فيها رسائل جديدة: {0}", ["en"] = "{0} chats with new messages", ["de"] = "{0} Chats mit neuen Nachrichten" },
        ["nut_chat_empty"] = new() { ["ar"] = "اكتب إلى {0} عن وجباتكما. لا ترسل هنا كلمات مرور أو أي معلومات سرية.", ["en"] = "Write to {0} about your meals. Don’t send passwords or anything secret here.", ["de"] = "Schreib {0} über eure Gerichte. Sende hier keine Passwörter oder Geheimnisse." },
        ["nut_chat_ph"] = new() { ["ar"] = "رسالة", ["en"] = "Message", ["de"] = "Nachricht" },
        ["nut_chat_send"] = new() { ["ar"] = "إرسال", ["en"] = "Send", ["de"] = "Senden" },
        ["nut_chat_you"] = new() { ["ar"] = "أنت", ["en"] = "You", ["de"] = "Du" },
        ["nut_chat_unquote"] = new() { ["ar"] = "إزالة الوجبة من الرسالة", ["en"] = "Remove the meal from the message", ["de"] = "Gericht aus der Nachricht entfernen" },
        ["nut_chat_earlier"] = new() { ["ar"] = "عرض الرسائل الأقدم", ["en"] = "Show earlier messages", ["de"] = "Frühere Nachrichten anzeigen" },
        ["nut_chat_not_sent"] = new() { ["ar"] = "لم تُرسل الرسالة. حاول مرة أخرى.", ["en"] = "Message not sent. Please try again.", ["de"] = "Nachricht nicht gesendet. Bitte versuch es noch einmal." },
        ["nut_chat_not_friends"] = new() { ["ar"] = "يمكنك الكتابة إلى أصدقائك فقط.", ["en"] = "You can only write to your friends.", ["de"] = "Du kannst nur deinen Freunden schreiben." },
        ["nut_yesterday"] = new() { ["ar"] = "أمس", ["en"] = "Yesterday", ["de"] = "Gestern" },
        ["nut_friends_news"] = new() { ["ar"] = "جديد من الأصدقاء: {0}", ["en"] = "New from friends: {0}", ["de"] = "Neu von Freunden: {0}" },
        ["acc_protect_title"] = new() { ["ar"] = "حماية حسابك", ["en"] = "Protect your account", ["de"] = "Schütze dein Konto" },
        ["acc_protect_lead"] = new() { ["ar"] = "بالبريد الإلكتروني وكلمة مرور يُفتح حسابك من جديد على أي هاتف، ولا يفتحه أحد غيرك.", ["en"] = "With an email and a password you can open your account again on any phone, and nobody else can.", ["de"] = "Mit E-Mail und Passwort öffnest du dein Konto auf jedem Handy wieder, und niemand sonst kann es." },
        ["acc_protect"] = new() { ["ar"] = "حماية الحساب", ["en"] = "Protect account", ["de"] = "Konto schützen" },
        ["acc_password"] = new() { ["ar"] = "كلمة المرور", ["en"] = "Password", ["de"] = "Passwort" },
        ["acc_password_new"] = new() { ["ar"] = "كلمة مرور جديدة", ["en"] = "New password", ["de"] = "Neues Passwort" },
        ["acc_password_rule"] = new() { ["ar"] = "8 أحرف أو أكثر", ["en"] = "At least 8 characters", ["de"] = "Mindestens 8 Zeichen" },
        ["acc_show_password"] = new() { ["ar"] = "إظهار كلمة المرور", ["en"] = "Show password", ["de"] = "Passwort anzeigen" },
        ["acc_have"] = new() { ["ar"] = "لدي حساب بالفعل", ["en"] = "I already have an account", ["de"] = "Ich habe schon ein Konto" },
        ["acc_have_not"] = new() { ["ar"] = "ليس لدي حساب بعد", ["en"] = "I don't have an account yet", ["de"] = "Ich habe noch kein Konto" },
        ["acc_sign_in_lead"] = new() { ["ar"] = "يفتح حسابك على هذا الهاتف.", ["en"] = "Opens your account on this phone.", ["de"] = "Öffnet dein Konto auf diesem Handy." },
        ["acc_sign_in_instead"] = new() { ["ar"] = "تسجيل الدخول به", ["en"] = "Sign in with it", ["de"] = "Damit anmelden" },
        ["acc_stays"] = new() { ["ar"] = "ما خُطّط على هذا الهاتف يبقى في حسابه الحالي ولا ينتقل إلى الحساب الآخر.", ["en"] = "What is planned on this phone stays in its current account and does not move to the other one.", ["de"] = "Was auf diesem Handy geplant ist, bleibt in seinem bisherigen Konto und zieht nicht ins andere um." },
        ["acc_leave_plan"] = new() { ["ar"] = "الحساب الحالي على هذا الهاتف بلا بريد إلكتروني. بعد الدخول إلى حساب آخر لا يمكن فتحه من جديد، ولا ما خُطّط فيه.", ["en"] = "The account on this phone has no email. Once you sign in to another one, it can't be opened again, nor can what is planned in it.", ["de"] = "Das Konto auf diesem Handy hat keine E-Mail. Sobald du dich bei einem anderen anmeldest, lässt es sich nicht mehr öffnen, und was darin geplant ist, auch nicht." },
        ["acc_leave_yes"] = new() { ["ar"] = "الدخول رغم ذلك", ["en"] = "Sign in anyway", ["de"] = "Trotzdem anmelden" },
        ["acc_leave_protect"] = new() { ["ar"] = "حماية الحساب الحالي أولاً", ["en"] = "Protect the current one first", ["de"] = "Erst das jetzige schützen" },
        ["acc_forgot"] = new() { ["ar"] = "نسيت كلمة المرور؟", ["en"] = "Forgot password?", ["de"] = "Passwort vergessen?" },
        ["acc_reset_lead"] = new() { ["ar"] = "نرسل إلى بريدك رابطاً لاختيار كلمة مرور جديدة.", ["en"] = "We'll email you a link to choose a new password.", ["de"] = "Wir schicken dir einen Link, mit dem du ein neues Passwort wählst." },
        ["acc_reset_send"] = new() { ["ar"] = "إرسال الرابط", ["en"] = "Send link", ["de"] = "Link senden" },
        ["acc_reset_sent"] = new() { ["ar"] = "إذا كان لهذا البريد حساب، فالرابط في الطريق إليه. قد يكون في مجلد الرسائل غير المرغوبة.", ["en"] = "If this email has an account, the link is on its way. It may be in the spam folder.", ["de"] = "Wenn es zu dieser E-Mail ein Konto gibt, ist der Link unterwegs. Er kann im Spam-Ordner liegen." },
        ["acc_back_sign_in"] = new() { ["ar"] = "العودة إلى تسجيل الدخول", ["en"] = "Back to sign in", ["de"] = "Zurück zur Anmeldung" },
        ["acc_protected_toast"] = new() { ["ar"] = "حسابك محمي الآن", ["en"] = "Your account is protected now", ["de"] = "Dein Konto ist jetzt geschützt" },
        ["acc_taken_title"] = new() { ["ar"] = "هذا الحساب مفتوح على هاتف آخر", ["en"] = "This account is open on another phone", ["de"] = "Dieses Konto ist auf einem anderen Handy offen" },
        ["acc_taken_body"] = new() { ["ar"] = "لاستخدامه هنا أيضاً، يُضاف بريد وكلمة مرور على الهاتف الآخر (الإعدادات، حماية الحساب)، ثم يُسجَّل الدخول بهما هنا.", ["en"] = "To use it here too, add an email and password on the other phone (Settings, Protect account), then sign in with them here.", ["de"] = "Um es auch hier zu nutzen, füge auf dem anderen Handy E-Mail und Passwort hinzu (Einstellungen, Konto schützen) und melde dich hier damit an." },
        ["acc_locked_title"] = new() { ["ar"] = "هذا الحساب مقفل", ["en"] = "This account is locked", ["de"] = "Dieses Konto ist gesperrt" },
        ["acc_locked_body"] = new() { ["ar"] = "لم يُفتح مكدوس على هذا الهاتف قبل حماية الحسابات. بياناتك كلها محفوظة، ويمكن لمن يدير مكدوس فتح الحساب من جديد.", ["en"] = "Makdous was not opened on this phone before accounts were protected. Everything is safe, and the person who runs Makdous can unlock it for you.", ["de"] = "Makdous wurde auf diesem Handy nicht geöffnet, bevor die Konten geschützt wurden. Alles ist noch da, und wer Makdous betreibt, kann es für dich entsperren." },
        ["acc_expired_title"] = new() { ["ar"] = "تسجيل الدخول من جديد", ["en"] = "Please sign in again", ["de"] = "Bitte melde dich neu an" },
        ["acc_expired_body"] = new() { ["ar"] = "لم يعد الدخول على هذا الهاتف صالحاً، مثلاً بعد تغيير البريد أو كلمة المرور.", ["en"] = "The sign-in on this phone is no longer valid, for example after a new email or password.", ["de"] = "Die Anmeldung auf diesem Handy gilt nicht mehr, zum Beispiel nach einer neuen E-Mail oder einem neuen Passwort." },
        ["acc_start_new"] = new() { ["ar"] = "البدء من جديد على هذا الهاتف", ["en"] = "Start new on this phone", ["de"] = "Auf diesem Handy neu anfangen" },
        ["acc_start_new_body"] = new() { ["ar"] = "يبدأ هذا الهاتف بحساب فارغ، ويبقى الحساب الحالي كما هو.", ["en"] = "This phone starts with an empty account. The current one stays as it is.", ["de"] = "Dieses Handy beginnt mit einem leeren Konto. Das bisherige bleibt, wie es ist." },
        ["acc_start_new_lost"] = new() { ["ar"] = "يبدأ هذا الهاتف بحساب فارغ، ولا يمكنه فتح الحساب الحالي بعد ذلك.", ["en"] = "This phone starts with an empty account and can't open the current one after that.", ["de"] = "Dieses Handy beginnt mit einem leeren Konto und kann das bisherige danach nicht mehr öffnen." },
        ["acc_start_new_yes"] = new() { ["ar"] = "نعم، البدء من جديد", ["en"] = "Yes, start new", ["de"] = "Ja, neu anfangen" },
        ["acc_err_offline"] = new() { ["ar"] = "لا يوجد اتصال الآن. الرجاء المحاولة عند عودة الإنترنت.", ["en"] = "No connection. Try again when you're online.", ["de"] = "Keine Verbindung. Versuch es noch einmal, wenn du online bist." },
        ["acc_err_wrong"] = new() { ["ar"] = "البريد أو كلمة المرور غير صحيحة.", ["en"] = "That email or password isn't right.", ["de"] = "E-Mail oder Passwort stimmt nicht." },
        ["acc_err_taken"] = new() { ["ar"] = "لهذا البريد حساب بالفعل.", ["en"] = "This email already has an account.", ["de"] = "Zu dieser E-Mail gibt es schon ein Konto." },
        ["acc_err_weak"] = new() { ["ar"] = "كلمة المرور قصيرة أو سهلة جداً.", ["en"] = "This password is too short or too easy.", ["de"] = "Dieses Passwort ist zu kurz oder zu einfach." },
        ["acc_err_many"] = new() { ["ar"] = "محاولات كثيرة. الرجاء الانتظار قليلاً ثم المحاولة من جديد.", ["en"] = "Too many tries. Wait a little, then try again.", ["de"] = "Zu viele Versuche. Warte kurz und versuch es dann noch einmal." },
        ["acc_err_unavailable"] = new() { ["ar"] = "تسجيل الدخول غير متاح الآن.", ["en"] = "Signing in isn't available right now.", ["de"] = "Die Anmeldung ist gerade nicht verfügbar." },
        ["acc_card_body"] = new() { ["ar"] = "حسابك على هذا الهاتف فقط. إذا ضاع الهاتف، ضاع الوصول إليه.", ["en"] = "Your account is only on this phone. If the phone is lost, so is the way into it.", ["de"] = "Dein Konto ist nur auf diesem Handy. Ist das Handy weg, kommst du nicht mehr hinein." },
        ["acc_other"] = new() { ["ar"] = "الدخول إلى حساب آخر", ["en"] = "Sign in to another account", ["de"] = "Bei einem anderen Konto anmelden" },
        // {0} = the new address
        ["acc_change_waiting"] = new() { ["ar"] = "أرسلنا رابطاً إلى {0}. يتغيّر بريدك عند فتحه.", ["en"] = "We sent a link to {0}. Your email changes once you open it.", ["de"] = "Wir haben einen Link an {0} geschickt. Sobald du ihn öffnest, gilt die neue E-Mail." },
        ["acc_check_email"] = new() { ["ar"] = "بهذا البريد يُفتح حسابك من جديد. هل هو صحيح؟", ["en"] = "You'll sign in with this email. Is it right?", ["de"] = "Damit meldest du dich an. Stimmt die E-Mail?" },
        ["acc_check_yes"] = new() { ["ar"] = "نعم، حماية الحساب", ["en"] = "Yes, protect account", ["de"] = "Ja, Konto schützen" },
        ["acc_send_again"] = new() { ["ar"] = "إرسال مرة أخرى", ["en"] = "Send again", ["de"] = "Noch einmal senden" },
        ["acc_sent_toast"] = new() { ["ar"] = "تم إرسال الرابط. قد يكون في مجلد الرسائل غير المرغوبة.", ["en"] = "Link sent. It may be in the spam folder.", ["de"] = "Link gesendet. Er kann im Spam-Ordner liegen." },
        ["acc_change_email"] = new() { ["ar"] = "تغيير البريد", ["en"] = "Change email", ["de"] = "E-Mail ändern" },
        ["acc_change_email_body"] = new() { ["ar"] = "نرسل رابطاً إلى البريد الجديد، ويتغيّر بريد حسابك عند فتحه.", ["en"] = "We'll send a link to the new address. Your account's email changes once you open it.", ["de"] = "Wir schicken einen Link an die neue Adresse. Sobald du ihn öffnest, ändert sich die E-Mail deines Kontos." },
        ["acc_new_email"] = new() { ["ar"] = "البريد الجديد", ["en"] = "New email", ["de"] = "Neue E-Mail" },
        ["acc_change_password"] = new() { ["ar"] = "تغيير كلمة المرور", ["en"] = "Change password", ["de"] = "Passwort ändern" },
        ["acc_password_mail_toast"] = new() { ["ar"] = "أرسلنا إلى {0} رابطاً لكلمة مرور جديدة.", ["en"] = "We sent a link for a new password to {0}.", ["de"] = "Wir haben einen Link für ein neues Passwort an {0} geschickt." },
        ["acc_sign_out_title"] = new() { ["ar"] = "تسجيل الخروج من هذا الهاتف؟", ["en"] = "Sign out on this phone?", ["de"] = "Auf diesem Handy abmelden?" },
        ["acc_sign_out_body"] = new() { ["ar"] = "يبقى كل شيء في حسابك، ويُفتح من جديد بالبريد وكلمة المرور.", ["en"] = "Everything stays in your account. Your email and password open it again.", ["de"] = "Alles bleibt in deinem Konto. Mit E-Mail und Passwort kommst du wieder hinein." },
        ["acc_sign_in_key"] = new() { ["ar"] = "عند الدخول إلى حساب آخر يُحذف مفتاح Gemini من هذا الهاتف.", ["en"] = "Signing in to another account removes your Gemini key from this phone.", ["de"] = "Wenn du dich bei einem anderen Konto anmeldest, wird dein Gemini-Schlüssel von diesem Handy entfernt." },
        ["acc_sign_out_key"] = new() { ["ar"] = "يُحذف مفتاح Gemini من هذا الهاتف.", ["en"] = "Your Gemini key is removed from this phone.", ["de"] = "Dein Gemini-Schlüssel wird von diesem Handy entfernt." },
        ["acc_sign_out_pending"] = new() { ["ar"] = "تغييرات لم تُرسل بعد وستُفقد: {0}", ["en"] = "Changes not sent yet, which will be lost: {0}", ["de"] = "Noch nicht gesendete Änderungen, die verloren gehen: {0}" },
        ["acc_line_taken"] = new() { ["ar"] = "تسجيل الدخول لإبقاء حسابك هنا", ["en"] = "Sign in to keep your account here", ["de"] = "Melde dich an, um dein Konto hier zu behalten" },
        ["friends_err_self"] = new() { ["ar"] = "لا يمكنك إضافة نفسك.", ["en"] = "You can't add yourself.", ["de"] = "Du kannst dich nicht selbst hinzufügen." },
        ["friends_err_name_first"] = new() { ["ar"] = "اختر اسم مستخدم أولاً من الإعدادات.", ["en"] = "Choose a username in Settings first.", ["de"] = "Wähle zuerst in den Einstellungen einen Benutzernamen." },
        ["friends_err_unknown"] = new() { ["ar"] = "لم نعثر على مستخدم بهذا الاسم.", ["en"] = "Nobody has that username.", ["de"] = "Diesen Benutzernamen gibt es nicht." },
        ["friends_err_already"] = new() { ["ar"] = "أنتما صديقان بالفعل.", ["en"] = "You're already friends.", ["de"] = "Ihr seid schon befreundet." },
        ["friends_err_sent"] = new() { ["ar"] = "تم إرسال طلب صداقة من قبل.", ["en"] = "You already sent a request.", ["de"] = "Die Anfrage ist schon gesendet." },
        ["friends_err_gone"] = new() { ["ar"] = "لم يعد طلب الصداقة متاحاً.", ["en"] = "This request is no longer there.", ["de"] = "Diese Anfrage gibt es nicht mehr." },
        ["friends_err_accept"] = new() { ["ar"] = "تعذر قبول طلب الصداقة. حاول مرة أخرى.", ["en"] = "Couldn't accept the request. Try again.", ["de"] = "Die Anfrage konnte nicht angenommen werden. Versuch es noch einmal." },
        ["nut_always_on"] = new() { ["ar"] = "مفعّلة دائمًا", ["en"] = "Always on", ["de"] = "Immer an" },
        ["nut_daily_targets"] = new() { ["ar"] = "الأهداف اليومية", ["en"] = "Daily targets", ["de"] = "Tagesziele" },
        // {0} = age, {1} = height in cm, {2} = weight in kg
        ["nut_kg"] = new() { ["ar"] = "كغ", ["en"] = "kg", ["de"] = "kg" },
        ["nut_cm"] = new() { ["ar"] = "سم", ["en"] = "cm", ["de"] = "cm" },
        ["nut_account"] = new() { ["ar"] = "الحساب", ["en"] = "Account", ["de"] = "Konto" },
        // {0} = email
        ["nut_sign_out"] = new() { ["ar"] = "تسجيل الخروج", ["en"] = "Sign out", ["de"] = "Abmelden" },
        ["nut_sign_in"] = new() { ["ar"] = "تسجيل الدخول", ["en"] = "Sign in", ["de"] = "Anmelden" },
        ["nut_privacy"] = new() { ["ar"] = "تبقى بياناتك الصحية في حسابك.", ["en"] = "Health data stays in your account.", ["de"] = "Gesundheitsdaten bleiben in deinem Konto." },
        ["nut_friends"] = new() { ["ar"] = "الأصدقاء", ["en"] = "Friends", ["de"] = "Freunde" },
        // {0} = number of friend requests
        ["nut_sign_title"] = new() { ["ar"] = "البيانات الصحية تحتاج إلى حساب", ["en"] = "Health data needs an account", ["de"] = "Gesundheitsdaten brauchen ein Konto" },
        ["nut_sign_body"] = new() { ["ar"] = "أنشئ حساباً مجانياً لحفظ وزنك وخصرك. تبقى قياساتك خاصة وتتبعك على كل أجهزتك.", ["en"] = "Create a free account to save your weight and waist. Your measurements stay private and follow you to every device.", ["de"] = "Erstelle ein kostenloses Konto, um Gewicht und Taille zu speichern. Deine Messwerte bleiben privat und sind auf jedem Gerät verfügbar." },
        ["nut_sign_point_1"] = new() { ["ar"] = "خاصة بك فقط", ["en"] = "Private to you", ["de"] = "Nur für dich sichtbar" },
        ["nut_sign_point_2"] = new() { ["ar"] = "متزامنة بين أجهزتك", ["en"] = "Synced across your devices", ["de"] = "Auf allen Geräten synchron" },
        ["nut_sign_point_3"] = new() { ["ar"] = "يبقى تخطيط الوجبات مجانياً بدون حساب", ["en"] = "Meal planning stays free without an account", ["de"] = "Planen bleibt auch ohne Konto kostenlos" },
        ["nut_not_now"] = new() { ["ar"] = "ليس الآن", ["en"] = "Not now", ["de"] = "Jetzt nicht" },
        ["nut_assistant"] = new() { ["ar"] = "المساعد", ["en"] = "Assistant", ["de"] = "Assistent" },
        ["nut_shopping"] = new() { ["ar"] = "المشتريات", ["en"] = "Shopping", ["de"] = "Einkauf" },
        ["nut_retry"] = new() { ["ar"] = "إعادة المحاولة", ["en"] = "Try again", ["de"] = "Erneut versuchen" },
        ["nut_load_error"] = new() { ["ar"] = "تعذّر تحميل خطتك.", ["en"] = "Couldn't load your plan.", ["de"] = "Dein Plan konnte nicht geladen werden." },
        ["nut_servings_less"] = new() { ["ar"] = "حصص أقل", ["en"] = "Fewer servings", ["de"] = "Weniger Portionen" },
        ["nut_servings_more"] = new() { ["ar"] = "حصص أكثر", ["en"] = "More servings", ["de"] = "Mehr Portionen" },
        // {0} = slot name, {1} = meal name
        ["nut_slot_entry"] = new() { ["ar"] = "{0}: {1}", ["en"] = "{0}: {1}", ["de"] = "{0}: {1}" },
        ["nut_profile_saved"] = new() { ["ar"] = "تم حفظ الملف والأهداف", ["en"] = "Profile and targets saved", ["de"] = "Profil und Ziele gespeichert" },
        ["nut_profile_guest"] = new() { ["ar"] = "تعمل الأهداف بالقيم الافتراضية حتى تسجّل الدخول وتحفظ ملفك.", ["en"] = "Targets use these values until you sign in and save your profile.", ["de"] = "Bis du dich anmeldest und dein Profil speicherst, gelten diese Werte." },
        ["nut_years"] = new() { ["ar"] = "سنة", ["en"] = "years", ["de"] = "Jahre" },
        // {0} = grams of protein in this meal
        ["nut_gauge_value"] = new() { ["ar"] = "{0} غ بروتين. الهدف 30–40 غ لكل وجبة", ["en"] = "{0} g protein. Aim for 30–40 g per meal", ["de"] = "{0} g Eiweiß. Ziel: 30–40 g pro Mahlzeit" },

        // Quick-add recent items and the Week header date (3.0)
        ["nut_quick_nuts"] = new() { ["ar"] = "زبيب ومكسرات", ["en"] = "Raisins and nuts", ["de"] = "Rosinen und Nüsse" },
        ["nut_quick_bar"] = new() { ["ar"] = "لوح بروتين", ["en"] = "Protein bar", ["de"] = "Proteinriegel" },
        ["nut_quick_apple"] = new() { ["ar"] = "تفاحة", ["en"] = "Apple", ["de"] = "Apfel" },
        ["nut_quick_yogurt"] = new() { ["ar"] = "زبادي يوناني", ["en"] = "Greek yogurt", ["de"] = "Griechischer Joghurt" },
        // {0} = day of the month, {1} = month name
        ["nut_day_month"] = new() { ["ar"] = "{0} {1}", ["en"] = "{0} {1}", ["de"] = "{0}. {1}" },

        // Meal details: every slot of the chosen day is filled
        ["nut_nothing_open"] = new() { ["ar"] = "كل الخانات ممتلئة، لا يوجد ما يُخطَّط.", ["en"] = "Every slot is already filled, so there is nothing to plan.", ["de"] = "Alle Slots sind schon belegt, es gibt nichts zu planen." },

        // Progress: weight, waist, weekly check and weekly summary (3.0)
        ["nut_progress"] = new() { ["ar"] = "التقدم", ["en"] = "Progress", ["de"] = "Fortschritt" },
        ["nut_weight_tab"] = new() { ["ar"] = "الوزن", ["en"] = "Weight", ["de"] = "Gewicht" },
        ["nut_summary_tab"] = new() { ["ar"] = "ملخص الأسبوع", ["en"] = "Weekly summary", ["de"] = "Wochenübersicht" },
        ["nut_log_today"] = new() { ["ar"] = "سجّل اليوم", ["en"] = "Log today", ["de"] = "Heute eintragen" },
        ["nut_waist"] = new() { ["ar"] = "الخصر", ["en"] = "Waist", ["de"] = "Taille" },
        ["nut_avg7"] = new() { ["ar"] = "متوسط 7 أيام", ["en"] = "7-day average", ["de"] = "7-Tage-Schnitt" },
        ["nut_raw"] = new() { ["ar"] = "القياسات اليومية", ["en"] = "Daily entries", ["de"] = "Tageswerte" },
        ["nut_plan_line"] = new() { ["ar"] = "المخطط", ["en"] = "Plan", ["de"] = "Plan" },
        ["nut_range_2"] = new() { ["ar"] = "أسبوعان", ["en"] = "2 weeks", ["de"] = "2 Wochen" },
        ["nut_range_4"] = new() { ["ar"] = "4 أسابيع", ["en"] = "4 weeks", ["de"] = "4 Wochen" },
        ["nut_check_on_title"] = new() { ["ar"] = "على المسار الصحيح", ["en"] = "On track", ["de"] = "Im Plan" },
        // {0} = kg lost by the 7-day average this week
        ["nut_check_on_body"] = new() { ["ar"] = "انخفض متوسط 7 أيام بمقدار {0} كغ هذا الأسبوع. المخطط 0.2 إلى 0.5 كغ.", ["en"] = "Your 7-day average fell {0} kg this week. The plan is 0.2 to 0.5 kg.", ["de"] = "Dein 7-Tage-Schnitt ist diese Woche um {0} kg gesunken. Geplant sind 0,2 bis 0,5 kg." },
        ["nut_check_slow_title"] = new() { ["ar"] = "أبطأ من المخطط", ["en"] = "Slower than planned", ["de"] = "Langsamer als geplant" },
        // {0} = kg lost this week
        ["nut_check_slow_body"] = new() { ["ar"] = "النزول {0} كغ فقط مقابل 0.2 إلى 0.5 كغ المخطط. قلّل 150 سعرة أو زد الخطوات.", ["en"] = "Down {0} kg against a plan of 0.2 to 0.5 kg. Reduce by 150 kcal or add steps.", ["de"] = "{0} kg weniger, geplant sind 0,2 bis 0,5 kg. Reduziere um 150 kcal oder geh mehr." },
        ["nut_check_fast_title"] = new() { ["ar"] = "أسرع من المخطط", ["en"] = "Faster than planned", ["de"] = "Schneller als geplant" },
        // {0} = kg lost this week
        ["nut_check_fast_body"] = new() { ["ar"] = "النزول {0} كغ مقابل 0.2 إلى 0.5 كغ المخطط. أضف 150 سعرة.", ["en"] = "Down {0} kg against a plan of 0.2 to 0.5 kg. Add 150 kcal.", ["de"] = "{0} kg weniger, geplant sind 0,2 bis 0,5 kg. Füge 150 kcal hinzu." },
        ["nut_reduce_150"] = new() { ["ar"] = "قلّل 150 سعرة", ["en"] = "Reduce by 150 kcal", ["de"] = "150 kcal reduzieren" },
        ["nut_add_150"] = new() { ["ar"] = "أضف 150 سعرة", ["en"] = "Add 150 kcal", ["de"] = "150 kcal hinzufügen" },
        // {0} = new daily kcal target
        ["nut_adjust_done"] = new() { ["ar"] = "الهدف اليومي الآن {0} سعرة", ["en"] = "Daily target is now {0} kcal", ["de"] = "Tagesziel jetzt {0} kcal" },
        ["nut_not_enough_title"] = new() { ["ar"] = "لا توجد بيانات كافية بعد", ["en"] = "Not enough data yet", ["de"] = "Noch zu wenig Daten" },
        // {0} = entries so far, {1} = entries still needed
        ["nut_not_enough_body"] = new() { ["ar"] = "{0} من 7 قياسات. سجّل {1} أيام أخرى لعرض اتجاه 7 أيام.", ["en"] = "{0} of 7 entries. Log {1} more days to see your 7-day trend.", ["de"] = "{0} von 7 Einträgen. Trage noch {1} Tage ein, dann siehst du deinen 7-Tage-Trend." },
        ["nut_check_starts"] = new() { ["ar"] = "يبدأ الفحص الأسبوعي بعد 14 يوماً من القياسات.", ["en"] = "The weekly check starts after 14 days of entries.", ["de"] = "Der Wochencheck startet nach 14 Tagen mit Einträgen." },
        ["nut_empty_title"] = new() { ["ar"] = "لا توجد قياسات بعد", ["en"] = "No measurements yet", ["de"] = "Noch keine Messwerte" },
        ["nut_empty_body"] = new() { ["ar"] = "زِن نفسك كل صباح في الوقت نفسه. الاتجاه يحتاج إلى أسبوع تقريباً.", ["en"] = "Weigh yourself at the same time each morning. A trend needs about a week.", ["de"] = "Wiege dich jeden Morgen zur selben Zeit. Für einen Trend brauchst du etwa eine Woche." },
        ["nut_first_entry"] = new() { ["ar"] = "سجّل أول وزن", ["en"] = "Log your first weight", ["de"] = "Erstes Gewicht eintragen" },
        ["nut_log_title"] = new() { ["ar"] = "تسجيل القياسات", ["en"] = "Log measurements", ["de"] = "Messwerte eintragen" },
        // {0} = last weight in kg
        ["nut_last"] = new() { ["ar"] = "الأخير: {0} كغ", ["en"] = "Last: {0} kg", ["de"] = "Zuletzt: {0} kg" },
        ["nut_avg_kcal"] = new() { ["ar"] = "متوسط السعرات", ["en"] = "Average calories", ["de"] = "Ø Kalorien" },
        ["nut_avg_protein"] = new() { ["ar"] = "متوسط البروتين", ["en"] = "Average protein", ["de"] = "Ø Eiweiß" },
        ["nut_days_on"] = new() { ["ar"] = "أيام ضمن 10% من الهدف", ["en"] = "Days within 10% of target", ["de"] = "Tage innerhalb von 10 % des Ziels" },
        ["nut_weight_trend"] = new() { ["ar"] = "اتجاه الوزن", ["en"] = "Weight trend", ["de"] = "Gewichtstrend" },
        // {0} = target value
        ["nut_target"] = new() { ["ar"] = "الهدف {0}", ["en"] = "Target {0}", ["de"] = "Ziel {0}" },
        ["nut_last_week"] = new() { ["ar"] = "الأسبوع الماضي", ["en"] = "Last week", ["de"] = "Letzte Woche" },
        ["nut_this_week"] = new() { ["ar"] = "هذا الأسبوع حتى الآن", ["en"] = "This week so far", ["de"] = "Diese Woche bisher" },
        ["nut_on_target"] = new() { ["ar"] = "ضمن الهدف", ["en"] = "On target", ["de"] = "Im Ziel" },
        ["nut_under"] = new() { ["ar"] = "تحت", ["en"] = "Under", ["de"] = "Darunter" },
        ["nut_change_week"] = new() { ["ar"] = "متوسط 7 أيام، التغيّر خلال الأسبوع", ["en"] = "7-day average, change over the week", ["de"] = "7-Tage-Schnitt, Änderung in der Woche" },
        ["nut_trend_title"] = new() { ["ar"] = "التغيّر هذا الأسبوع", ["en"] = "Change this week", ["de"] = "Änderung diese Woche" },
        // {0} = signed change in kg, e.g. "−0.3"
        ["nut_trend_body"] = new() { ["ar"] = "تغيّر متوسط 7 أيام بمقدار {0} كغ هذا الأسبوع.", ["en"] = "Your 7-day average changed by {0} kg this week.", ["de"] = "Dein 7-Tage-Schnitt hat sich diese Woche um {0} kg verändert." },
        // {0} = what is changed ("Weight", "Waist")
        ["nut_decrease"] = new() { ["ar"] = "إنقاص {0}", ["en"] = "Decrease {0}", ["de"] = "{0} verringern" },
        ["nut_increase"] = new() { ["ar"] = "زيادة {0}", ["en"] = "Increase {0}", ["de"] = "{0} erhöhen" },
        // {0} = number of logged days, {1} = days in the period
        ["nut_days_on_count"] = new() { ["ar"] = "{0} / {1}", ["en"] = "{0} / {1}", ["de"] = "{0} / {1}" },
        ["nut_no_data"] = new() { ["ar"] = "لم يُسجَّل", ["en"] = "Not logged", ["de"] = "Nicht erfasst" },
        // {0} = previous average, {1} = current average (kg)
        ["nut_trend_from_to"] = new() { ["ar"] = "{0} ← {1} كغ", ["en"] = "{0} → {1} kg", ["de"] = "{0} → {1} kg" },

        // Suggestions, Meals filters and the protein plan (3.0)
        ["nut_suggest"] = new() { ["ar"] = "اقتراحات", ["en"] = "Suggestions", ["de"] = "Vorschläge" },
        // {0} = slot name
        // {0} = grams of protein, {1} = kcal still open
        ["nut_reason"] = new() { ["ar"] = "{0} غ بروتين، تناسب ما تبقى لك: {1} سعرة", ["en"] = "{0} g protein, fits your remaining {1} kcal", ["de"] = "{0} g Eiweiß, passt zu deinen restlichen {1} kcal" },
        ["nut_browse"] = new() { ["ar"] = "تصفح كل الوجبات", ["en"] = "Browse all meals", ["de"] = "Alle Gerichte ansehen" },
        ["nut_no_fit"] = new() { ["ar"] = "لا شيء يناسب السعرات المتبقية. جرّب إضافة سريعة.", ["en"] = "Nothing fits the remaining calories. Try a quick add.", ["de"] = "Nichts passt zu den restlichen Kalorien. Versuche Schnell erfassen." },
        ["nut_filter_all"] = new() { ["ar"] = "الكل", ["en"] = "All", ["de"] = "Alle" },
        ["nut_no_results"] = new() { ["ar"] = "لا توجد وجبات تطابق هذه التصفية", ["en"] = "No meals match these filters", ["de"] = "Keine Gerichte passen zu diesen Filtern" },
        ["nut_fits_today"] = new() { ["ar"] = "مناسبة لليوم", ["en"] = "Fits today", ["de"] = "Passt heute" },
        ["nut_plan_protein"] = new() { ["ar"] = "خطّط بروتيني لليوم", ["en"] = "Plan my protein for today", ["de"] = "Mein Eiweiß für heute planen" },
        ["nut_chip_snack"] = new() { ["ar"] = "سناك أقل من 250 سعرة مع بروتين", ["en"] = "Snack under 250 kcal with protein", ["de"] = "Snack unter 250 kcal mit Eiweiß" },
        // {0} = kcal open, {1} = grams of protein open
        ["nut_assistant_intro"] = new() { ["ar"] = "ما زال عندك {0} سعرة و{1} غ بروتين غير مخططة اليوم. هذه خطة مناسبة:", ["en"] = "You still have {0} kcal and {1} g protein open today. This plan fits:", ["de"] = "Heute sind noch {0} kcal und {1} g Eiweiß offen. Dieser Plan passt:" },
        ["nut_assistant_snack"] = new() { ["ar"] = "هذا السناك يناسب يومك:", ["en"] = "This snack fits your day:", ["de"] = "Dieser Snack passt zu deinem Tag:" },
        ["nut_proposal"] = new() { ["ar"] = "اقتراح", ["en"] = "Proposal", ["de"] = "Vorschlag" },
        ["nut_apply"] = new() { ["ar"] = "تطبيق", ["en"] = "Apply", ["de"] = "Übernehmen" },
        // {0} = grams of protein for the day, {1} = kcal for the day
        ["nut_applied"] = new() { ["ar"] = "تم. يومك الآن يصل إلى {0} غ بروتين و{1} سعرة.", ["en"] = "Done. Your day now reaches {0} g protein and {1} kcal.", ["de"] = "Fertig. Dein Tag erreicht jetzt {0} g Eiweiß und {1} kcal." },
        ["nut_proposal_remove"] = new() { ["ar"] = "إزالة", ["en"] = "Remove", ["de"] = "Entfernen" },
        // {0} = number of meals shown
        // {0} = meal name, {1} = kcal, {2} = grams of protein
        ["nut_pick_line"] = new() { ["ar"] = "{1} سعرة · {2} غ", ["en"] = "{1} kcal · {2} g", ["de"] = "{1} kcal · {2} g" },

        // Assistant protein plan total (3.0)
        // {0} = grams of protein the plan adds, {1} = its kcal
        ["nut_plan_total"] = new() { ["ar"] = "+{0} غ بروتين · {1} سعرة", ["en"] = "+{0} g protein · {1} kcal", ["de"] = "+{0} g Eiweiß · {1} kcal" },

        // Shopping by servings (3.0)
        ["nut_planned_meals"] = new() { ["ar"] = "الوجبات المخططة", ["en"] = "Planned meals", ["de"] = "Geplante Gerichte" },
        ["nut_shop_sub"] = new() { ["ar"] = "من اليوم حتى الأحد", ["en"] = "From today to Sunday", ["de"] = "Von heute bis Sonntag" },
        // {0} = how many times one cook is eaten
        ["nut_prep_times"] = new() { ["ar"] = "اطبخ مرة وكُل {0} مرات", ["en"] = "Cook once, eat {0}×", ["de"] = "Einmal kochen, {0}× essen" },
        // {0} = number of planned meals that need this item
        ["nut_used_in"] = new() { ["ar"] = "{0} وجبات", ["en"] = "{0} meals", ["de"] = "{0} Gerichte" },
        ["nut_pc"] = new() { ["ar"] = "حبة", ["en"] = "pc", ["de"] = "Stk." },
        ["nut_ml"] = new() { ["ar"] = "مل", ["en"] = "ml", ["de"] = "ml" },
        ["nut_l"] = new() { ["ar"] = "ل", ["en"] = "l", ["de"] = "l" },
        ["nut_nothing_planned"] = new() { ["ar"] = "لا وجبات مخططة من اليوم حتى الأحد.", ["en"] = "No meals planned from today to Sunday.", ["de"] = "Von heute bis Sonntag ist nichts geplant." },
        // {0} = items added, {1} = items whose amount changed, {2} = items removed

        // Friends: opt-in nutrition sharing (3.0)
        ["nut_share_title"] = new() { ["ar"] = "شارك تغذيتي مع الأصدقاء", ["en"] = "Share my nutrition with friends", ["de"] = "Meine Ernährung mit Freunden teilen" },
        ["nut_share_body"] = new() { ["ar"] = "يرى الأصدقاء الذين تقبلهم سعراتك وبروتينك اليومي. لا يُشارك الوزن أبداً. مغلق افتراضياً.", ["en"] = "Friends you accept can see your daily calories and protein. Weight is never shared. Off by default.", ["de"] = "Angenommene Freunde sehen deine täglichen Kalorien und dein Eiweiß. Das Gewicht wird nie geteilt. Standardmäßig aus." },
        ["nut_not_shared"] = new() { ["ar"] = "غير مشارَك", ["en"] = "Not shared", ["de"] = "Nicht geteilt" },
        ["nut_friend_week"] = new() { ["ar"] = "قيم الأسبوع", ["en"] = "Their week", ["de"] = "Werte der Woche" },
        ["nut_shared_on"] = new() { ["ar"] = "المشاركة مفعّلة", ["en"] = "Sharing on", ["de"] = "Teilen ist an" },

        // Gemini fills ingredients and nutrition for new meals (3.0.3)
        ["nut_filling_details"] = new() { ["ar"] = "جارٍ إضافة المكوّنات والقيم الغذائية…", ["en"] = "Adding ingredients and nutrition…", ["de"] = "Zutaten und Nährwerte werden ergänzt …" },
        ["nut_details_hint"] = new() { ["ar"] = "يضيف Gemini المكوّنات والقيم الغذائية تلقائياً، ويمكنك تعديلها لاحقاً.", ["en"] = "Gemini adds the ingredients and nutrition automatically; you can edit them later.", ["de"] = "Gemini ergänzt Zutaten und Nährwerte automatisch; du kannst sie später ändern." },
        ["nut_details_failed"] = new() { ["ar"] = "أُضيفت الوجبة، لكن تعذّر ملء المكوّنات والقيم الغذائية.", ["en"] = "Meal added, but its ingredients and nutrition couldn't be filled in.", ["de"] = "Gericht hinzugefügt, aber Zutaten und Nährwerte konnten nicht ergänzt werden." },
        // {0} = meal names
    };
}
