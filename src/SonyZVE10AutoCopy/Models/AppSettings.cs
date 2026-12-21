namespace SonyZVE10AutoCopy.Models;

public sealed class AppSettings
{
    public string Language { get; set; } = "sr";
    public string TargetFolder { get; set; } = GetDefaultTargetFolder();
    public bool AutoDetectPaused { get; set; } = false;

    // Foto (DCIM)
    public bool PhotoEnabled { get; set; } = true;
    public bool PhotoCopyRaw { get; set; } = true;
    public bool PhotoCopyJpgHeif { get; set; } = true;
    public bool PhotoOrganizeByDate { get; set; } = true;
    public bool PhotoOverwrite { get; set; } = false;

    // Video (CLIP)
    public bool VideoEnabled { get; set; } = true;
    public bool VideoCopyMp4 { get; set; } = true;
    public bool VideoCopyXml { get; set; } = true;
    public bool VideoOrganizeByDate { get; set; } = true;
    public bool VideoOverwrite { get; set; } = false;

    // Delete from SD card after verified copy (Option B)
    public bool DeleteAfterCopy { get; set; } = false;
    public bool DeleteAlreadyOnTarget { get; set; } = false;
    public bool DeleteOrphanXmlAndSidecars { get; set; } = true;
    public bool SkipProtectedFiles { get; set; } = true;
    public bool AutoBackupSettingsBeforeDelete { get; set; } = true;

    public static string GetDefaultTargetFolder()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return System.IO.Path.Combine(docs, "Sony_ZV-E10");
    }
}
