namespace SonyZVE10AutoCopy.Models;

public sealed class CamproSlotFileInfo
{
    public required string Slot { get; init; } // "M1".."M4"
    public required string FileName { get; init; } // "CAMPRO01.DAT".."CAMPRO04.DAT"
    public required string FullPath { get; init; }
    public long Size { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public required string Sha256 { get; init; }

    public string ShortSha256 => Sha256.Length >= 12 ? Sha256[..12] : Sha256;
    public string LocalTimeText => LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string SizeText => Size >= 1024 ? $"{Size / 1024.0:0.#} KB" : $"{Size} B";
}

public sealed class DetectedCardSettings
{
    public required string DriveRoot { get; init; }
    public required string VolumeLabel { get; init; }
    public required string VolumeSerial { get; init; }
    public required string ModelFolder { get; init; } // UPPERCASE, e.g. "6300N"
    public required IReadOnlyList<CamproSlotFileInfo> Files { get; init; }

    public string SlotsSummary => string.Join(", ", Files.Select(f => f.Slot));
    public string CardIdentityDisplay => string.IsNullOrWhiteSpace(VolumeSerial)
        ? DriveRoot.TrimEnd('\\')
        : $"{DriveRoot.TrimEnd('\\')} ({(string.IsNullOrWhiteSpace(VolumeLabel) ? "NO NAME" : VolumeLabel)} · {VolumeSerial})";
}

public sealed class BackupSlotFileEntry
{
    public string Slot { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTime LastWriteTimeUtc { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public sealed class SettingsBackupMetadata
{
    public int SchemaVersion { get; set; } = 1;
    public string CameraNote { get; set; } = "Sony ZV-E10 Mark 1";
    public string ModelFolder { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public string? Comment { get; set; }
    public string SourceVolumeLabel { get; set; } = string.Empty;
    public string SourceVolumeSerial { get; set; } = string.Empty;
    public bool IsAutoBackup { get; set; }
    public List<BackupSlotFileEntry> Files { get; set; } = [];
}

public sealed class SettingsBackupRecord
{
    public required string BackupDirectory { get; init; }
    public required SettingsBackupMetadata Metadata { get; init; }

    public string DisplayDate => Metadata.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string SlotsSummary => string.Join(", ", Metadata.Files.Select(f => f.Slot));
    public bool HasComment => !string.IsNullOrWhiteSpace(Metadata.Comment);
    public string CommentPreview => string.IsNullOrWhiteSpace(Metadata.Comment) ? "—" : Metadata.Comment.Trim();
}

public enum BackupOperationStatus
{
    Created,
    SkippedIdentical,
    NoSettingsOnCard,
    Failed
}

public sealed class BackupOperationResult
{
    public BackupOperationStatus Status { get; init; }
    public SettingsBackupRecord? Record { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class RestoreOperationResult
{
    public bool Succeeded { get; init; }
    public List<string> RestoredSlots { get; init; } = [];
    public int VerifiedCount { get; init; }
    public bool PreBackupCreated { get; init; }
    public string? TargetModelPath { get; init; }
    public string? ErrorMessage { get; init; }
}
