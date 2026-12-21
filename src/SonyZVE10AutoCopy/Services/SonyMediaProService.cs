using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SonyZVE10AutoCopy.Services;

/// <summary>
/// Safely prunes deleted XAVC clip &lt;Material&gt; entries from PRIVATE\M4ROOT\MEDIAPRO.XML
/// while preserving Sony's fixed file size padding (trailing spaces + LF) and creating a backup first.
/// Never touches binary AVF_INFO database files.
/// </summary>
public sealed class SonyMediaProService
{
    private readonly string _backupDirectory;

    public SonyMediaProService(string? backupDirectory = null)
    {
        _backupDirectory = backupDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SonyZVE10AutoCopy",
            "backups",
            "mediapro");
    }

    public bool RemoveDeletedClips(string driveRoot, IEnumerable<string> deletedClipFileNames, DateTimeOffset? now = null)
    {
        var names = deletedClipFileNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
        {
            return false;
        }

        var mediaProPath = Path.Combine(driveRoot, "PRIVATE", "M4ROOT", "MEDIAPRO.XML");
        if (!File.Exists(mediaProPath))
        {
            return false;
        }

        try
        {
            var originalBytes = File.ReadAllBytes(mediaProPath);
            if (originalBytes.Length == 0)
            {
                return false;
            }

            bool hasBom = originalBytes.Length >= 3 &&
                          originalBytes[0] == 0xEF &&
                          originalBytes[1] == 0xBB &&
                          originalBytes[2] == 0xBF;

            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            var fullText = utf8NoBom.GetString(originalBytes, hasBom ? 3 : 0, originalBytes.Length - (hasBom ? 3 : 0));

            const string endTag = "</MediaProfile>";
            int endIdx = fullText.IndexOf(endTag, StringComparison.Ordinal);
            if (endIdx < 0)
            {
                return false;
            }

            string xmlBody = fullText[..(endIdx + endTag.Length)];
            string trailingPadding = fullText[(endIdx + endTag.Length)..];
            bool wasSpacePadded = trailingPadding.Length > 1 &&
                                  trailingPadding.All(c => c == ' ' || c == '\r' || c == '\n');

            string updated = xmlBody;
            int removedCount = 0;

            foreach (var clipName in names)
            {
                var pattern = @"[ \t]*<Material\s+[^>]*?uri=""\./CLIP/" + Regex.Escape(clipName) + @"""[^>]*?(?:/>|>.*?</Material>)[ \t]*\r?\n?";
                var next = Regex.Replace(updated, pattern, string.Empty, RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!ReferenceEquals(next, updated) && !string.Equals(next, updated, StringComparison.Ordinal))
                {
                    removedCount++;
                    updated = next;
                }
            }

            if (removedCount == 0 || !updated.Contains(endTag, StringComparison.Ordinal))
            {
                return false;
            }

            // If all <Material> items were removed, collapse empty <Contents>...</Contents> just like the camera.
            updated = Regex.Replace(
                updated,
                @"[ \t]*<Contents>\s*</Contents>[ \t]*\r?\n?",
                string.Empty,
                RegexOptions.Singleline);

            // Refresh createdAt timestamp preserving the camera's timezone offset when present.
            var moment = now ?? DateTimeOffset.Now;
            var tzMatch = Regex.Match(updated, @"createdAt=""[^""]*([+-])(\d\d):(\d\d)""");
            if (tzMatch.Success)
            {
                int sign = tzMatch.Groups[1].Value == "+" ? 1 : -1;
                int hours = int.Parse(tzMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                int mins = int.Parse(tzMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                moment = moment.ToOffset(TimeSpan.FromMinutes(sign * (hours * 60 + mins)));
            }

            var stamp = moment.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
            updated = Regex.Replace(updated, @"createdAt=""[^""]*""", $"createdAt=\"{stamp}\"", RegexOptions.None, TimeSpan.FromSeconds(1));

            // Create local backup before modifying card file.
            SaveBackup(originalBytes, moment);

            var bodyBytes = utf8NoBom.GetBytes(updated);
            int bomLen = hasBom ? 3 : 0;

            if (wasSpacePadded && bomLen + bodyBytes.Length + 1 <= originalBytes.Length)
            {
                // Preserve exact fixed file size with trailing spaces + LF, writing in-place like Sony cameras.
                var output = new byte[originalBytes.Length];
                if (hasBom)
                {
                    output[0] = 0xEF;
                    output[1] = 0xBB;
                    output[2] = 0xBF;
                }

                Buffer.BlockCopy(bodyBytes, 0, output, bomLen, bodyBytes.Length);
                int padStart = bomLen + bodyBytes.Length;
                for (int i = padStart; i < output.Length - 1; i++)
                {
                    output[i] = (byte)' ';
                }

                output[^1] = (byte)'\n';

                using var fs = new FileStream(mediaProPath, FileMode.Open, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
                fs.Write(output, 0, output.Length);
                fs.Flush(flushToDisk: true);
                return true;
            }
            else
            {
                // Non-padded variant: atomic temp + replace.
                var outBytes = hasBom
                    ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bodyBytes).ToArray()
                    : bodyBytes;

                var tmpPath = mediaProPath + ".tmp";
                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    fs.Write(outBytes, 0, outBytes.Length);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tmpPath, mediaProPath, overwrite: true);
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    private void SaveBackup(byte[] originalBytes, DateTimeOffset moment)
    {
        try
        {
            Directory.CreateDirectory(_backupDirectory);
            var fileName = $"MEDIAPRO_{moment:yyyy-MM-dd_HH-mm-ss}.XML";
            File.WriteAllBytes(Path.Combine(_backupDirectory, fileName), originalBytes);
        }
        catch
        {
            // Backup failure must not crash copy/delete flow.
        }
    }
}
