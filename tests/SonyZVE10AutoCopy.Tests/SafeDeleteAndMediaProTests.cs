using System.IO;
using System.Text;
using SonyZVE10AutoCopy.Models;
using SonyZVE10AutoCopy.Services;
using Xunit;

namespace SonyZVE10AutoCopy.Tests;

public sealed class SafeDeleteAndMediaProTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sdRoot;
    private readonly string _targetRoot;
    private readonly string _backupRoot;

    public SafeDeleteAndMediaProTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"SonyAutoCopyTest_{Guid.NewGuid():N}");
        _sdRoot = Path.Combine(_tempRoot, "SD");
        _targetRoot = Path.Combine(_tempRoot, "Target");
        _backupRoot = Path.Combine(_tempRoot, "Backups");
        Directory.CreateDirectory(_sdRoot);
        Directory.CreateDirectory(_targetRoot);
        Directory.CreateDirectory(_backupRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                foreach (var file in Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public async Task VerifiedCopyAndDelete_DeletesVerifiedMedia_Sidecars_AndUpdatesSpacePaddedMediaPro()
    {
        // Arrange simulated Sony SD card
        var dcim = Path.Combine(_sdRoot, "DCIM", "100MSDCF");
        var clipDir = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "CLIP");
        var thmbnlDir = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "THMBNL");
        var subDir = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "SUB");
        Directory.CreateDirectory(dcim);
        Directory.CreateDirectory(clipDir);
        Directory.CreateDirectory(thmbnlDir);
        Directory.CreateDirectory(subDir);

        var jpgBytes = Encoding.UTF8.GetBytes("FAKE-JPEG-DATA-" + new string('A', 8192));
        var arwBytes = Encoding.UTF8.GetBytes("FAKE-ARW-DATA-" + new string('B', 12288));
        var mp4Bytes = Encoding.UTF8.GetBytes("FAKE-MP4-DATA-" + new string('C', 16384));
        var xmlBytes = Encoding.UTF8.GetBytes("<NonRealTimeMeta><CreationDate value=\"2026-12-21T12:00:00+01:00\"/></NonRealTimeMeta>");

        File.WriteAllBytes(Path.Combine(dcim, "DSC00001.JPG"), jpgBytes);
        File.WriteAllBytes(Path.Combine(dcim, "DSC00001.ARW"), arwBytes);
        File.WriteAllBytes(Path.Combine(clipDir, "C0001.MP4"), mp4Bytes);
        File.WriteAllBytes(Path.Combine(clipDir, "C0001M01.XML"), xmlBytes);
        File.WriteAllBytes(Path.Combine(thmbnlDir, "C0001T01.JPG"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(subDir, "C0001S03.MP4"), [5, 6, 7, 8]);

        // Space-padded fixed-size MEDIAPRO.XML (just like Sony cameras write)
        string rawMediaPro =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<MediaProfile xmlns=\"urn:schemas-professionalDisc:mediaprofile:ver.1.00\" createdAt=\"2026-12-20T10:00:00+01:00\">\n" +
            "\t<Contents>\n" +
            "\t\t<Material uri=\"./CLIP/C0001.MP4\" type=\"MP4\">\n" +
            "\t\t\t<Component uri=\"./CLIP/C0001M01.XML\"/>\n" +
            "\t\t</Material>\n" +
            "\t</Contents>\n" +
            "</MediaProfile>";
        int fixedSize = 2048;
        var paddedMediaPro = rawMediaPro + new string(' ', fixedSize - rawMediaPro.Length - 1) + "\n";
        var mediaProPath = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "MEDIAPRO.XML");
        File.WriteAllBytes(mediaProPath, Encoding.UTF8.GetBytes(paddedMediaPro));

        var mediaProService = new SonyMediaProService(Path.Combine(_backupRoot, "mediapro"));
        var service = new FileCopyService(mediaProService);

        var settings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = true,
            PhotoCopyRaw = true,
            PhotoCopyJpgHeif = true,
            PhotoOrganizeByDate = false,
            VideoEnabled = true,
            VideoCopyMp4 = true,
            VideoCopyXml = true,
            VideoOrganizeByDate = false,
            DeleteAfterCopy = true,
            DeleteOrphanXmlAndSidecars = true,
            SkipProtectedFiles = true
        };

        // Act
        var report = await service.CopyAsync(_sdRoot, settings, null, CancellationToken.None);

        // Assert
        Assert.Equal(CopyRunStatus.Completed, report.Status);
        Assert.Equal(4, report.TotalCopied);
        Assert.Equal(0, report.Errors);
        Assert.Equal(0, report.DeleteErrors);
        Assert.True(report.MediaProUpdated);

        // All copied files exist on target with exact bytes
        Assert.Equal(jpgBytes, File.ReadAllBytes(Path.Combine(_targetRoot, "Fotografije", "100MSDCF", "DSC00001.JPG")));
        Assert.Equal(arwBytes, File.ReadAllBytes(Path.Combine(_targetRoot, "Fotografije", "100MSDCF", "DSC00001.ARW")));
        Assert.Equal(mp4Bytes, File.ReadAllBytes(Path.Combine(_targetRoot, "Video", "C0001.MP4")));
        Assert.Equal(xmlBytes, File.ReadAllBytes(Path.Combine(_targetRoot, "Video", "C0001M01.XML")));

        // All source media & sidecars removed from SD
        Assert.False(File.Exists(Path.Combine(dcim, "DSC00001.JPG")));
        Assert.False(File.Exists(Path.Combine(dcim, "DSC00001.ARW")));
        Assert.False(File.Exists(Path.Combine(clipDir, "C0001.MP4")));
        Assert.False(File.Exists(Path.Combine(clipDir, "C0001M01.XML")));
        Assert.False(File.Exists(Path.Combine(thmbnlDir, "C0001T01.JPG")));
        Assert.False(File.Exists(Path.Combine(subDir, "C0001S03.MP4")));

        // MEDIAPRO.XML kept exact fixed file size, removed <Material>, and created backup
        var updatedMediaProBytes = File.ReadAllBytes(mediaProPath);
        Assert.Equal(fixedSize, updatedMediaProBytes.Length);
        var updatedText = Encoding.UTF8.GetString(updatedMediaProBytes);
        Assert.DoesNotContain("C0001.MP4", updatedText);
        Assert.Contains("</MediaProfile>", updatedText);
        Assert.Single(Directory.GetFiles(Path.Combine(_backupRoot, "mediapro"), "MEDIAPRO_*.XML"));
    }

    [Fact]
    public async Task DeleteAlreadyOnTarget_DeletesOnlyWhenSha256Matches_NeverOnHashCollision()
    {
        var dcim = Path.Combine(_sdRoot, "DCIM", "100MSDCF");
        var destPhotoDir = Path.Combine(_targetRoot, "Fotografije", "100MSDCF");
        Directory.CreateDirectory(dcim);
        Directory.CreateDirectory(destPhotoDir);

        var sameBytes = Encoding.UTF8.GetBytes("IDENTICAL-PHOTO-CONTENT-123456");
        var cardCollisionBytes = Encoding.UTF8.GetBytes("CARD-NEW-PHOTO-CONTENT-ABCDEF");
        var diskCollisionBytes = Encoding.UTF8.GetBytes("DISK-OLD-PHOTO-CONTENT-999999");

        File.WriteAllBytes(Path.Combine(dcim, "DSC00010.JPG"), sameBytes);
        File.WriteAllBytes(Path.Combine(destPhotoDir, "DSC00010.JPG"), sameBytes);

        // Same filename AND same byte length, but DIFFERENT content!
        Assert.Equal(cardCollisionBytes.Length, diskCollisionBytes.Length);
        File.WriteAllBytes(Path.Combine(dcim, "DSC00011.JPG"), cardCollisionBytes);
        File.WriteAllBytes(Path.Combine(destPhotoDir, "DSC00011.JPG"), diskCollisionBytes);

        var service = new FileCopyService(new SonyMediaProService(Path.Combine(_backupRoot, "mediapro")));
        var settings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = true,
            PhotoCopyRaw = false,
            PhotoCopyJpgHeif = true,
            PhotoOrganizeByDate = false,
            PhotoOverwrite = false,
            VideoEnabled = false,
            DeleteAfterCopy = true,
            DeleteAlreadyOnTarget = true
        };

        var report = await service.CopyAsync(_sdRoot, settings, null, CancellationToken.None);

        Assert.Equal(CopyRunStatus.Completed, report.Status);
        Assert.Equal(2, report.Skipped);
        Assert.Equal(1, report.DeletedPrimaryCount);
        Assert.Equal(1, report.HashMismatchSkippedDeleteCount);

        // Identical duplicate deleted from SD
        Assert.False(File.Exists(Path.Combine(dcim, "DSC00010.JPG")));
        // Collision file MUST remain intact on SD card!
        Assert.True(File.Exists(Path.Combine(dcim, "DSC00011.JPG")));
        Assert.Equal(cardCollisionBytes, File.ReadAllBytes(Path.Combine(dcim, "DSC00011.JPG")));
    }

    [Fact]
    public async Task OrphanXml_DeletedWithMp4WhenXmlCopyOff_AndPreExistingOrphansCleaned_NeverDeletedWhenMp4Stays()
    {
        var clipDir = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "CLIP");
        var thmbnlDir = Path.Combine(_sdRoot, "PRIVATE", "M4ROOT", "THMBNL");
        Directory.CreateDirectory(clipDir);
        Directory.CreateDirectory(thmbnlDir);

        // Clip 1: MP4 + XML
        File.WriteAllBytes(Path.Combine(clipDir, "C0001.MP4"), Encoding.UTF8.GetBytes("VIDEO-1"));
        File.WriteAllBytes(Path.Combine(clipDir, "C0001M01.XML"), Encoding.UTF8.GetBytes("<Meta1/>"));
        File.WriteAllBytes(Path.Combine(thmbnlDir, "C0001T01.JPG"), [9, 9]);

        // Pre-existing orphan XML (no C0099.MP4 exists!)
        File.WriteAllBytes(Path.Combine(clipDir, "C0099M01.XML"), Encoding.UTF8.GetBytes("<OrphanMeta/>"));

        var service = new FileCopyService(new SonyMediaProService(Path.Combine(_backupRoot, "mediapro")));

        // Scenario 1: VideoCopyMp4 = false, VideoCopyXml = true -> C0001M01.XML must NOT be deleted while C0001.MP4 remains
        var xmlOnlySettings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = false,
            VideoEnabled = true,
            VideoCopyMp4 = false,
            VideoCopyXml = true,
            VideoOrganizeByDate = false,
            DeleteAfterCopy = true,
            DeleteOrphanXmlAndSidecars = true
        };

        var r1 = await service.CopyAsync(_sdRoot, xmlOnlySettings, null, CancellationToken.None);
        Assert.Equal(CopyRunStatus.Completed, r1.Status);
        Assert.True(File.Exists(Path.Combine(clipDir, "C0001.MP4")));
        Assert.True(File.Exists(Path.Combine(clipDir, "C0001M01.XML"))); // Protected because MP4 still exists
        Assert.False(File.Exists(Path.Combine(clipDir, "C0099M01.XML"))); // Orphan XML was copied, verified, and cleaned!

        // Scenario 2: Re-create orphan XML, now VideoCopyMp4 = true, VideoCopyXml = false
        File.WriteAllBytes(Path.Combine(clipDir, "C0098M01.XML"), Encoding.UTF8.GetBytes("<Orphan2/>"));
        var mp4OnlySettings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = false,
            VideoEnabled = true,
            VideoCopyMp4 = true,
            VideoCopyXml = false,
            VideoOrganizeByDate = false,
            DeleteAfterCopy = true,
            DeleteOrphanXmlAndSidecars = true
        };

        var r2 = await service.CopyAsync(_sdRoot, mp4OnlySettings, null, CancellationToken.None);
        Assert.Equal(CopyRunStatus.Completed, r2.Status);
        Assert.False(File.Exists(Path.Combine(clipDir, "C0001.MP4")));
        Assert.False(File.Exists(Path.Combine(clipDir, "C0001M01.XML"))); // Deleted alongside MP4!
        Assert.False(File.Exists(Path.Combine(thmbnlDir, "C0001T01.JPG"))); // Deleted alongside MP4!
        Assert.False(File.Exists(Path.Combine(clipDir, "C0098M01.XML"))); // Pre-existing orphan cleaned!
        Assert.Equal(1, r2.DeletedOrphanXmlCount);
    }

    [Fact]
    public async Task ProtectedReadOnlyFiles_ArePreservedWhenSkipProtectedFilesIsEnabled()
    {
        var dcim = Path.Combine(_sdRoot, "DCIM", "100MSDCF");
        Directory.CreateDirectory(dcim);

        var protectedPath = Path.Combine(dcim, "DSC00050.JPG");
        var normalPath = Path.Combine(dcim, "DSC00051.JPG");
        File.WriteAllBytes(protectedPath, Encoding.UTF8.GetBytes("IMPORTANT-PROTECTED-SHOT"));
        File.WriteAllBytes(normalPath, Encoding.UTF8.GetBytes("NORMAL-SHOT"));
        File.SetAttributes(protectedPath, FileAttributes.ReadOnly);

        var service = new FileCopyService(new SonyMediaProService(Path.Combine(_backupRoot, "mediapro")));
        var settings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = true,
            PhotoCopyRaw = false,
            PhotoCopyJpgHeif = true,
            PhotoOrganizeByDate = false,
            VideoEnabled = false,
            DeleteAfterCopy = true,
            SkipProtectedFiles = true
        };

        var report = await service.CopyAsync(_sdRoot, settings, null, CancellationToken.None);

        Assert.Equal(CopyRunStatus.Completed, report.Status);
        Assert.Equal(2, report.TotalCopied);
        Assert.Equal(1, report.DeletedPrimaryCount);
        Assert.Equal(1, report.ProtectedSkippedDeleteCount);
        Assert.True(File.Exists(protectedPath));
        Assert.False(File.Exists(normalPath));
    }

    [Fact]
    public async Task AutoBackupHook_RunsBeforeFirstDelete_WhenEnabled()
    {
        var dcim = Path.Combine(_sdRoot, "DCIM", "100MSDCF");
        var settingDir = Path.Combine(_sdRoot, "PRIVATE", "SONY", "SETTING", "6300N");
        Directory.CreateDirectory(dcim);
        Directory.CreateDirectory(settingDir);

        File.WriteAllBytes(Path.Combine(dcim, "DSC00100.JPG"), Encoding.UTF8.GetBytes("PHOTO-DATA"));
        File.WriteAllBytes(Path.Combine(settingDir, "CAMPRO01.DAT"), [0x10, 0x20, 0x30, 0x40]);

        var backupService = new CameraSettingsBackupService(Path.Combine(_backupRoot, "settings"));
        var service = new FileCopyService(new SonyMediaProService(Path.Combine(_backupRoot, "mediapro")));
        var settings = new AppSettings
        {
            TargetFolder = _targetRoot,
            PhotoEnabled = true,
            PhotoCopyJpgHeif = true,
            PhotoCopyRaw = false,
            PhotoOrganizeByDate = false,
            VideoEnabled = false,
            DeleteAfterCopy = true,
            AutoBackupSettingsBeforeDelete = true
        };

        var report = await service.CopyAsync(
            _sdRoot,
            settings,
            null,
            CancellationToken.None,
            preDeleteBackupAction: async (drive, ct) =>
            {
                var res = await backupService.BackupFromCardAsync(drive, isAutoBackup: true, cancellationToken: ct);
                return res.Status == BackupOperationStatus.Created;
            });

        Assert.True(report.AutoBackupCreated);
        Assert.Single(backupService.ListBackups());
        Assert.True(backupService.ListBackups()[0].Metadata.IsAutoBackup);
    }
}
