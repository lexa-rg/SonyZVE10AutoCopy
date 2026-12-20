using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using Microsoft.Win32;
using SonyZVE10AutoCopy.Localization;
using SonyZVE10AutoCopy.Models;
using SonyZVE10AutoCopy.Services;

namespace SonyZVE10AutoCopy.ViewModels;

public enum ReportVisualState
{
    Neutral,
    Success,
    Warning,
    Error
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SettingsService _settingsService;
    private readonly FileCopyService _copyService;
    private readonly DriveEjectService _ejectService;
    private readonly AppSettings _settings;

    private CancellationTokenSource? _copyCts;
    private string? _detectedDriveRoot;
    private bool _isCopying;
    private bool _isEjecting;
    private double _progressValue;
    private string _currentFileName = string.Empty;
    private CopyReport _lastReport = new();
    private string? _ejectStatusKey;
    private string? _ejectStatusDrive;

    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalizationService Loc { get; }

    public MainViewModel(
        SettingsService settingsService,
        LocalizationService localizationService,
        FileCopyService copyService,
        DriveEjectService ejectService,
        AppSettings initialSettings)
    {
        _settingsService = settingsService;
        Loc = localizationService;
        _copyService = copyService;
        _ejectService = ejectService;
        _settings = initialSettings;

        Loc.LanguageChanged += (_, _) => RaiseDynamicProperties();
        _ = RefreshDetectedDriveAsync();
    }

    public string? DetectedDriveRoot
    {
        get => _detectedDriveRoot;
        private set
        {
            if (string.Equals(_detectedDriveRoot, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _detectedDriveRoot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDetectedCard));
            OnPropertyChanged(nameof(StatusBadgeText));
            OnPropertyChanged(nameof(CanStartCopy));
            OnPropertyChanged(nameof(CanEject));
            OnPropertyChanged(nameof(ProgressStatusText));
        }
    }

    public bool HasDetectedCard => !string.IsNullOrWhiteSpace(_detectedDriveRoot);

    public bool AutoDetectPaused
    {
        get => _settings.AutoDetectPaused;
        set
        {
            if (_settings.AutoDetectPaused == value) return;
            _settings.AutoDetectPaused = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusBadgeText));
        }
    }

    public string StatusBadgeText
    {
        get
        {
            if (HasDetectedCard)
            {
                var letter = SonyCardDetector.FormatDriveLetter(_detectedDriveRoot!);
                return Loc.Format("BadgeDetectedFormat", letter);
            }

            return AutoDetectPaused ? Loc["BadgePaused"] : Loc["BadgeNoCard"];
        }
    }

    public string TargetFolder
    {
        get => _settings.TargetFolder;
        set
        {
            if (string.Equals(_settings.TargetFolder, value, StringComparison.Ordinal)) return;
            _settings.TargetFolder = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    // Foto (DCIM) options
    public bool PhotoEnabled
    {
        get => _settings.PhotoEnabled;
        set
        {
            if (_settings.PhotoEnabled == value) return;
            _settings.PhotoEnabled = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(PhotoSubOptionsEnabled));
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool PhotoSubOptionsEnabled => PhotoEnabled && !IsCopying;

    public bool PhotoCopyRaw
    {
        get => _settings.PhotoCopyRaw;
        set
        {
            if (_settings.PhotoCopyRaw == value) return;
            _settings.PhotoCopyRaw = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool PhotoCopyJpgHeif
    {
        get => _settings.PhotoCopyJpgHeif;
        set
        {
            if (_settings.PhotoCopyJpgHeif == value) return;
            _settings.PhotoCopyJpgHeif = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool PhotoOrganizeByDate
    {
        get => _settings.PhotoOrganizeByDate;
        set
        {
            if (_settings.PhotoOrganizeByDate == value) return;
            _settings.PhotoOrganizeByDate = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool PhotoOverwrite
    {
        get => _settings.PhotoOverwrite;
        set
        {
            if (_settings.PhotoOverwrite == value) return;
            _settings.PhotoOverwrite = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    // Video (CLIP) options
    public bool VideoEnabled
    {
        get => _settings.VideoEnabled;
        set
        {
            if (_settings.VideoEnabled == value) return;
            _settings.VideoEnabled = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(VideoSubOptionsEnabled));
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool VideoSubOptionsEnabled => VideoEnabled && !IsCopying;

    public bool VideoCopyMp4
    {
        get => _settings.VideoCopyMp4;
        set
        {
            if (_settings.VideoCopyMp4 == value) return;
            _settings.VideoCopyMp4 = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool VideoCopyXml
    {
        get => _settings.VideoCopyXml;
        set
        {
            if (_settings.VideoCopyXml == value) return;
            _settings.VideoCopyXml = value;
            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool VideoOrganizeByDate
    {
        get => _settings.VideoOrganizeByDate;
        set
        {
            if (_settings.VideoOrganizeByDate == value) return;
            _settings.VideoOrganizeByDate = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool VideoOverwrite
    {
        get => _settings.VideoOverwrite;
        set
        {
            if (_settings.VideoOverwrite == value) return;
            _settings.VideoOverwrite = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    // Execution state
    public bool IsCopying
    {
        get => _isCopying;
        private set
        {
            if (_isCopying == value) return;
            _isCopying = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotCopying));
            OnPropertyChanged(nameof(PhotoSubOptionsEnabled));
            OnPropertyChanged(nameof(VideoSubOptionsEnabled));
            OnPropertyChanged(nameof(CopyButtonText));
            OnPropertyChanged(nameof(CanStartCopy));
            OnPropertyChanged(nameof(CanEject));
            OnPropertyChanged(nameof(ProgressStatusText));
        }
    }

    public bool IsNotCopying => !IsCopying;

    public bool IsEjecting
    {
        get => _isEjecting;
        private set
        {
            if (_isEjecting == value) return;
            _isEjecting = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanEject));
            OnPropertyChanged(nameof(CanStartCopy));
        }
    }

    public bool CanStartCopy
    {
        get
        {
            if (IsCopying) return true; // Allows clicking Cancel
            if (IsEjecting || !HasDetectedCard || string.IsNullOrWhiteSpace(TargetFolder)) return false;

            bool anyPhoto = PhotoEnabled && (PhotoCopyRaw || PhotoCopyJpgHeif);
            bool anyVideo = VideoEnabled && (VideoCopyMp4 || VideoCopyXml);
            return anyPhoto || anyVideo;
        }
    }

    public bool CanEject => HasDetectedCard && !IsCopying && !IsEjecting;

    public string CopyButtonText => IsCopying ? Loc["BtnCancel"] : Loc["BtnCopy"];

    public double ProgressValue
    {
        get => _progressValue;
        private set
        {
            if (Math.Abs(_progressValue - value) < 0.01) return;
            _progressValue = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressStatusText));
        }
    }

    public string ProgressStatusText
    {
        get
        {
            if (IsCopying)
            {
                return string.IsNullOrEmpty(_currentFileName)
                    ? Loc["ReportStatusRunning"]
                    : Loc.Format("ProgressCopyingFormat", _currentFileName, ProgressValue);
            }

            return _lastReport.Status switch
            {
                CopyRunStatus.Completed => Loc["ProgressCompletedFormat"],
                CopyRunStatus.CompletedWithErrors => Loc["ProgressCompletedErrorsFormat"],
                CopyRunStatus.Cancelled => Loc["ProgressCancelled"],
                CopyRunStatus.NothingToCopy => Loc["ProgressNothingToCopy"],
                CopyRunStatus.Error => Loc["ProgressError"],
                _ => HasDetectedCard ? Loc["ProgressReady"] : Loc["ProgressWaitingCard"]
            };
        }
    }

    public ReportVisualState ReportState => _lastReport.Status switch
    {
        CopyRunStatus.Completed => ReportVisualState.Success,
        CopyRunStatus.CompletedWithErrors or CopyRunStatus.Cancelled or CopyRunStatus.NothingToCopy => ReportVisualState.Warning,
        CopyRunStatus.Error => ReportVisualState.Error,
        _ => ReportVisualState.Neutral
    };

    public string ReportLine1
    {
        get
        {
            var statusLabel = _lastReport.Status switch
            {
                CopyRunStatus.Running => Loc["ReportStatusRunning"],
                CopyRunStatus.Completed => Loc["ReportStatusCompleted"],
                CopyRunStatus.CompletedWithErrors => Loc["ReportStatusCompletedWithErrors"],
                CopyRunStatus.Cancelled => Loc["ReportStatusCancelled"],
                CopyRunStatus.Error => Loc["ReportStatusError"],
                CopyRunStatus.NothingToCopy => Loc["ReportStatusNothing"],
                _ => Loc["ReportStatusReady"]
            };

            return Loc.Format(
                "ReportLine1Format",
                statusLabel,
                _lastReport.TotalCopied,
                _lastReport.Skipped,
                _lastReport.Errors);
        }
    }

    public string ReportLine2
    {
        get
        {
            if (_lastReport.Status == CopyRunStatus.Idle)
            {
                return Loc["ReportIdleHint"];
            }

            return Loc.Format(
                "ReportLine2Format",
                _lastReport.PhotoTotal,
                _lastReport.PhotoRaw,
                _lastReport.PhotoJpgHeif,
                _lastReport.VideoCount,
                _lastReport.XmlCount);
        }
    }

    public string ReportLine3 =>
        string.IsNullOrEmpty(_ejectStatusKey) || string.IsNullOrEmpty(_ejectStatusDrive)
            ? string.Empty
            : Loc.Format(_ejectStatusKey, _ejectStatusDrive);

    public bool HasReportLine3 => !string.IsNullOrEmpty(ReportLine3);

    public void SetLanguage(string language)
    {
        Loc.SetLanguage(language);
        _settings.Language = Loc.CurrentLanguage;
        SaveSettings();
    }

    public void RefreshDetectedDrive()
    {
        DetectedDriveRoot = SonyCardDetector.FindFirstSonyCard();
    }

    public async Task RefreshDetectedDriveAsync()
    {
        var found = await Task.Run(SonyCardDetector.FindFirstSonyCard);
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => DetectedDriveRoot = found);
        }
        else
        {
            DetectedDriveRoot = found;
        }
    }

    public void NotifyCardArrived(string driveRoot)
    {
        DetectedDriveRoot = driveRoot;
        ClearEjectStatus();
    }

    public void NotifyCardRemoved(string? remainingDriveRoot)
    {
        DetectedDriveRoot = remainingDriveRoot;
    }

    public void BrowseTargetFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc["BrowseDialogTitle"],
            InitialDirectory = Directory.Exists(TargetFolder)
                ? TargetFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            TargetFolder = dialog.FolderName;
        }
    }

    public void OpenTargetFolder()
    {
        try
        {
            var folder = TargetFolder;
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = AppSettings.GetDefaultTargetFolder();
            }

            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }

    public async Task CopyOrCancelAsync()
    {
        if (IsCopying)
        {
            _copyCts?.Cancel();
            return;
        }

        if (!CanStartCopy || string.IsNullOrWhiteSpace(DetectedDriveRoot))
        {
            return;
        }

        ClearEjectStatus();
        IsCopying = true;
        ProgressValue = 0;
        _currentFileName = string.Empty;
        _lastReport = new CopyReport { Status = CopyRunStatus.Running };
        RaiseReportProperties();

        _copyCts = new CancellationTokenSource();
        var progress = new Progress<CopyProgressInfo>(info =>
        {
            _currentFileName = info.CurrentFileName;
            ProgressValue = info.Percentage;
            OnPropertyChanged(nameof(ProgressStatusText));
        });

        try
        {
            var snapshotSettings = CloneSettings();
            var result = await _copyService.CopyAsync(
                DetectedDriveRoot,
                snapshotSettings,
                progress,
                _copyCts.Token);

            _lastReport = result;
            ProgressValue = result.Status is CopyRunStatus.Completed or CopyRunStatus.CompletedWithErrors or CopyRunStatus.NothingToCopy
                ? 100
                : ProgressValue;
        }
        catch (OperationCanceledException)
        {
            _lastReport.Status = CopyRunStatus.Cancelled;
        }
        catch (Exception ex)
        {
            _lastReport.Status = CopyRunStatus.Error;
            _lastReport.Errors = Math.Max(1, _lastReport.Errors);
            _lastReport.LastErrorMessage = ex.Message;
        }
        finally
        {
            _copyCts.Dispose();
            _copyCts = null;
            IsCopying = false;
            RaiseReportProperties();
        }
    }

    public async Task EjectCardAsync()
    {
        if (!CanEject || string.IsNullOrWhiteSpace(DetectedDriveRoot))
        {
            return;
        }

        var driveToEject = DetectedDriveRoot;
        var driveLabel = SonyCardDetector.FormatDriveLetter(driveToEject);

        IsEjecting = true;
        SetEjectStatus("EjectInProgressFormat", driveLabel);

        try
        {
            var success = await _ejectService.EjectAsync(driveToEject);
            if (success)
            {
                SetEjectStatus("EjectSuccessFormat", driveLabel);
                DetectedDriveRoot = SonyCardDetector.FindFirstSonyCard();
            }
            else
            {
                SetEjectStatus("EjectFailedFormat", driveLabel);
            }
        }
        finally
        {
            IsEjecting = false;
        }
    }

    private void SetEjectStatus(string key, string driveLabel)
    {
        _ejectStatusKey = key;
        _ejectStatusDrive = driveLabel;
        OnPropertyChanged(nameof(ReportLine3));
        OnPropertyChanged(nameof(HasReportLine3));
    }

    private void ClearEjectStatus()
    {
        if (_ejectStatusKey is null && _ejectStatusDrive is null) return;
        _ejectStatusKey = null;
        _ejectStatusDrive = null;
        OnPropertyChanged(nameof(ReportLine3));
        OnPropertyChanged(nameof(HasReportLine3));
    }

    private AppSettings CloneSettings() => new()
    {
        Language = _settings.Language,
        TargetFolder = _settings.TargetFolder,
        AutoDetectPaused = _settings.AutoDetectPaused,
        PhotoEnabled = _settings.PhotoEnabled,
        PhotoCopyRaw = _settings.PhotoCopyRaw,
        PhotoCopyJpgHeif = _settings.PhotoCopyJpgHeif,
        PhotoOrganizeByDate = _settings.PhotoOrganizeByDate,
        PhotoOverwrite = _settings.PhotoOverwrite,
        VideoEnabled = _settings.VideoEnabled,
        VideoCopyMp4 = _settings.VideoCopyMp4,
        VideoCopyXml = _settings.VideoCopyXml,
        VideoOrganizeByDate = _settings.VideoOrganizeByDate,
        VideoOverwrite = _settings.VideoOverwrite
    };

    private void SaveSettings() => _settingsService.Save(_settings);

    private void RaiseReportProperties()
    {
        OnPropertyChanged(nameof(ReportState));
        OnPropertyChanged(nameof(ReportLine1));
        OnPropertyChanged(nameof(ReportLine2));
        OnPropertyChanged(nameof(ReportLine3));
        OnPropertyChanged(nameof(HasReportLine3));
        OnPropertyChanged(nameof(ProgressStatusText));
    }

    private void RaiseDynamicProperties()
    {
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(CopyButtonText));
        RaiseReportProperties();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
