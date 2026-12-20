using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace SonyZVE10AutoCopy.Localization;

public sealed class LocalizationService : INotifyPropertyChanged
{
    private readonly Dictionary<string, Dictionary<string, string>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);
    private string _currentLanguage = "sr";

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public string CurrentLanguage => _currentLanguage;
    public bool IsSerbian => string.Equals(_currentLanguage, "sr", StringComparison.OrdinalIgnoreCase);
    public bool IsEnglish => string.Equals(_currentLanguage, "en", StringComparison.OrdinalIgnoreCase);

    public LocalizationService(string initialLanguage = "sr")
    {
        LoadEmbeddedDictionary("sr", "SonyZVE10AutoCopy.Localization.Strings.sr.json");
        LoadEmbeddedDictionary("en", "SonyZVE10AutoCopy.Localization.Strings.en.json");
        SetLanguage(initialLanguage, notify: false);
    }

    public string this[string key]
    {
        get
        {
            if (_dictionaries.TryGetValue(_currentLanguage, out var dict) && dict.TryGetValue(key, out var value))
            {
                return value;
            }

            if (_dictionaries.TryGetValue("en", out var fallback) && fallback.TryGetValue(key, out var fbValue))
            {
                return fbValue;
            }

            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        var template = this[key];
        return args.Length == 0 ? template : string.Format(template, args);
    }

    public void SetLanguage(string language, bool notify = true)
    {
        var normalized = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "sr";
        if (notify && string.Equals(_currentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _currentLanguage = normalized;

        if (notify)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSerbian)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void LoadEmbeddedDictionary(string lang, string resourceName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            _dictionaries[lang] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _dictionaries[lang] = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
    }
}
