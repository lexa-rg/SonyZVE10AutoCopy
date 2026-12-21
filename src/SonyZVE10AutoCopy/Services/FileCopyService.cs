using System.IO;
using System.Security.Cryptography;
using SonyZVE10AutoCopy.Models;

namespace SonyZVE10AutoCopy.Services;

public sealed class FileCopyService
{
    private readonly SonyMediaProService _mediaProService;

    public FileCopyService(SonyMediaProService? mediaProService = null)
    {
        _mediaProService = mediaProService ?? new SonyMediaProService();
    }

    private enum MediaCategory
    {
        PhotoRaw,
        PhotoJpgHeif,
        Video,
        Xml
    }

    private sealed record CopyFileSpec(
        string SourcePath,
        string DestinationPath,
        long FileSize,
        MediaCategory Category,
        bool Overwrite);

    private sealed class CopyUnit
    {
        public required CopyFileSpec Primary { get; init; }
        public CopyFileSpec? CompanionCopy { get; init; }
        public List<string> DeleteOnlySidecars { get; init; } = [];
        public bool AllowDeleteFromCard { get; init; } = true;
        public bool IsVideoClip { get; init; }
    }

    public async Task<CopyReport> CopyAsync(
        string sourceDriveRoot,
        AppSettings settings,
        IProgress<CopyProgressInfo>? progress,
        CancellationToken cancellationToken,
        Func<string, CancellationToken, Task<bool>>? preDeleteBackupAction = null)
    {
        var report = new CopyReport
        {
            DeleteWasEnabled = settings.DeleteAfterCopy
        };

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

        var units = await Task.Run(
            () => BuildCopyPlan(sourceDriveRoot, settings, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        bool shouldCleanOrphanXml = settings.DeleteAfterCopy &&
                                    settings.VideoEnabled &&
                                    settings.DeleteOrphanXmlAndSidecars;

        if (units.Count == 0)
        {
            if (shouldCleanOrphanXml)
            {
                await TryRunPreDeleteAutoBackupAsync(sourceDriveRoot, settings, report, progress, preDeleteBackupAction, cancellationToken)
                    .ConfigureAwait(false);
                CleanPreExistingOrphanXmls(sourceDriveRoot, settings, report, cancellationToken);
                if (report.DeletedOrphanXmlCount > 0 || report.ProtectedSkippedDeleteCount > 0)
                {
                    report.Status = report.Errors > 0 || report.DeleteErrors > 0
                        ? CopyRunStatus.CompletedWithErrors
                        : CopyRunStatus.Completed;
                    progress?.Report(new CopyProgressInfo(string.Empty, 100, 0, 0));
                    return report;
                }
            }

            report.Status = CopyRunStatus.NothingToCopy;
            progress?.Report(new CopyProgressInfo(string.Empty, 100, 0, 0));
            return report;
        }

        bool verifyMode = settings.DeleteAfterCopy;
        int workMultiplier = verifyMode ? 2 : 1;
        long totalWorkBytes = units.Sum(u =>
            (Math.Max(1L, u.Primary.FileSize) + (u.CompanionCopy is not null ? Math.Max(1L, u.CompanionCopy.FileSize) : 0L)) * workMultiplier);

        long completedWorkBytes = 0;
        int processedCount = 0;
        bool preDeleteBackupDone = false;
        bool cardWriteProtected = false;
        var deletedVideoClipNames = new List<string>();

        foreach (var unit in units)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var displayName = Path.GetFileName(unit.Primary.SourcePath);
            long unitWorkBytes = (Math.Max(1L, unit.Primary.FileSize) +
                                  (unit.CompanionCopy is not null ? Math.Max(1L, unit.CompanionCopy.FileSize) : 0L)) * workMultiplier;

            double startPct = totalWorkBytes > 0 ? (completedWorkBytes * 100.0) / totalWorkBytes : 0;
            progress?.Report(new CopyProgressInfo(displayName, startPct, processedCount, units.Count, CopyPhase.Copying));

            try
            {
                var filesInUnit = unit.CompanionCopy is not null
                    ? new[] { unit.Primary, unit.CompanionCopy }
                    : new[] { unit.Primary };

                bool allFilesSafeToDelete = unit.AllowDeleteFromCard && settings.DeleteAfterCopy && !cardWriteProtected;
                long unitBytesAccumulated = 0;

                foreach (var spec in filesInUnit)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var specName = Path.GetFileName(spec.SourcePath);
                    long specBaseBytes = completedWorkBytes + unitBytesAccumulated;
                    long specFileWeight = Math.Max(1L, spec.FileSize);

                    bool fileSafeToDelete = false;

                    if (!spec.Overwrite && File.Exists(spec.DestinationPath))
                    {
                        report.Skipped++;

                        if (allFilesSafeToDelete && settings.DeleteAlreadyOnTarget)
                        {
                            if (FileIntegrityService.AreSamePhysicalFile(spec.SourcePath, spec.DestinationPath))
                            {
                                fileSafeToDelete = false;
                            }
                            else
                            {
                                progress?.Report(new CopyProgressInfo(
                                    specName,
                                    CalcPct(specBaseBytes, totalWorkBytes),
                                    processedCount,
                                    units.Count,
                                    CopyPhase.Verifying));

                                bool identical = await FileIntegrityService.AreFilesIdenticalBySha256Async(
                                    spec.SourcePath,
                                    spec.DestinationPath,
                                    bytesRead =>
                                    {
                                        var pct = CalcPct(specBaseBytes + bytesRead, totalWorkBytes);
                                        progress?.Report(new CopyProgressInfo(specName, pct, processedCount, units.Count, CopyPhase.Verifying));
                                    },
                                    cancellationToken).ConfigureAwait(false);

                                if (identical)
                                {
                                    fileSafeToDelete = true;
                                }
                                else
                                {
                                    // Same name, different content: NEVER delete from SD card!
                                    report.HashMismatchSkippedDeleteCount++;
                                    fileSafeToDelete = false;
                                }
                            }
                        }
                        else
                        {
                            fileSafeToDelete = false;
                        }

                        unitBytesAccumulated += specFileWeight * workMultiplier;
                    }
                    else
                    {
                        // Copy atomically via hidden .part file
                        var sourceHash = await FileIntegrityService.CopyFileAtomicAsync(
                            spec.SourcePath,
                            spec.DestinationPath,
                            spec.Overwrite,
                            computeSha256AndWriteThrough: verifyMode,
                            bytesCopied =>
                            {
                                var pct = CalcPct(specBaseBytes + bytesCopied, totalWorkBytes);
                                progress?.Report(new CopyProgressInfo(specName, pct, processedCount, units.Count, CopyPhase.Copying));
                            },
                            cancellationToken).ConfigureAwait(false);

                        if (verifyMode)
                        {
                            progress?.Report(new CopyProgressInfo(
                                specName,
                                CalcPct(specBaseBytes + specFileWeight, totalWorkBytes),
                                processedCount,
                                units.Count,
                                CopyPhase.Verifying));

                            var destHash = await FileIntegrityService.ComputeSha256Async(
                                spec.DestinationPath,
                                uncached: true,
                                bytesVerified =>
                                {
                                    var pct = CalcPct(specBaseBytes + specFileWeight + bytesVerified, totalWorkBytes);
                                    progress?.Report(new CopyProgressInfo(specName, pct, processedCount, units.Count, CopyPhase.Verifying));
                                },
                                cancellationToken).ConfigureAwait(false);

                            if (sourceHash is null || !CryptographicOperations.FixedTimeEquals(sourceHash, destHash))
                            {
                                // Verification failed: remove corrupted copy and preserve original on SD card!
                                TryDeleteQuietly(spec.DestinationPath);
                                throw new IOException($"SHA-256 verification failed for {specName}. Original preserved on SD card.");
                            }

                            fileSafeToDelete = !FileIntegrityService.AreSamePhysicalFile(spec.SourcePath, spec.DestinationPath);
                        }

                        IncrementCopiedCounter(report, spec.Category);
                        unitBytesAccumulated += specFileWeight * workMultiplier;
                    }

                    allFilesSafeToDelete = allFilesSafeToDelete && fileSafeToDelete;
                }

                // Perform safe deletion from SD card ONLY when every file in this unit is verified on disk
                if (allFilesSafeToDelete && !cancellationToken.IsCancellationRequested)
                {
                    if (!preDeleteBackupDone)
                    {
                        preDeleteBackupDone = true;
                        await TryRunPreDeleteAutoBackupAsync(
                            sourceDriveRoot,
                            settings,
                            report,
                            progress,
                            preDeleteBackupAction,
                            cancellationToken).ConfigureAwait(false);
                    }

                    progress?.Report(new CopyProgressInfo(
                        displayName,
                        CalcPct(completedWorkBytes + unitWorkBytes, totalWorkBytes),
                        processedCount,
                        units.Count,
                        CopyPhase.Deleting));

                    bool anyProtected = filesInUnit.Any(f => FileIntegrityService.IsProtectedReadOnly(f.SourcePath));
                    if (settings.SkipProtectedFiles && anyProtected)
                    {
                        report.ProtectedSkippedDeleteCount++;
                    }
                    else
                    {
                        try
                        {
                            // Delete primary (and companion XML if copied together)
                            DeleteCardFile(unit.Primary.SourcePath, forceClearReadOnly: !settings.SkipProtectedFiles);
                            report.DeletedPrimaryCount++;

                            if (unit.IsVideoClip)
                            {
                                deletedVideoClipNames.Add(Path.GetFileName(unit.Primary.SourcePath));
                            }

                            if (unit.CompanionCopy is not null && File.Exists(unit.CompanionCopy.SourcePath))
                            {
                                DeleteCardFile(unit.CompanionCopy.SourcePath, forceClearReadOnly: !settings.SkipProtectedFiles);
                                report.DeletedSidecarCount++;
                            }

                            foreach (var sidecar in unit.DeleteOnlySidecars)
                            {
                                if (!File.Exists(sidecar))
                                {
                                    continue;
                                }

                                if (settings.SkipProtectedFiles && FileIntegrityService.IsProtectedReadOnly(sidecar))
                                {
                                    report.ProtectedSkippedDeleteCount++;
                                    continue;
                                }

                                try
                                {
                                    DeleteCardFile(sidecar, forceClearReadOnly: !settings.SkipProtectedFiles);
                                    report.DeletedSidecarCount++;
                                }
                                catch (Exception ex) when (FileIntegrityService.IsWriteProtectedException(ex))
                                {
                                    cardWriteProtected = true;
                                    report.WriteProtectedCardError = true;
                                    report.DeleteErrors++;
                                    report.LastErrorMessage = ex.Message;
                                    break;
                                }
                                catch
                                {
                                    // Non-critical sidecar deletion error; keep going.
                                }
                            }
                        }
                        catch (Exception ex) when (FileIntegrityService.IsWriteProtectedException(ex))
                        {
                            cardWriteProtected = true;
                            report.WriteProtectedCardError = true;
                            report.DeleteErrors++;
                            report.LastErrorMessage = ex.Message;
                        }
                        catch (Exception ex)
                        {
                            report.DeleteErrors++;
                            report.LastErrorMessage = ex.Message;
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (deletedVideoClipNames.Count > 0)
                {
                    report.MediaProUpdated = _mediaProService.RemoveDeletedClips(sourceDriveRoot, deletedVideoClipNames);
                }

                report.Status = CopyRunStatus.Cancelled;
                throw;
            }
            catch (Exception ex)
            {
                report.Errors++;
                report.LastErrorMessage = ex.Message;
            }

            completedWorkBytes += unitWorkBytes;
            processedCount++;
            double donePct = CalcPct(completedWorkBytes, totalWorkBytes);
            progress?.Report(new CopyProgressInfo(displayName, donePct, processedCount, units.Count, CopyPhase.Copying));
        }

        // Clean any pre-existing orphan XML files (and orphan THMBNL/SUB) whose parent MP4 no longer exists on SD
        if (shouldCleanOrphanXml && !cardWriteProtected && !cancellationToken.IsCancellationRequested)
        {
            if (!preDeleteBackupDone)
            {
                await TryRunPreDeleteAutoBackupAsync(
                    sourceDriveRoot,
                    settings,
                    report,
                    progress,
                    preDeleteBackupAction,
                    cancellationToken).ConfigureAwait(false);
            }

            CleanPreExistingOrphanXmls(sourceDriveRoot, settings, report, cancellationToken);
        }

        // Prune deleted clip entries from PRIVATE\M4ROOT\MEDIAPRO.XML (preserving fixed file size)
        if (deletedVideoClipNames.Count > 0)
        {
            report.MediaProUpdated = _mediaProService.RemoveDeletedClips(sourceDriveRoot, deletedVideoClipNames);
        }

        report.Status = (report.Errors > 0 || report.DeleteErrors > 0)
            ? CopyRunStatus.CompletedWithErrors
            : CopyRunStatus.Completed;

        return report;
    }

    private static async Task TryRunPreDeleteAutoBackupAsync(
        string sourceDriveRoot,
        AppSettings settings,
        CopyReport report,
        IProgress<CopyProgressInfo>? progress,
        Func<string, CancellationToken, Task<bool>>? preDeleteBackupAction,
        CancellationToken cancellationToken)
    {
        if (!settings.DeleteAfterCopy || !settings.AutoBackupSettingsBeforeDelete || preDeleteBackupAction is null)
        {
            return;
        }

        try
        {
            progress?.Report(new CopyProgressInfo(string.Empty, 0, 0, 0, CopyPhase.BackingUpSettings));
            if (await preDeleteBackupAction(sourceDriveRoot, cancellationToken).ConfigureAwait(false))
            {
                report.AutoBackupCreated = true;
            }
        }
        catch
        {
            // Auto-backup failure should not block copying or cause data loss.
        }
    }

    private static List<CopyUnit> BuildCopyPlan(
        string sourceDriveRoot,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        var list = new List<CopyUnit>();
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

                    var fileName = Path.GetFileName(filePath);
                    if (fileName.StartsWith("._", StringComparison.Ordinal))
                    {
                        continue;
                    }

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

                    list.Add(new CopyUnit
                    {
                        Primary = new CopyFileSpec(filePath, destinationPath, fileInfo.Length, category.Value, settings.PhotoOverwrite),
                        AllowDeleteFromCard = true,
                        IsVideoClip = false
                    });
                }
            }
        }

        // 2. Video & XML (PRIVATE\M4ROOT\CLIP)
        if (settings.VideoEnabled && (settings.VideoCopyMp4 || settings.VideoCopyXml))
        {
            var m4RootDir = Path.Combine(sourceDriveRoot, "PRIVATE", "M4ROOT");
            var clipDir = Path.Combine(m4RootDir, "CLIP");
            if (Directory.Exists(clipDir))
            {
                var videoBaseDir = Path.Combine(targetRoot, "Video");
                var allClipFiles = EnumerateFilesSafe(clipDir, SearchOption.AllDirectories)
                    .Where(p => !Path.GetFileName(p).StartsWith("._", StringComparison.Ordinal))
                    .ToList();

                var videoFiles = allClipFiles
                    .Where(p => !Path.GetExtension(p).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var xmlFiles = allClipFiles
                    .Where(p => Path.GetExtension(p).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var xmlByDirAndName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var xml in xmlFiles)
                {
                    xmlByDirAndName[xml] = xml;
                }

                var matchedXmlPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (settings.VideoCopyMp4)
                {
                    foreach (var videoPath in videoFiles)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var videoInfo = new FileInfo(videoPath);
                        var videoDir = Path.GetDirectoryName(videoPath) ?? clipDir;
                        var stem = Path.GetFileNameWithoutExtension(videoPath);
                        var videoDest = BuildVideoDestination(videoBaseDir, videoInfo, settings.VideoOrganizeByDate);

                        // Find matching XML sidecar (e.g. C0001M01.XML or C0001.XML)
                        string? companionXml = FindMatchingXml(videoDir, stem, xmlByDirAndName);
                        if (companionXml is not null)
                        {
                            matchedXmlPaths.Add(companionXml);
                        }

                        var deleteOnlySidecars = new List<string>();
                        CopyFileSpec? companionCopySpec = null;

                        if (companionXml is not null)
                        {
                            if (settings.VideoCopyXml)
                            {
                                var xmlInfo = new FileInfo(companionXml);
                                var xmlDest = BuildVideoDestination(videoBaseDir, xmlInfo, settings.VideoOrganizeByDate);
                                companionCopySpec = new CopyFileSpec(
                                    companionXml,
                                    xmlDest,
                                    xmlInfo.Length,
                                    MediaCategory.Xml,
                                    settings.VideoOverwrite);
                            }
                            else if (settings.DeleteOrphanXmlAndSidecars)
                            {
                                // User chose not to copy XML, but wants orphan sidecars cleaned when MP4 is deleted
                                deleteOnlySidecars.Add(companionXml);
                            }
                        }

                        if (settings.DeleteOrphanXmlAndSidecars)
                        {
                            deleteOnlySidecars.AddRange(FindVideoThumbnailsAndProxies(m4RootDir, stem));
                        }

                        list.Add(new CopyUnit
                        {
                            Primary = new CopyFileSpec(videoPath, videoDest, videoInfo.Length, MediaCategory.Video, settings.VideoOverwrite),
                            CompanionCopy = companionCopySpec,
                            DeleteOnlySidecars = deleteOnlySidecars,
                            AllowDeleteFromCard = true,
                            IsVideoClip = true
                        });
                    }
                }

                // Remaining XML files (either VideoCopyMp4 is OFF, or standalone orphan XMLs with no MP4 on card)
                if (settings.VideoCopyXml)
                {
                    var videoStemsInClip = new HashSet<string>(
                        videoFiles.Select(v => Path.GetFileNameWithoutExtension(v)),
                        StringComparer.OrdinalIgnoreCase);

                    foreach (var xmlPath in xmlFiles)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (matchedXmlPaths.Contains(xmlPath))
                        {
                            continue;
                        }

                        var xmlInfo = new FileInfo(xmlPath);
                        var xmlDest = BuildVideoDestination(videoBaseDir, xmlInfo, settings.VideoOrganizeByDate);
                        var clipStem = ExtractClipStemFromXmlName(Path.GetFileNameWithoutExtension(xmlPath));
                        bool parentVideoExistsOnCard = videoStemsInClip.Contains(clipStem);

                        // NEVER delete an XML whose parent MP4 still lives on the card!
                        bool canDeleteOrphan = !parentVideoExistsOnCard && settings.DeleteOrphanXmlAndSidecars;
                        var deleteSidecars = canDeleteOrphan
                            ? FindVideoThumbnailsAndProxies(m4RootDir, clipStem)
                            : new List<string>();

                        list.Add(new CopyUnit
                        {
                            Primary = new CopyFileSpec(xmlPath, xmlDest, xmlInfo.Length, MediaCategory.Xml, settings.VideoOverwrite),
                            DeleteOnlySidecars = deleteSidecars,
                            AllowDeleteFromCard = canDeleteOrphan,
                            IsVideoClip = false
                        });
                    }
                }
            }
        }

        return list;
    }

    private static void CleanPreExistingOrphanXmls(
        string sourceDriveRoot,
        AppSettings settings,
        CopyReport report,
        CancellationToken cancellationToken)
    {
        var m4RootDir = Path.Combine(sourceDriveRoot, "PRIVATE", "M4ROOT");
        var clipDir = Path.Combine(m4RootDir, "CLIP");
        if (!Directory.Exists(clipDir))
        {
            return;
        }

        var allClipFiles = EnumerateFilesSafe(clipDir, SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).StartsWith("._", StringComparison.Ordinal))
            .ToList();

        var existingVideoStems = new HashSet<string>(
            allClipFiles
                .Where(p => !Path.GetExtension(p).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetFileNameWithoutExtension(p)),
            StringComparer.OrdinalIgnoreCase);

        var orphanXmls = allClipFiles
            .Where(p => Path.GetExtension(p).Equals(".xml", StringComparison.OrdinalIgnoreCase))
            .Where(p => !existingVideoStems.Contains(ExtractClipStemFromXmlName(Path.GetFileNameWithoutExtension(p))))
            .ToList();

        foreach (var orphanXml in orphanXmls)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (settings.SkipProtectedFiles && FileIntegrityService.IsProtectedReadOnly(orphanXml))
            {
                report.ProtectedSkippedDeleteCount++;
                continue;
            }

            try
            {
                DeleteCardFile(orphanXml, forceClearReadOnly: !settings.SkipProtectedFiles);
                report.DeletedOrphanXmlCount++;

                var stem = ExtractClipStemFromXmlName(Path.GetFileNameWithoutExtension(orphanXml));
                foreach (var sidecar in FindVideoThumbnailsAndProxies(m4RootDir, stem))
                {
                    if (!File.Exists(sidecar))
                    {
                        continue;
                    }

                    if (settings.SkipProtectedFiles && FileIntegrityService.IsProtectedReadOnly(sidecar))
                    {
                        continue;
                    }

                    try
                    {
                        DeleteCardFile(sidecar, forceClearReadOnly: !settings.SkipProtectedFiles);
                        report.DeletedSidecarCount++;
                    }
                    catch
                    {
                        // Non-critical sidecar cleanup failure.
                    }
                }
            }
            catch (Exception ex) when (FileIntegrityService.IsWriteProtectedException(ex))
            {
                report.WriteProtectedCardError = true;
                report.DeleteErrors++;
                report.LastErrorMessage = ex.Message;
                break;
            }
            catch (Exception ex)
            {
                report.DeleteErrors++;
                report.LastErrorMessage = ex.Message;
            }
        }
    }

    private static string BuildVideoDestination(string videoBaseDir, FileInfo fileInfo, bool organizeByDate)
    {
        if (organizeByDate)
        {
            var dateFolder = fileInfo.LastWriteTime.ToString("yyyyMMdd");
            return Path.Combine(videoBaseDir, dateFolder, fileInfo.Name);
        }

        return Path.Combine(videoBaseDir, fileInfo.Name);
    }

    private static string? FindMatchingXml(string videoDir, string stem, Dictionary<string, string> xmlLookup)
    {
        string[] candidates =
        [
            Path.Combine(videoDir, $"{stem}M01.XML"),
            Path.Combine(videoDir, $"{stem}M01.xml"),
            Path.Combine(videoDir, $"{stem}.XML"),
            Path.Combine(videoDir, $"{stem}.xml")
        ];

        foreach (var candidate in candidates)
        {
            if (xmlLookup.TryGetValue(candidate, out var actual))
            {
                return actual;
            }
        }

        return null;
    }

    private static string ExtractClipStemFromXmlName(string xmlFileNameWithoutExt)
    {
        if (xmlFileNameWithoutExt.Length > 3 &&
            xmlFileNameWithoutExt.EndsWith("M01", StringComparison.OrdinalIgnoreCase))
        {
            return xmlFileNameWithoutExt[..^3];
        }

        return xmlFileNameWithoutExt;
    }

    private static List<string> FindVideoThumbnailsAndProxies(string m4RootDir, string clipStem)
    {
        var results = new List<string>();

        var thmbnlDir = Path.Combine(m4RootDir, "THMBNL");
        if (Directory.Exists(thmbnlDir))
        {
            foreach (var file in EnumerateFilesSafe(thmbnlDir, SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                if (name.Equals($"{clipStem}T01.JPG", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals($"{clipStem}T01.THM", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals($"{clipStem}.THM", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals($"{clipStem}.JPG", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(file);
                }
            }
        }

        var subDir = Path.Combine(m4RootDir, "SUB");
        if (Directory.Exists(subDir))
        {
            foreach (var file in EnumerateFilesSafe(subDir, SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith($"{clipStem}S", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".MP4", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(file);
                }
            }
        }

        return results;
    }

    private static void DeleteCardFile(string path, bool forceClearReadOnly)
    {
        if (!File.Exists(path))
        {
            return;
        }

        if (forceClearReadOnly)
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }
        }

        File.Delete(path);
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }

    private static void IncrementCopiedCounter(CopyReport report, MediaCategory category)
    {
        report.TotalCopied++;
        switch (category)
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

    private static double CalcPct(long doneBytes, long totalBytes)
    {
        if (totalBytes <= 0)
        {
            return 100.0;
        }

        return Math.Clamp((doneBytes * 100.0) / totalBytes, 0.0, 100.0);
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
}
