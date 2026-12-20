using System.IO;
using SonyZVE10AutoCopy.Models;

namespace SonyZVE10AutoCopy.Services;

public sealed class FileCopyService
{
    private const int CopyBufferSize = 1024 * 1024; // 1 MB async buffer

    private enum MediaCategory
    {
        PhotoRaw,
        PhotoJpgHeif,
        Video,
        Xml
    }

    private sealed record CopyItem(
        string SourcePath,
        string DestinationPath,
        long FileSize,
        MediaCategory Category,
        bool Overwrite);

    public async Task<CopyReport> CopyAsync(
        string sourceDriveRoot,
        AppSettings settings,
        IProgress<CopyProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var report = new CopyReport();

        if (string.IsNullOrWhiteSpace(sourceDriveRoot) || !Directory.Exists(sourceDriveRoot))
        {
            report.Status = CopyRunStatus.Error;
            report.Errors = 1;
            return report;
        }

        if (string.IsNullOrWhiteSpace(settings.TargetFolder))
        {
            report.Status = CopyRunStatus.Error;
            report.Errors = 1;
            return report;
        }

        var items = await Task.Run(
            () => BuildCopyPlan(sourceDriveRoot, settings, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (items.Count == 0)
        {
            report.Status = CopyRunStatus.NothingToCopy;
            progress?.Report(new CopyProgressInfo(string.Empty, 100, 0, 0));
            return report;
        }

        long totalBytes = items.Sum(i => Math.Max(1L, i.FileSize));
        long completedBytes = 0;
        int processedCount = 0;

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = Path.GetFileName(item.SourcePath);
            double startPct = totalBytes > 0 ? (completedBytes * 100.0) / totalBytes : 0;
            progress?.Report(new CopyProgressInfo(fileName, startPct, processedCount, items.Count));

            try
            {
                if (!item.Overwrite && File.Exists(item.DestinationPath))
                {
                    report.Skipped++;
                    completedBytes += Math.Max(1L, item.FileSize);
                    processedCount++;
                    double skipPct = totalBytes > 0 ? Math.Min(100.0, (completedBytes * 100.0) / totalBytes) : 100.0;
                    progress?.Report(new CopyProgressInfo(fileName, skipPct, processedCount, items.Count));
                    continue;
                }

                // Never create empty directories: create only immediately before copying a real file.
                var destDir = Path.GetDirectoryName(item.DestinationPath);
                if (!string.IsNullOrEmpty(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                await CopySingleFileAsync(
                    item.SourcePath,
                    item.DestinationPath,
                    item.Overwrite,
                    bytesCopied =>
                    {
                        var currentTotal = completedBytes + bytesCopied;
                        var pct = totalBytes > 0 ? Math.Min(100.0, (currentTotal * 100.0) / totalBytes) : 100.0;
                        progress?.Report(new CopyProgressInfo(fileName, pct, processedCount, items.Count));
                    },
                    cancellationToken).ConfigureAwait(false);

                report.TotalCopied++;
                switch (item.Category)
                {
                    case MediaCategory.PhotoRaw:
                        report.PhotoRaw++;
                        break;
                    case MediaCategory.PhotoJpgHeif:
                        report.PhotoJpgHeif++;
                        break;
                    case MediaCategory.Video:
                        report.VideoCount++;
                        break;
                    case MediaCategory.Xml:
                        report.XmlCount++;
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                report.Status = CopyRunStatus.Cancelled;
                throw;
            }
            catch (Exception ex)
            {
                report.Errors++;
                report.LastErrorMessage = ex.Message;
            }

            completedBytes += Math.Max(1L, item.FileSize);
            processedCount++;
            double donePct = totalBytes > 0 ? Math.Min(100.0, (completedBytes * 100.0) / totalBytes) : 100.0;
            progress?.Report(new CopyProgressInfo(fileName, donePct, processedCount, items.Count));
        }

        report.Status = report.Errors > 0 ? CopyRunStatus.CompletedWithErrors : CopyRunStatus.Completed;
        return report;
    }

    private static List<CopyItem> BuildCopyPlan(
        string sourceDriveRoot,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        var list = new List<CopyItem>();
        var targetRoot = settings.TargetFolder.Trim();

        // 1. Foto (DCIM)
        if (settings.PhotoEnabled && (settings.PhotoCopyRaw || settings.PhotoCopyJpgHeif))
        {
            var dcimDir = Path.Combine(sourceDriveRoot, "DCIM");
            if (Directory.Exists(dcimDir))
            {
                var photoBaseDir = Path.Combine(targetRoot, "Fotografije");
                foreach (var filePath in EnumerateFilesSafe(dcimDir, SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var ext = Path.GetExtension(filePath);
                    MediaCategory? category = null;

                    if (settings.PhotoCopyRaw && ext.Equals(".arw", StringComparison.OrdinalIgnoreCase))
                    {
                        category = MediaCategory.PhotoRaw;
                    }
                    else if (settings.PhotoCopyJpgHeif &&
                             (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                              ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                              ext.Equals(".hif", StringComparison.OrdinalIgnoreCase)))
                    {
                        category = MediaCategory.PhotoJpgHeif;
                    }

                    if (!category.HasValue)
                    {
                        continue;
                    }

                    var fileInfo = new FileInfo(filePath);
                    string destinationPath;
                    if (settings.PhotoOrganizeByDate)
                    {
                        var photoDate = ExifDateReader.GetPhotoDate(filePath);
                        var dateFolder = photoDate.ToString("yyyyMMdd");
                        destinationPath = Path.Combine(photoBaseDir, dateFolder, fileInfo.Name);
                    }
                    else
                    {
                        var relativePath = Path.GetRelativePath(dcimDir, filePath);
                        destinationPath = Path.Combine(photoBaseDir, relativePath);
                    }

                    list.Add(new CopyItem(
                        filePath,
                        destinationPath,
                        fileInfo.Length,
                        category.Value,
                        settings.PhotoOverwrite));
                }
            }
        }

        // 2. Video & XML (PRIVATE\M4ROOT\CLIP)
        if (settings.VideoEnabled && (settings.VideoCopyMp4 || settings.VideoCopyXml))
        {
            var clipDir = Path.Combine(sourceDriveRoot, "PRIVATE", "M4ROOT", "CLIP");
            if (Directory.Exists(clipDir))
            {
                var videoBaseDir = Path.Combine(targetRoot, "Video");
                foreach (var filePath in EnumerateFilesSafe(clipDir, SearchOption.AllDirectories))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var fileName = Path.GetFileName(filePath);
                    if (fileName.StartsWith("._", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var ext = Path.GetExtension(filePath);
                    bool isXml = ext.Equals(".xml", StringComparison.OrdinalIgnoreCase);

                    if (isXml && !settings.VideoCopyXml)
                    {
                        continue;
                    }

                    if (!isXml && !settings.VideoCopyMp4)
                    {
                        continue;
                    }

                    var fileInfo = new FileInfo(filePath);
                    var category = isXml ? MediaCategory.Xml : MediaCategory.Video;

                    string destinationPath;
                    if (settings.VideoOrganizeByDate)
                    {
                        var dateFolder = fileInfo.LastWriteTime.ToString("yyyyMMdd");
                        destinationPath = Path.Combine(videoBaseDir, dateFolder, fileInfo.Name);
                    }
                    else
                    {
                        destinationPath = Path.Combine(videoBaseDir, fileInfo.Name);
                    }

                    list.Add(new CopyItem(
                        filePath,
                        destinationPath,
                        fileInfo.Length,
                        category,
                        settings.VideoOverwrite));
                }
            }
        }

        return list;
    }

    private static IEnumerable<string> EnumerateFilesSafe(string rootDir, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(rootDir, "*", option);
        }
        catch
        {
            return [];
        }
    }

    private static async Task CopySingleFileAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        Action<long> onBytesProgress,
        CancellationToken cancellationToken)
    {
        var sourceWriteTime = File.GetLastWriteTimeUtc(sourcePath);
        var fileMode = overwrite ? FileMode.Create : FileMode.CreateNew;
        bool succeeded = false;

        try
        {
            await using var sourceStream = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                CopyBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            await using var destStream = new FileStream(
                destinationPath,
                fileMode,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var buffer = new byte[CopyBufferSize];
            long copiedForFile = 0;
            int bytesRead;

            while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                copiedForFile += bytesRead;
                onBytesProgress(copiedForFile);
            }

            await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            succeeded = true;
        }
        finally
        {
            if (!succeeded)
            {
                try
                {
                    if (File.Exists(destinationPath))
                    {
                        File.Delete(destinationPath);
                    }
                }
                catch
                {
                    // Ignore cleanup errors for partial files.
                }
            }
        }

        try
        {
            File.SetLastWriteTimeUtc(destinationPath, sourceWriteTime);
        }
        catch
        {
            // Non-critical if timestamp cannot be updated.
        }
    }
}
