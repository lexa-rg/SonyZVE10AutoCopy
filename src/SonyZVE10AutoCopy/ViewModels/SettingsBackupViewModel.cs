using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using SonyZVE10AutoCopy.Localization;
using SonyZVE10AutoCopy.Models;
using SonyZVE10AutoCopy.Services;
using SonyZVE10AutoCopy.Services.Campro;

namespace SonyZVE10AutoCopy.ViewModels;

public sealed class SettingsBackupViewModel : INotifyPropertyChanged
{
    private readonly CameraSettingsBackupService _backupService;
    private readonly ICamproParser _camproParser;
    private readonly Func<string?> _getDetectedDrive;

    private string? _driveRoot;
    private DetectedCardSettings? _detectedSettings;
    private SettingsBackupRecord? _selectedBackup;
    private string _newBackupComment = string.Empty;
    private bool _isBusy;
    private bool _preBackupBeforeOverwrite = true;
    private bool _restoreM1;
    private bool _restoreM2;
    private bool _restoreM3;
    private bool _restoreM4;
    private bool _hasSlotM1;
    private bool _hasSlotM2;
    private bool _hasSlotM3;
    private bool _hasSlotM4;
    private string _statusMessage = string.Empty;
    private ReportVisualState _statusState = ReportVisualState.Neutral;
    private string _diffOutputText = string.Empty;
    private bool _isDiffVisible;

    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalizationService Loc { get; }
    public ObservableCollection<CamproSlotFileInfo> CardSlotFiles { get; } = [];
    public ObservableCollection<SettingsBackupRecord> Backups { get; } = [];

    public SettingsBackupViewModel(
        LocalizationService loc,
        CameraSettingsBackupService backupService,
        ICamproParser camproParser,
        Func<string?> getDetectedDrive)
    {
        Loc = loc;
        _backupService = backupService;
        _camproParser = camproParser;
        _getDetectedDrive = getDetectedDrive;

        RefreshAll();
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotBusy));
            OnPropertyChanged(nameof(CanBackup));
            OnPropertyChanged(nameof(CanRestore));
        }
    }

    public bool IsNotBusy => !IsBusy;

    public bool HasCard => !string.IsNullOrWhiteSpace(_driveRoot) && Directory.Exists(_driveRoot);

    public bool HasDetectedSettings => _detectedSettings is not null && _detectedSettings.Files.Count > 0;

    public bool ShowNoCardMessage => !HasCard;

    public bool ShowNoSettingsOnCardMessage => HasCard && !HasDetectedSettings;

    public string CardStatusText
    {
        get
        {
            if (!HasCard)
            {
                return Loc["M1M4NoCard"];
            }

            if (_detectedSettings is not null)
            {
                return _detectedSettings.CardIdentityDisplay;
            }

            var vol = FileIntegrityService.GetVolumeIdentity(_driveRoot!);
            return string.IsNullOrWhiteSpace(vol.SerialHex)
                ? _driveRoot!.TrimEnd('\\')
                : $"{_driveRoot!.TrimEnd('\\')} ({(string.IsNullOrWhiteSpace(vol.Label) ? "NO NAME" : vol.Label)} · {vol.SerialHex})";
        }
    }

    public string ModelFolderText =>
        _detectedSettings is null
            ? string.Empty
            : Loc.Format("M1M4ModelFolderFormat", _detectedSettings.ModelFolder);

    public string NewBackupComment
    {
        get => _newBackupComment;
        set
        {
            if (string.Equals(_newBackupComment, value, StringComparison.Ordinal)) return;
            _newBackupComment = value;
            OnPropertyChanged();
        }
    }

    public SettingsBackupRecord? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (ReferenceEquals(_selectedBackup, value)) return;
            _selectedBackup = value;
            SyncSlotSelectionFromSelectedBackup();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedBackup));
            OnPropertyChanged(nameof(CanRestore));
        }
    }

    public bool HasSelectedBackup => _selectedBackup is not null;
    public bool HasBackups => Backups.Count > 0;
    public bool ShowNoBackupsMessage => Backups.Count == 0;

    public bool CanBackup => HasDetectedSettings && !IsBusy;

    public bool CanRestore =>
        HasCard &&
        HasSelectedBackup &&
        !IsBusy &&
        GetSelectedSlots().Count > 0;

    public bool PreBackupBeforeOverwrite
    {
        get => _preBackupBeforeOverwrite;
        set
        {
            if (_preBackupBeforeOverwrite == value) return;
            _preBackupBeforeOverwrite = value;
            OnPropertyChanged();
        }
    }

    public bool HasSlotM1 { get => _hasSlotM1; private set { _hasSlotM1 = value; OnPropertyChanged(); } }
    public bool HasSlotM2 { get => _hasSlotM2; private set { _hasSlotM2 = value; OnPropertyChanged(); } }
    public bool HasSlotM3 { get => _hasSlotM3; private set { _hasSlotM3 = value; OnPropertyChanged(); } }
    public bool HasSlotM4 { get => _hasSlotM4; private set { _hasSlotM4 = value; OnPropertyChanged(); } }

    public bool RestoreM1 { get => _restoreM1; set { _restoreM1 = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanRestore)); } }
    public bool RestoreM2 { get => _restoreM2; set { _restoreM2 = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanRestore)); } }
    public bool RestoreM3 { get => _restoreM3; set { _restoreM3 = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanRestore)); } }
    public bool RestoreM4 { get => _restoreM4; set { _restoreM4 = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanRestore)); } }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            _statusMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatusMessage));
        }
    }

    public bool HasStatusMessage => !string.IsNullOrEmpty(_statusMessage);

    public ReportVisualState StatusState
    {
        get => _statusState;
        private set
        {
            _statusState = value;
            OnPropertyChanged();
        }
    }

    public bool IsDiffVisible
    {
        get => _isDiffVisible;
        set
        {
            if (_isDiffVisible == value) return;
            _isDiffVisible = value;
            OnPropertyChanged();
        }
    }

    public string DiffOutputText
    {
        get => _diffOutputText;
        private set
        {
            _diffOutputText = value;
            OnPropertyChanged();
        }
    }

    public void RefreshAll()
    {
        _driveRoot = _getDetectedDrive() ?? SonyCardDetector.FindFirstSonyCard();

        CardSlotFiles.Clear();
        _detectedSettings = null;
        if (HasCard)
        {
            var found = _backupService.ScanCard(_driveRoot!);
            if (found.Count > 0)
            {
                _detectedSettings = found[0];
                foreach (var file in _detectedSettings.Files)
                {
                    CardSlotFiles.Add(file);
                }
            }
        }

        var prevSelectedDir = _selectedBackup?.BackupDirectory;
        Backups.Clear();
        foreach (var item in _backupService.ListBackups())
        {
            Backups.Add(item);
        }

        SelectedBackup = Backups.FirstOrDefault(b =>
            prevSelectedDir is not null &&
            string.Equals(b.BackupDirectory, prevSelectedDir, StringComparison.OrdinalIgnoreCase))
            ?? Backups.FirstOrDefault();

        OnPropertyChanged(nameof(HasCard));
        OnPropertyChanged(nameof(HasDetectedSettings));
        OnPropertyChanged(nameof(ShowNoCardMessage));
        OnPropertyChanged(nameof(ShowNoSettingsOnCardMessage));
        OnPropertyChanged(nameof(CardStatusText));
        OnPropertyChanged(nameof(ModelFolderText));
        OnPropertyChanged(nameof(HasBackups));
        OnPropertyChanged(nameof(ShowNoBackupsMessage));
        OnPropertyChanged(nameof(CanBackup));
        OnPropertyChanged(nameof(CanRestore));
    }

    public async Task BackupNowAsync()
    {
        if (!CanBackup || string.IsNullOrWhiteSpace(_driveRoot))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _backupService.BackupFromCardAsync(
                _driveRoot,
                comment: NewBackupComment,
                isAutoBackup: false,
                forceEvenIfIdentical: false,
                specificModelFolder: _detectedSettings?.ModelFolder);

            switch (result.Status)
            {
                case BackupOperationStatus.Created when result.Record is not null:
                    NewBackupComment = string.Empty;
                    RefreshAll();
                    SelectedBackup = Backups.FirstOrDefault(b =>
                        string.Equals(b.BackupDirectory, result.Record.BackupDirectory, StringComparison.OrdinalIgnoreCase));
                    SetStatus(
                        Loc.Format("M1M4StatusBackupCreatedFormat", result.Record.Metadata.ModelFolder, result.Record.SlotsSummary),
                        ReportVisualState.Success);
                    break;
                case BackupOperationStatus.SkippedIdentical:
                    SetStatus(Loc["M1M4StatusBackupIdentical"], ReportVisualState.Warning);
                    break;
                case BackupOperationStatus.NoSettingsOnCard:
                    SetStatus(Loc["M1M4StatusBackupNone"], ReportVisualState.Warning);
                    break;
                default:
                    SetStatus(Loc.Format("M1M4StatusBackupFailedFormat", result.ErrorMessage ?? "Unknown error"), ReportVisualState.Error);
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public IReadOnlyList<string> GetSelectedSlots()
    {
        var list = new List<string>();
        if (HasSlotM1 && RestoreM1) list.Add("M1");
        if (HasSlotM2 && RestoreM2) list.Add("M2");
        if (HasSlotM3 && RestoreM3) list.Add("M3");
        if (HasSlotM4 && RestoreM4) list.Add("M4");
        return list;
    }

    public IReadOnlyList<string> CheckOverwriteConflicts()
    {
        if (!HasCard || SelectedBackup is null)
        {
            return [];
        }

        return _backupService.GetExistingSlotConflictsOnCard(_driveRoot!, SelectedBackup, GetSelectedSlots());
    }

    public async Task RestoreSelectedAsync()
    {
        if (!CanRestore || SelectedBackup is null || string.IsNullOrWhiteSpace(_driveRoot))
        {
            return;
        }

        var slots = GetSelectedSlots();
        IsBusy = true;
        try
        {
            var result = await _backupService.RestoreToCardAsync(
                _driveRoot,
                SelectedBackup,
                slots,
                createPreBackupIfExisting: PreBackupBeforeOverwrite);

            RefreshAll();

            if (result.Succeeded)
            {
                var slotList = string.Join(", ", result.RestoredSlots);
                var key = result.PreBackupCreated
                    ? "M1M4StatusRestoreSuccessWithPreFormat"
                    : "M1M4StatusRestoreSuccessFormat";
                SetStatus(Loc.Format(key, slotList, result.TargetModelPath ?? string.Empty), ReportVisualState.Success);
            }
            else
            {
                SetStatus(Loc.Format("M1M4StatusRestoreFailedFormat", result.ErrorMessage ?? "Unknown error"), ReportVisualState.Error);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void UpdateSelectedComment(string? newComment)
    {
        if (SelectedBackup is null) return;
        if (_backupService.UpdateBackupComment(SelectedBackup, newComment))
        {
            var dir = SelectedBackup.BackupDirectory;
            RefreshAll();
            SelectedBackup = Backups.FirstOrDefault(b => string.Equals(b.BackupDirectory, dir, StringComparison.OrdinalIgnoreCase));
            SetStatus(Loc["M1M4StatusCommentUpdated"], ReportVisualState.Success);
        }
    }

    public void DeleteSelectedBackup()
    {
        if (SelectedBackup is null) return;
        if (_backupService.DeleteBackup(SelectedBackup))
        {
            RefreshAll();
            SetStatus(Loc["M1M4StatusBackupDeleted"], ReportVisualState.Neutral);
        }
    }

    public void BuildDiffPreview()
    {
        if (SelectedBackup is null)
        {
            return;
        }

        var sb = new StringBuilder();
        bool comparedAny = false;

        // Prefer comparing selected backup against current SD card; if no card settings, compare against next backup in list
        if (HasDetectedSettings && _detectedSettings is not null)
        {
            sb.AppendLine($"=== {Loc["M1M4DiffVsCard"]} ({SelectedBackup.DisplayDate} vs SD {_detectedSettings.ModelFolder}) ===");
            foreach (var backupFile in SelectedBackup.Metadata.Files)
            {
                var cardFile = _detectedSettings.Files.FirstOrDefault(f =>
                    f.FileName.Equals(backupFile.FileName, StringComparison.OrdinalIgnoreCase));
                var backupPath = Path.Combine(SelectedBackup.BackupDirectory, backupFile.FileName);
                if (cardFile is null || !File.Exists(backupPath))
                {
                    continue;
                }

                comparedAny = true;
                AppendDiffReport(sb, _camproParser.CompareFiles(backupFile.Slot, backupPath, cardFile.FullPath));
            }
        }
        else if (Backups.Count >= 2)
        {
            var other = Backups.First(b => !ReferenceEquals(b, SelectedBackup));
            sb.AppendLine($"=== {Loc["M1M4DiffVsBackup"]} ({SelectedBackup.DisplayDate} vs {other.DisplayDate}) ===");
            foreach (var fileA in SelectedBackup.Metadata.Files)
            {
                var fileB = other.Metadata.Files.FirstOrDefault(f =>
                    f.FileName.Equals(fileA.FileName, StringComparison.OrdinalIgnoreCase));
                var pathA = Path.Combine(SelectedBackup.BackupDirectory, fileA.FileName);
                if (fileB is null || !File.Exists(pathA))
                {
                    continue;
                }

                var pathB = Path.Combine(other.BackupDirectory, fileB.FileName);
                if (!File.Exists(pathB))
                {
                    continue;
                }

                comparedAny = true;
                AppendDiffReport(sb, _camproParser.CompareFiles(fileA.Slot, pathA, pathB));
            }
        }

        if (!comparedAny)
        {
            // Still show raw hex header inspection of the first slot in SelectedBackup
            var first = SelectedBackup.Metadata.Files.FirstOrDefault();
            if (first is not null)
            {
                var path = Path.Combine(SelectedBackup.BackupDirectory, first.FileName);
                if (File.Exists(path))
                {
                    var inspect = _camproParser.InspectFile(path);
                    sb.AppendLine(Loc["M1M4DiffNoCommon"]);
                    sb.AppendLine();
                    sb.AppendLine($"--- {inspect.FileName} ({inspect.Size} B, SHA-256: {inspect.Sha256[..16]}...) ---");
                    sb.AppendLine(inspect.HeaderHexPreview);
                }
            }
            else
            {
                sb.AppendLine(Loc["M1M4DiffNoCommon"]);
            }
        }

        DiffOutputText = sb.ToString().TrimEnd();
        IsDiffVisible = true;
    }

    private void AppendDiffReport(StringBuilder sb, CamproDiffReport report)
    {
        sb.AppendLine();
        sb.AppendLine(Loc.Format("M1M4DiffSummaryFormat", report.Slot, report.FileName, report.Differences.Count, report.SizeA, report.SizeB));
        if (report.IsIdentical)
        {
            sb.AppendLine("  " + Loc["M1M4DiffIdentical"]);
            return;
        }

        foreach (var diff in report.Differences.Take(64))
        {
            var fieldTag = string.IsNullOrWhiteSpace(diff.KnownFieldName) ? string.Empty : $"  [{diff.KnownFieldName}]";
            sb.AppendLine($"  {diff.OffsetHex}: {diff.ValueAHex} -> {diff.ValueBHex}{fieldTag}");
        }

        if (report.Differences.Count > 64)
        {
            sb.AppendLine($"  ... (+{report.Differences.Count - 64} more byte offsets)");
        }
    }

    public void OpenBackupLibraryFolder()
    {
        try
        {
            Directory.CreateDirectory(_backupService.BackupRootDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _backupService.BackupRootDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }

    private void SyncSlotSelectionFromSelectedBackup()
    {
        var slots = SelectedBackup?.Metadata.Files
            .Select(f => f.Slot.ToUpperInvariant())
            .ToHashSet() ?? [];

        HasSlotM1 = slots.Contains("M1");
        HasSlotM2 = slots.Contains("M2");
        HasSlotM3 = slots.Contains("M3");
        HasSlotM4 = slots.Contains("M4");

        RestoreM1 = HasSlotM1;
        RestoreM2 = HasSlotM2;
        RestoreM3 = HasSlotM3;
        RestoreM4 = HasSlotM4;
    }

    private void SetStatus(string message, ReportVisualState state)
    {
        StatusMessage = message;
        StatusState = state;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
