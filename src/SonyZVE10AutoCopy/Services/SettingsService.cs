using System.IO;
using System.Text.Json;
using SonyZVE10AutoCopy.Models;

namespace SonyZVE10AutoCopy.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsDirectory { get; }
    public string SettingsFilePath { get; }

    public SettingsService()
    {
        SettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SonyZVE10AutoCopy");
        SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Language = NormalizeLanguage(loaded.Language);
                    if (string.IsNullOrWhiteSpace(loaded.TargetFolder))
                    {
                        loaded.TargetFolder = AppSettings.GetDefaultTargetFolder();
                    }

                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is malformed or inaccessible.
        }

        var defaults = new AppSettings();
        Save(defaults);
        return defaults;
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            settings.Language = NormalizeLanguage(settings.Language);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Ignore write errors to avoid disrupting UI flow.
        }
    }

    private static string NormalizeLanguage(string? lang)
    {
        return string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "sr";
    }
}
