using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace DimoxLauncher.Localization;

public sealed record LanguageDefinition(string Code, string NativeName, string EnglishName);

/// <summary>
/// Central localisation service. Strings live in embedded JSON dictionaries so the
/// launcher can switch language at runtime without rebuilding the visual tree.
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public const string English = "en-US";
    public const string Russian = "ru-RU";
    public const string Chinese = "zh-CN";
    public const string DefaultLanguage = English;

    private static readonly IReadOnlyList<LanguageDefinition> Languages = new[]
    {
        new LanguageDefinition(English, "English", "English"),
        new LanguageDefinition(Russian, "Русский", "Russian"),
        new LanguageDefinition(Chinese, "简体中文", "Simplified Chinese")
    };

    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private Dictionary<string, string> _fallback = new(StringComparer.Ordinal);

    public static LocalizationService Instance { get; } = new();

    private LocalizationService()
    {
    }

    public static IReadOnlyList<LanguageDefinition> SupportedLanguages => Languages;

    public string CurrentLanguage { get; private set; } = DefaultLanguage;

    public CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo(DefaultLanguage);

    /// <summary>Raised after the language changed. View models use this to refresh computed labels.</summary>
    public event EventHandler? LanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Indexer used by the XAML <c>{loc:Tr Key=...}</c> markup extension.</summary>
    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return string.Empty;
        EnsureLoaded();
        if (_strings.TryGetValue(key, out var value)) return value;
        if (_fallback.TryGetValue(key, out var fallback)) return fallback;
        return key;
    }

    public bool Has(string key)
    {
        EnsureLoaded();
        return _strings.ContainsKey(key) || _fallback.ContainsKey(key);
    }

    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        try
        {
            return string.Format(Culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>Selects the correct plural form for the current language and formats it.</summary>
    public string Plural(string key, long count, params object?[] extraArgs)
    {
        var suffix = Culture.TwoLetterISOLanguageName switch
        {
            "ru" => RussianPlural(count),
            "zh" => "Other",
            _ => count == 1 ? "One" : "Other"
        };

        var candidate = $"{key}.{suffix}";
        if (!Has(candidate)) candidate = $"{key}.Other";
        if (!Has(candidate)) candidate = key;

        var args = new object?[extraArgs.Length + 1];
        args[0] = count;
        Array.Copy(extraArgs, 0, args, 1, extraArgs.Length);
        return Format(candidate, args);
    }

    /// <summary>Initializes the service from a saved preference (empty means "follow the OS").</summary>
    public void Initialize(string? preference)
    {
        SetLanguage(string.IsNullOrWhiteSpace(preference) ? DetectSystemLanguage() : NormalizeLanguage(preference));
    }

    /// <summary>Changes language immediately and updates every live binding.</summary>
    public void SetLanguage(string? language)
    {
        var code = NormalizeLanguage(language) ?? DetectSystemLanguage();
        var culture = CultureInfo.GetCultureInfo(code);
        var changed = !string.Equals(CurrentLanguage, code, StringComparison.OrdinalIgnoreCase);

        lock (_gate)
        {
            CurrentLanguage = code;
            Culture = culture;
            _strings = LoadDictionary(code);
            _fallback = code.Equals(DefaultLanguage, StringComparison.OrdinalIgnoreCase)
                ? _strings
                : LoadDictionary(DefaultLanguage);
        }

        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        if (CultureInfo.CurrentCulture.Name != culture.Name)
            CultureInfo.CurrentCulture = culture;
        if (CultureInfo.CurrentUICulture.Name != culture.Name)
            CultureInfo.CurrentUICulture = culture;

        if (changed)
        {
            // Both the indexer property and a null property name are raised: the first drives
            // Avalonia's binding system, the second refreshes any computed localised property.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public static string? NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        var value = language.Trim().Replace('_', '-');
        if (value.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) return Russian;
        if (value.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return Chinese;
        if (value.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return English;
        return null;
    }

    public static string DetectSystemLanguage()
    {
        foreach (var culture in new[] { CultureInfo.InstalledUICulture, CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture })
        {
            var normalized = NormalizeLanguage(culture.Name);
            if (normalized is not null) return normalized;
        }

        return DefaultLanguage;
    }

    public LanguageDefinition GetLanguage(string? code)
    {
        var normalized = NormalizeLanguage(code) ?? CurrentLanguage;
        return Languages.FirstOrDefault(language => language.Code.Equals(normalized, StringComparison.OrdinalIgnoreCase))
               ?? Languages[0];
    }

    public string LocalizeMonthYear(DateTime? releasedUtc)
    {
        if (releasedUtc is null) return string.Empty;
        var local = releasedUtc.Value.ToLocalTime();
        return Culture.TwoLetterISOLanguageName == "zh"
            ? local.ToString("yyyy'年'M'月'", Culture)
            : local.ToString("MMM yyyy", Culture);
    }

    private static string RussianPlural(long count)
    {
        var mod100 = Math.Abs(count) % 100;
        var mod10 = mod100 % 10;
        if (mod100 is >= 11 and <= 14) return "Many";
        return mod10 switch
        {
            1 => "One",
            2 or 3 or 4 => "Few",
            _ => "Many"
        };
    }

    private void EnsureLoaded()
    {
        if (_strings.Count > 0) return;
        lock (_gate)
        {
            if (_strings.Count > 0) return;
            CurrentLanguage = DefaultLanguage;
            _strings = LoadDictionary(DefaultLanguage);
            _fallback = _strings;
        }
    }

    private Dictionary<string, string> LoadDictionary(string code)
    {
        if (_cache.TryGetValue(code, out var cached)) return cached;

        var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var assembly = typeof(LocalizationService).Assembly;
            var resourceName = $"DimoxLauncher.Resources.Localization.Strings.{code}.json";
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (loaded is not null)
                {
                    foreach (var (key, value) in loaded)
                    {
                        if (!key.StartsWith('_') && value is not null)
                            dictionary[key] = value;
                    }
                }
            }
        }
        catch
        {
            // A missing or malformed dictionary falls back to the key name.
        }

        if (dictionary.Count == 0 && !code.Equals(DefaultLanguage, StringComparison.OrdinalIgnoreCase))
            dictionary = LoadDictionary(DefaultLanguage);

        _cache[code] = dictionary;
        return dictionary;
    }
}

/// <summary>Short helpers for services and view models.</summary>
public static class Loc
{
    public static LocalizationService Service => LocalizationService.Instance;
    public static CultureInfo Culture => Service.Culture;
    public static string CurrentLanguage => Service.CurrentLanguage;

    public static string T(string key) => Service.Get(key);
    public static string F(string key, params object?[] args) => Service.Format(key, args);
    public static string P(string key, long count, params object?[] args) => Service.Plural(key, count, args);
    public static string MonthYear(DateTime? value) => Service.LocalizeMonthYear(value);
    public static event EventHandler? LanguageChanged
    {
        add => Service.LanguageChanged += value;
        remove => Service.LanguageChanged -= value;
    }
}
