using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SonyZVE10AutoCopy.Services;

public sealed record VolumeIdentity(string Label, string SerialHex);

/// <summary>
/// Low-level file copy, uncached SHA-256 verification, physical file identity,
/// and removable volume identification helpers.
/// </summary>
public static class FileIntegrityService
{
    private const int BufferSize = 4 * 1024 * 1024; // 4 MB aligned buffer (multiple of 4096)
    private const FileOptions NoBufferingFlag = (FileOptions)0x20000000; // FILE_FLAG_NO_BUFFERING

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(
        SafeFileHandle hFile,
        out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeInformation(
        string lpRootPathName,
        StringBuilder lpVolumeNameBuffer,
        int nVolumeNameSize,
        out uint lpVolumeSerialNumber,
        out uint lpMaximumComponentLength,
        out uint lpFileSystemFlags,
        StringBuilder lpFileSystemNameBuffer,
        int nFileSystemNameSize);

    public static VolumeIdentity GetVolumeIdentity(string driveRoot)
    {
        try
        {
            var root = Path.GetPathRoot(driveRoot);
            if (string.IsNullOrWhiteSpace(root))
            {
                return new VolumeIdentity(string.Empty, string.Empty);
            }

            if (!root.EndsWith('\\'))
            {
                root += "\\";
            }

            var label = new StringBuilder(261);
            var fsName = new StringBuilder(261);
            if (GetVolumeInformation(root, label, label.Capacity, out uint serial, out _, out _, fsName, fsName.Capacity))
            {
                string serialHex = $"{(serial >> 16):X4}-{(serial & 0xFFFF):X4}";
                return new VolumeIdentity(label.ToString().Trim(), serialHex);
            }
        }
        catch
        {
            // Fall back to empty metadata if volume query fails.
        }

        return new VolumeIdentity(string.Empty, string.Empty);
    }

    public static bool AreSamePhysicalFile(string pathA, string pathB)
    {
        try
        {
            var fullA = Path.GetFullPath(pathA).TrimEnd('\\');
            var fullB = Path.GetFullPath(pathB).TrimEnd('\\');
            if (string.Equals(fullA, fullB, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var idA = TryGetFileId(fullA);
            var idB = TryGetFileId(fullB);
            return idA is not null && idB is not null && string.Equals(idA, idB, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static string? TryGetFileId(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var info))
            {
                return null;
            }

            return $"{info.VolumeSerialNumber:X8}:{info.FileIndexHigh:X8}:{info.FileIndexLow:X8}";
        }
        catch
        {
            return null;
        }
    }

    public static bool IsWriteProtectedException(Exception ex)
    {
        int code = ex.HResult & 0xFFFF;
        return ex is UnauthorizedAccessException || (ex is IOException && code is 19 or 5);
    }

    public static bool IsProtectedReadOnly(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Atomically copies a file via a hidden .part temporary file.
    /// When <paramref name="computeSha256AndWriteThrough"/> is true, writes with WriteThrough,
    /// flushes to disk, and returns the SHA-256 hash of the bytes read from source.
    /// </summary>
    public static async Task<byte[]?> CopyFileAtomicAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        bool computeSha256AndWriteThrough,
        Action<long>? onBytesProgress,
        CancellationToken cancellationToken)
    {
        var destDir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        var fileName = Path.GetFileName(destinationPath);
        var partPath = Path.Combine(destDir ?? string.Empty, $".{fileName}.{Guid.NewGuid():N}.part");
        var sourceWriteTime = File.GetLastWriteTimeUtc(sourcePath);

        using var hasher = computeSha256AndWriteThrough
            ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
            : null;

        bool movedSuccessfully = false;
        try
        {
            var writeOptions = FileOptions.Asynchronous | FileOptions.SequentialScan;
            if (computeSha256AndWriteThrough)
            {
                writeOptions |= FileOptions.WriteThrough;
            }

            await using (var sourceStream = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var destStream = new FileStream(
                partPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1024 * 1024,
                writeOptions))
            {
                try
                {
                    File.SetAttributes(partPath, FileAttributes.Hidden);
                }
                catch
                {
                    // Non-critical if hidden attribute cannot be set.
                }

                var buffer = new byte[1024 * 1024];
                long copiedForFile = 0;
                int bytesRead;

                while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hasher?.AppendData(buffer, 0, bytesRead);
                    await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    copiedForFile += bytesRead;
                    onBytesProgress?.Invoke(copiedForFile);
                }

                await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                if (computeSha256AndWriteThrough)
                {
                    destStream.Flush(flushToDisk: true);
                }
            }

            try
            {
                File.SetAttributes(partPath, FileAttributes.Normal);
            }
            catch
            {
                // Ignore if attribute reset fails.
            }

            File.Move(partPath, destinationPath, overwrite);
            movedSuccessfully = true;

            try
            {
                File.SetLastWriteTimeUtc(destinationPath, sourceWriteTime);
            }
            catch
            {
                // Non-critical if timestamp cannot be preserved.
            }

            return hasher?.GetHashAndReset();
        }
        finally
        {
            if (!movedSuccessfully)
            {
                try
                {
                    if (File.Exists(partPath))
                    {
                        File.SetAttributes(partPath, FileAttributes.Normal);
                        File.Delete(partPath);
                    }
                }
                catch
                {
                    // Ignore cleanup errors for partial files.
                }
            }
        }
    }

    public static Task<byte[]> ComputeSha256Async(
        string filePath,
        bool uncached,
        Action<long>? onBytesProgress,
        CancellationToken cancellationToken)
    {
        return Task.Run(() => ComputeSha256(filePath, uncached, onBytesProgress, cancellationToken), cancellationToken);
    }

    public static byte[] ComputeSha256(
        string filePath,
        bool uncached,
        Action<long>? onBytesProgress,
        CancellationToken cancellationToken)
    {
        if (uncached)
        {
            try
            {
                return ComputeSha256Uncached(filePath, onBytesProgress, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Some virtual drives or network shares reject FILE_FLAG_NO_BUFFERING; fall back cleanly.
            }
        }

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        var buffer = new byte[1024 * 1024];
        long totalRead = 0;
        int read;

        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hasher.AppendData(buffer, 0, read);
            totalRead += read;
            onBytesProgress?.Invoke(totalRead);
        }

        return hasher.GetHashAndReset();
    }

    private static unsafe byte[] ComputeSha256Uncached(
        string filePath,
        Action<long>? onBytesProgress,
        CancellationToken cancellationToken)
    {
        using SafeFileHandle handle = File.OpenHandle(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            NoBufferingFlag | FileOptions.SequentialScan);

        long length = RandomAccess.GetLength(handle);
        if (length == 0)
        {
            return SHA256.HashData(ReadOnlySpan<byte>.Empty);
        }

        const nuint alignment = 4096;
        void* alignedBuffer = NativeMemory.AlignedAlloc(BufferSize, alignment);
        try
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var span = new Span<byte>(alignedBuffer, BufferSize);
            long offset = 0;

            while (offset < length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int bytesRead = RandomAccess.Read(handle, span, offset);
                if (bytesRead <= 0)
                {
                    break;
                }

                int useful = (int)Math.Min(bytesRead, length - offset);
                hasher.AppendData(span[..useful]);
                offset += useful;
                onBytesProgress?.Invoke(offset);

                if (bytesRead < BufferSize)
                {
                    break;
                }
            }

            if (offset != length)
            {
                throw new IOException($"Short uncached read for {filePath}: expected {length}, got {offset}.");
            }

            return hasher.GetHashAndReset();
        }
        finally
        {
            NativeMemory.AlignedFree(alignedBuffer);
        }
    }

    public static async Task<bool> AreFilesIdenticalBySha256Async(
        string sourcePath,
        string destinationPath,
        Action<long>? onBytesProgress,
        CancellationToken cancellationToken)
    {
        if (AreSamePhysicalFile(sourcePath, destinationPath))
        {
            return true;
        }

        var srcInfo = new FileInfo(sourcePath);
        var dstInfo = new FileInfo(destinationPath);
        if (!srcInfo.Exists || !dstInfo.Exists || srcInfo.Length != dstInfo.Length)
        {
            return false;
        }

        var srcHash = await ComputeSha256Async(sourcePath, uncached: false, onBytesProgress: null, cancellationToken).ConfigureAwait(false);
        var dstHash = await ComputeSha256Async(destinationPath, uncached: true, onBytesProgress, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(srcHash, dstHash);
    }

    public static string ToHexString(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}
