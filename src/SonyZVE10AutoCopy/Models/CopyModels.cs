namespace SonyZVE10AutoCopy.Models;

public enum CopyPhase
{
    Copying,
    Verifying,
    Deleting,
    BackingUpSettings
}

public sealed record CopyProgressInfo(
    string CurrentFileName,
    double Percentage,
    int ProcessedFiles,
    int TotalFiles,
    CopyPhase Phase = CopyPhase.Copying);

public enum CopyRunStatus
{
    Idle,
    Running,
    Completed,
    CompletedWithErrors,
    Cancelled,
    Error,
    NothingToCopy
}

public sealed class CopyReport
{
    public CopyRunStatus Status { get; set; } = CopyRunStatus.Idle;
    public int TotalCopied { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public int PhotoRaw { get; set; }
    public int PhotoJpgHeif { get; set; }
    public int PhotoTotal => PhotoRaw + PhotoJpgHeif;
    public int VideoCount { get; set; }
    public int XmlCount { get; set; }

    // Safe delete statistics
    public bool DeleteWasEnabled { get; set; }
    public int DeletedPrimaryCount { get; set; }
    public int DeletedSidecarCount { get; set; }
    public int DeletedOrphanXmlCount { get; set; }
    public int ProtectedSkippedDeleteCount { get; set; }
    public int HashMismatchSkippedDeleteCount { get; set; }
    public int DeleteErrors { get; set; }
    public bool MediaProUpdated { get; set; }
    public bool AutoBackupCreated { get; set; }
    public bool WriteProtectedCardError { get; set; }
    public int TotalDeleted => DeletedPrimaryCount + DeletedSidecarCount + DeletedOrphanXmlCount;

    public string? LastErrorMessage { get; set; }
}
