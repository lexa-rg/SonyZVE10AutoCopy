using System.Globalization;
using System.IO;
using System.Text;

namespace SonyZVE10AutoCopy.Services;

/// <summary>
/// Lightweight EXIF DateTimeOriginal reader for JPEG and TIFF-based RAW files (e.g. Sony .ARW).
/// Falls back to file LastWriteTime if EXIF metadata is unavailable.
/// </summary>
public static class ExifDateReader
{
    private const int MaxHeaderBytes = 131072; // 128 KB is plenty for JPEG APP1 / ARW IFD headers

    public static DateTime GetPhotoDate(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath);
            if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".arw", StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadExifDate(filePath, out var exifDate))
                {
                    return exifDate;
                }
            }
        }
        catch
        {
            // Ignore malformed headers and fall back to LastWriteTime.
        }

        return File.GetLastWriteTime(filePath);
    }

    private static bool TryReadExifDate(string filePath, out DateTime result)
    {
        result = default;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var toRead = (int)Math.Min(fs.Length, MaxHeaderBytes);
        if (toRead < 16)
        {
            return false;
        }

        var buffer = new byte[toRead];
        var bytesRead = fs.Read(buffer, 0, toRead);
        if (bytesRead < 16)
        {
            return false;
        }

        // Direct TIFF / ARW header ("II" or "MM")
        if ((buffer[0] == 'I' && buffer[1] == 'I') || (buffer[0] == 'M' && buffer[1] == 'M'))
        {
            return TryParseTiff(buffer, 0, bytesRead, out result);
        }

        // JPEG SOI (FF D8)
        if (buffer[0] == 0xFF && buffer[1] == 0xD8)
        {
            int pos = 2;
            while (pos + 4 < bytesRead)
            {
                if (buffer[pos] != 0xFF)
                {
                    break;
                }

                byte marker = buffer[pos + 1];
                if (marker == 0xDA || marker == 0xD9) // SOS or EOI
                {
                    break;
                }

                int segLen = (buffer[pos + 2] << 8) | buffer[pos + 3];
                if (segLen < 2 || pos + 2 + segLen > bytesRead)
                {
                    break;
                }

                // APP1 (FF E1) containing "Exif\0\0"
                if (marker == 0xE1 && segLen > 8 &&
                    buffer[pos + 4] == 'E' && buffer[pos + 5] == 'x' &&
                    buffer[pos + 6] == 'i' && buffer[pos + 7] == 'f' &&
                    buffer[pos + 8] == 0 && buffer[pos + 9] == 0)
                {
                    int tiffStart = pos + 10;
                    int tiffLen = (pos + 2 + segLen) - tiffStart;
                    return TryParseTiff(buffer, tiffStart, tiffLen, out result);
                }

                pos += 2 + segLen;
            }
        }

        return false;
    }

    private static bool TryParseTiff(byte[] data, int tiffStart, int length, out DateTime result)
    {
        result = default;
        if (length < 8 || tiffStart + 8 > data.Length)
        {
            return false;
        }

        bool littleEndian;
        if (data[tiffStart] == 'I' && data[tiffStart + 1] == 'I')
        {
            littleEndian = true;
        }
        else if (data[tiffStart] == 'M' && data[tiffStart + 1] == 'M')
        {
            littleEndian = false;
        }
        else
        {
            return false;
        }

        ushort magic = ReadUInt16(data, tiffStart + 2, littleEndian);
        if (magic != 42)
        {
            return false;
        }

        uint ifd0Offset = ReadUInt32(data, tiffStart + 4, littleEndian);
        if (ifd0Offset > int.MaxValue)
        {
            return false;
        }

        DateTime? fallbackDateTime = null;
        uint exifIfdOffset = 0;

        ScanIfd(data, tiffStart, length, (int)ifd0Offset, littleEndian, (tag, type, count, valueOffset) =>
        {
            if (tag == 0x8769) // ExifIFDPointer
            {
                exifIfdOffset = valueOffset;
            }
            else if (tag == 0x0132 && type == 2 && count >= 19) // DateTime
            {
                if (TryReadExifString(data, tiffStart, length, (int)valueOffset, (int)count, out var dt))
                {
                    fallbackDateTime = dt;
                }
            }
        });

        if (exifIfdOffset > 0 && exifIfdOffset < length)
        {
            DateTime? dateTimeOriginal = null;
            DateTime? dateTimeDigitized = null;

            ScanIfd(data, tiffStart, length, (int)exifIfdOffset, littleEndian, (tag, type, count, valueOffset) =>
            {
                if (tag == 0x9003 && type == 2 && count >= 19) // DateTimeOriginal
                {
                    if (TryReadExifString(data, tiffStart, length, (int)valueOffset, (int)count, out var dt))
                    {
                        dateTimeOriginal = dt;
                    }
                }
                else if (tag == 0x9004 && type == 2 && count >= 19) // DateTimeDigitized
                {
                    if (TryReadExifString(data, tiffStart, length, (int)valueOffset, (int)count, out var dt))
                    {
                        dateTimeDigitized = dt;
                    }
                }
            });

            if (dateTimeOriginal.HasValue)
            {
                result = dateTimeOriginal.Value;
                return true;
            }

            if (dateTimeDigitized.HasValue)
            {
                result = dateTimeDigitized.Value;
                return true;
            }
        }

        if (fallbackDateTime.HasValue)
        {
            result = fallbackDateTime.Value;
            return true;
        }

        return false;
    }

    private static void ScanIfd(
        byte[] data,
        int tiffStart,
        int tiffLength,
        int ifdOffset,
        bool littleEndian,
        Action<ushort, ushort, uint, uint> onEntry)
    {
        int absOffset = tiffStart + ifdOffset;
        if (ifdOffset < 0 || absOffset + 2 > tiffStart + tiffLength || absOffset + 2 > data.Length)
        {
            return;
        }

        ushort entryCount = ReadUInt16(data, absOffset, littleEndian);
        int entryPos = absOffset + 2;

        for (int i = 0; i < entryCount; i++)
        {
            if (entryPos + 12 > tiffStart + tiffLength || entryPos + 12 > data.Length)
            {
                break;
            }

            ushort tag = ReadUInt16(data, entryPos, littleEndian);
            ushort type = ReadUInt16(data, entryPos + 2, littleEndian);
            uint count = ReadUInt32(data, entryPos + 4, littleEndian);
            uint valueOffset = ReadUInt32(data, entryPos + 8, littleEndian);

            onEntry(tag, type, count, valueOffset);
            entryPos += 12;
        }
    }

    private static bool TryReadExifString(
        byte[] data,
        int tiffStart,
        int tiffLength,
        int valueOffset,
        int count,
        out DateTime dt)
    {
        dt = default;
        if (valueOffset < 0 || count < 19 || count > 64)
        {
            return false;
        }

        int abs = tiffStart + valueOffset;
        if (abs + 19 > tiffStart + tiffLength || abs + 19 > data.Length)
        {
            return false;
        }

        string raw = Encoding.ASCII.GetString(data, abs, 19);
        return DateTime.TryParseExact(
            raw,
            "yyyy:MM:dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out dt);
    }

    private static ushort ReadUInt16(byte[] data, int offset, bool littleEndian)
    {
        return littleEndian
            ? (ushort)(data[offset] | (data[offset + 1] << 8))
            : (ushort)((data[offset] << 8) | data[offset + 1]);
    }

    private static uint ReadUInt32(byte[] data, int offset, bool littleEndian)
    {
        return littleEndian
            ? (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24))
            : (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
    }
}
