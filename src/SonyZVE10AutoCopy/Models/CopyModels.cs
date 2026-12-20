namespace SonyZVE10AutoCopy.Models;

public sealed record CopyProgressInfo(
    string CurrentFileName,
    double Percentage,
    int ProcessedFiles,
    int TotalFiles);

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
    public string? LastErrorMessage { get; set; }
}
