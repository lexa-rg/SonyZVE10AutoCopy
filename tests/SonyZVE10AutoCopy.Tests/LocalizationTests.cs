using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace SonyZVE10AutoCopy.Tests;

public sealed class LocalizationTests
{
    private static readonly Regex PlaceholderRegex = new(@"\{(\d+)(?::[^}]+)?\}", RegexOptions.Compiled);

    [Fact]
    public void SerbianAndEnglishStrings_HaveMatchingKeysAndPlaceholders()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var srPath = Path.Combine(repoRoot, "src", "SonyZVE10AutoCopy", "Localization", "Strings.sr.json");
        var enPath = Path.Combine(repoRoot, "src", "SonyZVE10AutoCopy", "Localization", "Strings.en.json");

        var sr = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(srPath))!;
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(enPath))!;

        var missingInEn = sr.Keys.Except(en.Keys).ToList();
        var missingInSr = en.Keys.Except(sr.Keys).ToList();
        Assert.Empty(missingInEn);
        Assert.Empty(missingInSr);

        foreach (var key in sr.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(sr[key]), $"SR value empty for {key}");
            Assert.False(string.IsNullOrWhiteSpace(en[key]), $"EN value empty for {key}");

            var srPlaceholders = PlaceholderRegex.Matches(sr[key]).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            var enPlaceholders = PlaceholderRegex.Matches(en[key]).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToList();
            Assert.Equal(srPlaceholders, enPlaceholders);
        }
    }
}
