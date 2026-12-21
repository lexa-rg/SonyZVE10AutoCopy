using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using SonyZVE10AutoCopy.Models;

namespace SonyZVE10AutoCopy.Services;

/// <summary>
/// Manages local backups and verified restores of Sony ZV-E10 Mark 1 M1-M4 camera memory settings
/// located at &lt;SD_ROOT&gt;\PRIVATE\SONY\SETTING\&lt;MODEL_FOLDER&gt;\CAMPRO01.DAT..CAMPRO04.DAT.
/// Stored in the application data folder (%APPDATA%\SonyZVE10AutoCopy\backups\settings), never in the media target folder.
/// </summary>
public sealed class CameraSettingsBackupService
{
    private static readonly Regex CamproFileRegex = new(@"^CAMPRO0([1-4])\.DAT$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string BackupRootDirectory { get; }

    public CameraSettingsBackupService(string? backupRootDirectory = null)
    {
        BackupRootDirectory = backupRootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SonyZVE10AutoCopy",
            "backups",
            "settings");
    }

    public IReadOnlyList<DetectedCardSettings> ScanCard(string driveRoot)
    {
        var results = new List<DetectedCardSettings>();
        if (string.IsNullOrWhiteSpace(driveRoot) || !Directory.Exists(driveRoot))
        {
            return results;
        }

        var settingDir = Path.Combine(driveRoot, "PRIVATE", "SONY", "SETTING");
        if (!Directory.Exists(settingDir))
        {
            return results;
        }

        var vol = FileIntegrityService.GetVolumeIdentity(driveRoot);

        IEnumerable<string> modelDirs;
        try
        {
            modelDirs = Directory.EnumerateDirectories(settingDir);
        }
        catch
        {
            return results;
        }

        foreach (var modelDir in modelDirs)
        {
            var rawFolderName = Path.GetFileName(modelDir);
            if (string.IsNullOrWhiteSpace(rawFolderName) || rawFolderName.StartsWith('.'))
            {
                continue;
            }

            var modelFolderUpper = rawFolderName.ToUpperInvariant();
            var slotFiles = new List<CamproSlotFileInfo>();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(modelDir);
            }
            catch
            {
                continue;
            }

            foreach (var filePath in files)
            {
                var name = Path.GetFileName(filePath);
                var match = CamproFileRegex.Match(name);
                if (!match.Success)
                {
                    continue;
                }

                try
                {
                    var slotNum = match.Groups[1].Value;
                    var info = new FileInfo(filePath);
                    var hash = FileIntegrityService.ComputeSha256(filePath, uncached: false, null, CancellationToken.None);
                    slotFiles.Add(new CamproSlotFileInfo
                    {
                        Slot = $"M{slotNum}",
                        FileName = $"CAMPRO0{slotNum}.DAT", // strictly UPPERCASE
                        FullPath = filePath,
                        Size = info.Length,
                        LastWriteTimeUtc = info.LastWriteTimeUtc,
                        Sha256 = FileIntegrityService.ToHexString(hash)
                    });
                }
                catch
                {
                    // Skip unreadable file.
                }
            }

            if (slotFiles.Count > 0)
            {
                slotFiles.Sort((a, b) => string.CompareOrdinal(a.FileName, b.FileName));
                results.Add(new DetectedCardSettings
                {
                    DriveRoot = driveRoot,
                    VolumeLabel = vol.Label,
                    VolumeSerial = vol.SerialHex,
                    ModelFolder = modelFolderUpper,
                    Files = slotFiles
                });
            }
        }

        return results;
    }

    public Task<BackupOperationResult> BackupFromCardAsync(
        string driveRoot,
        string? comment = null,
        bool isAutoBackup = false,
        bool forceEvenIfIdentical = false,
        string? specificModelFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => BackupFromCardCore(
            driveRoot,
            comment,
            isAutoBackup,
            forceEvenIfIdentical,
            specificModelFolder,
            cancellationToken), cancellationToken);
    }

    private BackupOperationResult BackupFromCardCore(
        string driveRoot,
        string? comment,
        bool isAutoBackup,
        bool forceEvenIfIdentical,
        string? specificModelFolder,
        CancellationToken cancellationToken)
    {
        try
        {
            var detectedList = ScanCard(driveRoot);
            if (detectedList.Count == 0)
            {
                return new BackupOperationResult { Status = BackupOperationStatus.NoSettingsOnCard };
            }

            var target = string.IsNullOrWhiteSpace(specificModelFolder)
                ? detectedList[0]
                : detectedList.FirstOrDefault(d => d.ModelFolder.Equals(specificModelFolder, StringComparison.OrdinalIgnoreCase))
                  ?? detectedList[0];

            var trimmedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

            // Check if identical to the latest backup for the same model folder
            var latestForModel = ListBackups()
                .FirstOrDefault(b => b.Metadata.ModelFolder.Equals(target.ModelFolder, StringComparison.OrdinalIgnoreCase));

            if (latestForModel is not null && AreSameSlotSet(latestForModel.Metadata.Files, target.Files))
            {
                if (isAutoBackup || (!forceEvenIfIdentical && trimmedComment is null))
                {
                    return new BackupOperationResult
                    {
                        Status = BackupOperationStatus.SkippedIdentical,
                        Record = latestForModel
                    };
                }
            }

            var now = DateTimeOffset.Now;
            var modelBackupRoot = Path.Combine(BackupRootDirectory, target.ModelFolder.ToUpperInvariant());
            var baseStamp = now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            var backupDir = Path.Combine(modelBackupRoot, baseStamp);
            int suffix = 1;
            while (Directory.Exists(backupDir))
            {
                backupDir = Path.Combine(modelBackupRoot, $"{baseStamp}_{suffix}");
                suffix++;
            }

            Directory.CreateDirectory(backupDir);

            var fileEntries = new List<BackupSlotFileEntry>();
            foreach (var file in target.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destName = file.FileName.ToUpperInvariant();
                var destPath = Path.Combine(backupDir, destName);
                File.Copy(file.FullPath, destPath, overwrite: true);
                try
                {
                    File.SetLastWriteTimeUtc(destPath, file.LastWriteTimeUtc);
                }
                catch
                {
                    // Non-critical.
                }

                // Verify local backup copy hash matches card file
                var verifyHash = FileIntegrityService.ToHexString(
                    FileIntegrityService.ComputeSha256(destPath, uncached: false, null, cancellationToken));
                if (!string.Equals(verifyHash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteDirectoryQuietly(backupDir);
                    return new BackupOperationResult
                    {
                        Status = BackupOperationStatus.Failed,
                        ErrorMessage = $"Backup hash verification failed for {destName}."
                    };
                }

                fileEntries.Add(new BackupSlotFileEntry
                {
                    Slot = file.Slot,
                    FileName = destName,
                    Size = file.Size,
                    LastWriteTimeUtc = file.LastWriteTimeUtc,
                    Sha256 = file.Sha256
                });
            }

            var metadata = new SettingsBackupMetadata
            {
                SchemaVersion = 1,
                CameraNote = "Sony ZV-E10 Mark 1",
                ModelFolder = target.ModelFolder.ToUpperInvariant(),
                CreatedAt = now,
                Comment = trimmedComment,
                SourceVolumeLabel = target.VolumeLabel,
                SourceVolumeSerial = target.VolumeSerial,
                IsAutoBackup = isAutoBackup,
                Files = fileEntries
            };

            var metaPath = Path.Combine(backupDir, "metadata.json");
            File.WriteAllText(metaPath, JsonSerializer.Serialize(metadata, JsonOptions));

            return new BackupOperationResult
            {
                Status = BackupOperationStatus.Created,
                Record = new SettingsBackupRecord
                {
                    BackupDirectory = backupDir,
                    Metadata = metadata
                }
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new BackupOperationResult
            {
                Status = BackupOperationStatus.Failed,
                ErrorMessage = ex.Message
            };
        }
    }

    public IReadOnlyList<SettingsBackupRecord> ListBackups()
    {
        var list = new List<SettingsBackupRecord>();
        if (!Directory.Exists(BackupRootDirectory))
        {
            return list;
        }

        try
        {
            foreach (var modelDir in Directory.EnumerateDirectories(BackupRootDirectory))
            {
                foreach (var snapshotDir in Directory.EnumerateDirectories(modelDir))
                {
                    var metaPath = Path.Combine(snapshotDir, "metadata.json");
                    if (!File.Exists(metaPath))
                    {
                        continue;
                    }

                    try
                    {
                        var json = File.ReadAllText(metaPath);
                        var meta = JsonSerializer.Deserialize<SettingsBackupMetadata>(json, JsonOptions);
                        if (meta is null || string.IsNullOrWhiteSpace(meta.ModelFolder))
                        {
                            continue;
                        }

                        // Ensure at least one backed-up .DAT file still exists
                        var validFiles = meta.Files
                            .Where(f => File.Exists(Path.Combine(snapshotDir, f.FileName)))
                            .ToList();

                        if (validFiles.Count == 0)
                        {
                            continue;
                        }

                        meta.Files = validFiles;
                        list.Add(new SettingsBackupRecord
                        {
                            BackupDirectory = snapshotDir,
                            Metadata = meta
                        });
                    }
                    catch
                    {
                        // Skip corrupted metadata folders.
                    }
                }
            }
        }
        catch
        {
            // Ignore root enumeration failures.
        }

        return list.OrderByDescending(r => r.Metadata.CreatedAt).ToList();
    }

    public bool UpdateBackupComment(SettingsBackupRecord record, string? newComment)
    {
        try
        {
            var metaPath = Path.Combine(record.BackupDirectory, "metadata.json");
            if (!File.Exists(metaPath))
            {
                return false;
            }

            record.Metadata.Comment = string.IsNullOrWhiteSpace(newComment) ? null : newComment.Trim();
            File.WriteAllText(metaPath, JsonSerializer.Serialize(record.Metadata, JsonOptions));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool DeleteBackup(SettingsBackupRecord record)
    {
        try
        {
            if (Directory.Exists(record.BackupDirectory))
            {
                Directory.Delete(record.BackupDirectory, recursive: true);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<string> GetExistingSlotConflictsOnCard(
        string driveRoot,
        SettingsBackupRecord backup,
        IReadOnlyCollection<string> selectedSlots)
    {
        var conflicts = new List<string>();
        if (string.IsNullOrWhiteSpace(driveRoot) || !Directory.Exists(driveRoot))
        {
            return conflicts;
        }

        var targetDir = BuildUppercaseTargetDirectory(driveRoot, backup.Metadata.ModelFolder);
        if (!Directory.Exists(targetDir))
        {
            return conflicts;
        }

        var slotSet = new HashSet<string>(selectedSlots, StringComparer.OrdinalIgnoreCase);
        foreach (var file in backup.Metadata.Files)
        {
            if (!slotSet.Contains(file.Slot))
            {
                continue;
            }

            var targetPath = Path.Combine(targetDir, file.FileName.ToUpperInvariant());
            if (File.Exists(targetPath))
            {
                conflicts.Add(file.Slot);
            }
        }

        return conflicts;
    }

    public async Task<RestoreOperationResult> RestoreToCardAsync(
        string driveRoot,
        SettingsBackupRecord backup,
        IReadOnlyCollection<string> selectedSlots,
        bool createPreBackupIfExisting = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(driveRoot) || !Directory.Exists(driveRoot))
        {
            return new RestoreOperationResult { Succeeded = false, ErrorMessage = "SD card drive is not available." };
        }

        var slotSet = new HashSet<string>(selectedSlots, StringComparer.OrdinalIgnoreCase);
        var filesToRestore = backup.Metadata.Files
            .Where(f => slotSet.Contains(f.Slot))
            .OrderBy(f => f.FileName, StringComparer.Ordinal)
            .ToList();

        if (filesToRestore.Count == 0)
        {
            return new RestoreOperationResult { Succeeded = false, ErrorMessage = "No slots selected to restore." };
        }

        bool preBackupCreated = false;
        var modelFolderUpper = backup.Metadata.ModelFolder.ToUpperInvariant();
        var targetDir = BuildUppercaseTargetDirectory(driveRoot, modelFolderUpper);

        try
        {
            // Optional pre-backup of existing settings on card before overwriting
            if (createPreBackupIfExisting && GetExistingSlotConflictsOnCard(driveRoot, backup, selectedSlots).Count > 0)
            {
                var preResult = await BackupFromCardAsync(
                    driveRoot,
                    comment: $"Auto pre-restore backup ({backup.DisplayDate})",
                    isAutoBackup: true,
                    forceEvenIfIdentical: false,
                    specificModelFolder: modelFolderUpper,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                preBackupCreated = preResult.Status == BackupOperationStatus.Created;
            }

            // Ensure strictly UPPERCASE folder hierarchy: PRIVATE\SONY\SETTING\<MODEL_FOLDER>
            EnsureUppercaseDirectoryHierarchy(driveRoot, ["PRIVATE", "SONY", "SETTING", modelFolderUpper]);

            var restoredSlots = new List<string>();
            int verifiedCount = 0;

            foreach (var entry in filesToRestore)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fileNameUpper = entry.FileName.ToUpperInvariant();
                var sourcePath = Path.Combine(backup.BackupDirectory, fileNameUpper);
                if (!File.Exists(sourcePath))
                {
                    return new RestoreOperationResult
                    {
                        Succeeded = false,
                        RestoredSlots = restoredSlots,
                        VerifiedCount = verifiedCount,
                        PreBackupCreated = preBackupCreated,
                        TargetModelPath = targetDir,
                        ErrorMessage = $"Backup file missing: {fileNameUpper}"
                    };
                }

                // Verify local backup integrity before writing to card
                var expectedHashBytes = await FileIntegrityService.ComputeSha256Async(
                    sourcePath,
                    uncached: false,
                    null,
                    cancellationToken).ConfigureAwait(false);
                var expectedHex = FileIntegrityService.ToHexString(expectedHashBytes);

                if (!string.IsNullOrWhiteSpace(entry.Sha256) &&
                    !string.Equals(expectedHex, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new RestoreOperationResult
                    {
                        Succeeded = false,
                        RestoredSlots = restoredSlots,
                        VerifiedCount = verifiedCount,
                        PreBackupCreated = preBackupCreated,
                        TargetModelPath = targetDir,
                        ErrorMessage = $"Local backup file is corrupted (SHA-256 mismatch): {fileNameUpper}"
                    };
                }

                var destPath = Path.Combine(targetDir, fileNameUpper);

                // Atomic write with WriteThrough + Flush(true)
                await FileIntegrityService.CopyFileAtomicAsync(
                    sourcePath,
                    destPath,
                    overwrite: true,
                    computeSha256AndWriteThrough: true,
                    onBytesProgress: null,
                    cancellationToken).ConfigureAwait(false);

                // Mandatory uncached read-back SHA-256 verification from SD card
                var readBackHash = await FileIntegrityService.ComputeSha256Async(
                    destPath,
                    uncached: true,
                    onBytesProgress: null,
                    cancellationToken).ConfigureAwait(false);

                if (!CryptographicOperations.FixedTimeEquals(expectedHashBytes, readBackHash))
                {
                    return new RestoreOperationResult
                    {
                        Succeeded = false,
                        RestoredSlots = restoredSlots,
                        VerifiedCount = verifiedCount,
                        PreBackupCreated = preBackupCreated,
                        TargetModelPath = targetDir,
                        ErrorMessage = $"Read-back SHA-256 verification failed on SD card for {fileNameUpper}."
                    };
                }

                restoredSlots.Add(entry.Slot);
                verifiedCount++;
            }

            return new RestoreOperationResult
            {
                Succeeded = true,
                RestoredSlots = restoredSlots,
                VerifiedCount = verifiedCount,
                PreBackupCreated = preBackupCreated,
                TargetModelPath = targetDir
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new RestoreOperationResult
            {
                Succeeded = false,
                PreBackupCreated = preBackupCreated,
                TargetModelPath = targetDir,
                ErrorMessage = ex.Message
            };
        }
    }

    private static string BuildUppercaseTargetDirectory(string driveRoot, string modelFolder)
    {
        return Path.Combine(driveRoot, "PRIVATE", "SONY", "SETTING", modelFolder.ToUpperInvariant());
    }

    private static void EnsureUppercaseDirectoryHierarchy(string driveRoot, string[] segments)
    {
        string current = driveRoot;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment.ToUpperInvariant());
            if (!Directory.Exists(current))
            {
                Directory.CreateDirectory(current);
            }
        }
    }

    private static bool AreSameSlotSet(
        IReadOnlyList<BackupSlotFileEntry> existing,
        IReadOnlyList<CamproSlotFileInfo> current)
    {
        if (existing.Count != current.Count)
        {
            return false;
        }

        var existingMap = existing.ToDictionary(e => e.FileName.ToUpperInvariant(), e => e.Sha256, StringComparer.OrdinalIgnoreCase);
        foreach (var file in current)
        {
            if (!existingMap.TryGetValue(file.FileName.ToUpperInvariant(), out var hash) ||
                !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void TryDeleteDirectoryQuietly(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}
