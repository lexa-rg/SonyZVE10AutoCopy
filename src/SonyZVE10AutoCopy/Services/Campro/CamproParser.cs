using System.IO;
using System.Text;
using System.Text.Json;

namespace SonyZVE10AutoCopy.Services.Campro;

/// <summary>
/// Declarative offset definition loaded from JSON for Phase 2 decoding of Sony ZV-E10 Mark 1 CAMPRO01..04.DAT files.
/// </summary>
public sealed class CamproFieldDefinition
{
    public string Name { get; set; } = string.Empty;
    public int Offset { get; set; }
    public int Length { get; set; } = 1;
    public string DataType { get; set; } = "uint8"; // uint8, uint16le, uint16be, ascii, hex
    public string? Description { get; set; }
    public Dictionary<string, string>? ValueMap { get; set; }
}

public sealed class CamproOffsetMap
{
    public int SchemaVersion { get; set; } = 1;
    public string CameraModel { get; set; } = "Sony ZV-E10 Mark 1";
    public List<CamproFieldDefinition> Fields { get; set; } = [];
}

public sealed record CamproDecodedField(
    string Name,
    int Offset,
    string RawHex,
    string DecodedValue,
    string? Description);

public sealed record CamproFileInspection(
    string FileName,
    long Size,
    string Sha256,
    string HeaderHexPreview,
    IReadOnlyList<CamproDecodedField> DecodedFields);

public sealed record CamproByteDiffEntry(
    int Offset,
    byte? ValueA,
    byte? ValueB,
    string? KnownFieldName,
    string? Description)
{
    public string OffsetHex => $"0x{Offset:X4}";
    public string ValueAHex => ValueA.HasValue ? $"{ValueA.Value:X2}" : "--";
    public string ValueBHex => ValueB.HasValue ? $"{ValueB.Value:X2}" : "--";
}

public sealed record CamproDiffReport(
    string Slot,
    string FileName,
    int SizeA,
    int SizeB,
    string Sha256A,
    string Sha256B,
    bool IsIdentical,
    IReadOnlyList<CamproByteDiffEntry> Differences);

public interface ICamproParser
{
    CamproOffsetMap OffsetMap { get; }
    CamproFileInspection InspectFile(string filePath);
    CamproDiffReport CompareFiles(string slot, string filePathA, string filePathB);
    string FormatHexDump(byte[] data, int maxBytes = 256);
}

/// <summary>
/// Phase 2 extensible architecture for reading, inspecting, and byte-diffing Sony CAMPRO01.DAT..CAMPRO04.DAT files.
/// Supports loading custom offset definitions from %APPDATA%\SonyZVE10AutoCopy\campro-offsets.json.
/// </summary>
public sealed class CamproParser : ICamproParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public CamproOffsetMap OffsetMap { get; }

    public CamproParser(string? offsetMapJsonPath = null)
    {
        var path = offsetMapJsonPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SonyZVE10AutoCopy",
            "campro-offsets.json");

        OffsetMap = LoadOffsetMap(path);
    }

    public CamproParser(CamproOffsetMap offsetMap)
    {
        OffsetMap = offsetMap ?? new CamproOffsetMap();
    }

    public CamproFileInspection InspectFile(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        var hash = FileIntegrityService.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var decoded = DecodeKnownFields(bytes);
        var preview = FormatHexDump(bytes, maxBytes: 256);

        return new CamproFileInspection(
            Path.GetFileName(filePath),
            bytes.Length,
            hash,
            preview,
            decoded);
    }

    public CamproDiffReport CompareFiles(string slot, string filePathA, string filePathB)
    {
        var bytesA = File.ReadAllBytes(filePathA);
        var bytesB = File.ReadAllBytes(filePathB);
        var hashA = FileIntegrityService.ToHexString(System.Security.Cryptography.SHA256.HashData(bytesA));
        var hashB = FileIntegrityService.ToHexString(System.Security.Cryptography.SHA256.HashData(bytesB));

        int maxLen = Math.Max(bytesA.Length, bytesB.Length);
        var diffs = new List<CamproByteDiffEntry>();

        for (int i = 0; i < maxLen; i++)
        {
            byte? a = i < bytesA.Length ? bytesA[i] : null;
            byte? b = i < bytesB.Length ? bytesB[i] : null;
            if (a != b)
            {
                var field = FindFieldForOffset(i);
                diffs.Add(new CamproByteDiffEntry(i, a, b, field?.Name, field?.Description));
            }
        }

        return new CamproDiffReport(
            slot,
            Path.GetFileName(filePathA),
            bytesA.Length,
            bytesB.Length,
            hashA,
            hashB,
            diffs.Count == 0,
            diffs);
    }

    public string FormatHexDump(byte[] data, int maxBytes = 256)
    {
        int count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder();
        for (int offset = 0; offset < count; offset += 16)
        {
            sb.Append($"{offset:X4}: ");
            int lineLen = Math.Min(16, count - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i < lineLen)
                {
                    sb.Append($"{data[offset + i]:X2} ");
                }
                else
                {
                    sb.Append("   ");
                }
            }

            sb.Append(" |");
            for (int i = 0; i < lineLen; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 32 and <= 126 ? (char)b : '.');
            }

            sb.AppendLine("|");
        }

        if (data.Length > maxBytes)
        {
            sb.AppendLine($"... (+{data.Length - maxBytes} bytes)");
        }

        return sb.ToString().TrimEnd();
    }

    private IReadOnlyList<CamproDecodedField> DecodeKnownFields(byte[] data)
    {
        var result = new List<CamproDecodedField>();
        foreach (var field in OffsetMap.Fields)
        {
            if (field.Offset < 0 || field.Length <= 0 || field.Offset + field.Length > data.Length)
            {
                continue;
            }

            var slice = data.AsSpan(field.Offset, field.Length);
            var rawHex = Convert.ToHexString(slice);
            string decoded = field.DataType.ToLowerInvariant() switch
            {
                "uint8" when field.Length >= 1 => slice[0].ToString(),
                "uint16le" when field.Length >= 2 => BitConverter.ToUInt16(slice).ToString(),
                "uint16be" when field.Length >= 2 => ((ushort)((slice[0] << 8) | slice[1])).ToString(),
                "ascii" => Encoding.ASCII.GetString(slice).TrimEnd('\0', ' '),
                _ => rawHex
            };

            if (field.ValueMap is not null)
            {
                if (field.ValueMap.TryGetValue(rawHex, out var mapped) ||
                    field.ValueMap.TryGetValue(decoded, out mapped))
                {
                    decoded = $"{mapped} ({rawHex})";
                }
            }

            result.Add(new CamproDecodedField(field.Name, field.Offset, rawHex, decoded, field.Description));
        }

        return result;
    }

    private CamproFieldDefinition? FindFieldForOffset(int offset)
    {
        return OffsetMap.Fields.FirstOrDefault(f => offset >= f.Offset && offset < f.Offset + f.Length);
    }

    private static CamproOffsetMap LoadOffsetMap(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<CamproOffsetMap>(json, JsonOptions);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
        }
        catch
        {
            // Fall back to empty offset map.
        }

        return new CamproOffsetMap();
    }
}
