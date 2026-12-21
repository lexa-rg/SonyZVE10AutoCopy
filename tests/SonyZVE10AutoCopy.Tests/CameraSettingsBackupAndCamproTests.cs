using System.IO;
using SonyZVE10AutoCopy.Models;
using SonyZVE10AutoCopy.Services;
using SonyZVE10AutoCopy.Services.Campro;
using Xunit;

namespace SonyZVE10AutoCopy.Tests;

public sealed class CameraSettingsBackupAndCamproTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sdCardA;
    private readonly string _sdCardFresh;
    private readonly string _backupRoot;

    public CameraSettingsBackupAndCamproTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"SonyM1M4Test_{Guid.NewGuid():N}");
        _sdCardA = Path.Combine(_tempRoot, "SD_A");
        _sdCardFresh = Path.Combine(_tempRoot, "SD_FRESH");
        _backupRoot = Path.Combine(_tempRoot, "AppBackups");

        Directory.CreateDirectory(_sdCardA);
        Directory.CreateDirectory(_sdCardFresh);
        Directory.CreateDirectory(_backupRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public async Task BackupAndRestore_DetectsDynamicModelFolder_PreservesUppercase_VerifiesSha256()
    {
        var modelDir = Path.Combine(_sdCardA, "PRIVATE", "SONY", "SETTING", "6300N");
        Directory.CreateDirectory(modelDir);

        var m1 = new byte[] { 0x01, 0x02, 0x03, 0x04, 0xAA, 0xBB, 0xCC, 0xDD };
        var m2 = new byte[] { 0x11, 0x22, 0x33, 0x44, 0xEE, 0xFF, 0x00, 0x12 };
        var m4 = new byte[] { 0x99, 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22 };
        File.WriteAllBytes(Path.Combine(modelDir, "CAMPRO01.DAT"), m1);
        File.WriteAllBytes(Path.Combine(modelDir, "CAMPRO02.DAT"), m2);
        File.WriteAllBytes(Path.Combine(modelDir, "CAMPRO04.DAT"), m4);

        var svc = new CameraSettingsBackupService(_backupRoot);

        // 1. Scan card dynamically
        var scanned = svc.ScanCard(_sdCardA);
        Assert.Single(scanned);
        Assert.Equal("6300N", scanned[0].ModelFolder);
        Assert.Equal(["M1", "M2", "M4"], scanned[0].Files.Select(f => f.Slot).ToArray());

        // 2. Backup without comment (optional comment!)
        var b1 = await svc.BackupFromCardAsync(_sdCardA, comment: null);
        Assert.Equal(BackupOperationStatus.Created, b1.Status);
        Assert.NotNull(b1.Record);
        Assert.Null(b1.Record!.Metadata.Comment);

        // 3. Duplicate without comment is skipped
        var bDup = await svc.BackupFromCardAsync(_sdCardA, comment: "   ");
        Assert.Equal(BackupOperationStatus.SkippedIdentical, bDup.Status);

        // 4. Same settings WITH explicit user comment creates labeled snapshot
        var bLabeled = await svc.BackupFromCardAsync(_sdCardA, comment: "4K 24p HLG3 + Catalyst");
        Assert.Equal(BackupOperationStatus.Created, bLabeled.Status);
        Assert.Equal("4K 24p HLG3 + Catalyst", bLabeled.Record!.Metadata.Comment);
        Assert.Equal(2, svc.ListBackups().Count);

        // 5. Restore selectively (M1 and M4 only) to freshly formatted card (no PRIVATE folder yet)
        var restoreResult = await svc.RestoreToCardAsync(
            _sdCardFresh,
            bLabeled.Record!,
            selectedSlots: ["M1", "M4"],
            createPreBackupIfExisting: true);

        Assert.True(restoreResult.Succeeded);
        Assert.Equal(2, restoreResult.VerifiedCount);
        Assert.False(restoreResult.PreBackupCreated);
        Assert.Equal(["M1", "M4"], restoreResult.RestoredSlots);

        var restoredDir = Path.Combine(_sdCardFresh, "PRIVATE", "SONY", "SETTING", "6300N");
        Assert.True(Directory.Exists(restoredDir));
        Assert.Equal(m1, File.ReadAllBytes(Path.Combine(restoredDir, "CAMPRO01.DAT")));
        Assert.False(File.Exists(Path.Combine(restoredDir, "CAMPRO02.DAT")));
        Assert.Equal(m4, File.ReadAllBytes(Path.Combine(restoredDir, "CAMPRO04.DAT")));

        // 6. Overwrite on card with modified M1 triggers automatic pre-backup
        var modifiedM1 = new byte[] { 0x01, 0x02, 0xFF, 0x04, 0xAA, 0xBB, 0xCC, 0xDD };
        File.WriteAllBytes(Path.Combine(restoredDir, "CAMPRO01.DAT"), modifiedM1);
        var conflicts = svc.GetExistingSlotConflictsOnCard(_sdCardFresh, bLabeled.Record!, ["M1"]);
        Assert.Equal(["M1"], conflicts);

        var restoreOverwrite = await svc.RestoreToCardAsync(
            _sdCardFresh,
            bLabeled.Record!,
            selectedSlots: ["M1"],
            createPreBackupIfExisting: true);

        Assert.True(restoreOverwrite.Succeeded);
        Assert.True(restoreOverwrite.PreBackupCreated);
        Assert.Equal(m1, File.ReadAllBytes(Path.Combine(restoredDir, "CAMPRO01.DAT")));
        Assert.Equal(3, svc.ListBackups().Count);

        // 7. Edit comment & Delete backup
        Assert.True(svc.UpdateBackupComment(b1.Record!, "Updated Note"));
        var reloaded = svc.ListBackups().First(r => r.BackupDirectory == b1.Record!.BackupDirectory);
        Assert.Equal("Updated Note", reloaded.Metadata.Comment);

        Assert.True(svc.DeleteBackup(b1.Record!));
        Assert.Equal(2, svc.ListBackups().Count);
    }

    [Fact]
    public void CamproParser_DetectsByteDiffsAndDecodesMappedOffsets()
    {
        var fileA = Path.Combine(_tempRoot, "CAMPRO01_A.DAT");
        var fileB = Path.Combine(_tempRoot, "CAMPRO01_B.DAT");
        File.WriteAllBytes(fileA, [0x10, 0x00, 0x04, 0x20, 0x55, 0x66]);
        File.WriteAllBytes(fileB, [0x10, 0x00, 0x08, 0x20, 0x55, 0x77]);

        var map = new CamproOffsetMap
        {
            Fields =
            [
                new CamproFieldDefinition
                {
                    Name = "PictureProfile",
                    Offset = 2,
                    Length = 1,
                    DataType = "uint8",
                    Description = "Test mapped offset",
                    ValueMap = new Dictionary<string, string> { ["04"] = "PP4", ["08"] = "PP8" }
                }
            ]
        };

        var parser = new CamproParser(map);
        var inspection = parser.InspectFile(fileA);
        Assert.Equal(6, inspection.Size);
        Assert.Single(inspection.DecodedFields);
        Assert.Equal("PictureProfile", inspection.DecodedFields[0].Name);
        Assert.Equal("PP4 (04)", inspection.DecodedFields[0].DecodedValue);
        Assert.Contains("0000:", inspection.HeaderHexPreview);

        var diff = parser.CompareFiles("M1", fileA, fileB);
        Assert.False(diff.IsIdentical);
        Assert.Equal(2, diff.Differences.Count);
        Assert.Equal(2, diff.Differences[0].Offset);
        Assert.Equal("PictureProfile", diff.Differences[0].KnownFieldName);
        Assert.Equal("04", diff.Differences[0].ValueAHex);
        Assert.Equal("08", diff.Differences[0].ValueBHex);
        Assert.Equal(5, diff.Differences[1].Offset);
        Assert.Null(diff.Differences[1].KnownFieldName);
    }
}
