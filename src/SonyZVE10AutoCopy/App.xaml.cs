using System.Threading;
using System.Windows;
using System.Windows.Media;
using SonyZVE10AutoCopy.Localization;
using SonyZVE10AutoCopy.Services;
using SonyZVE10AutoCopy.Services.Campro;
using SonyZVE10AutoCopy.ViewModels;
using SonyZVE10AutoCopy.Views;
using Wpf.Ui.Appearance;
using MediaColor = System.Windows.Media.Color;

namespace SonyZVE10AutoCopy;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Local\\SonyZVE10AutoCopy_SingleInstance";
    private const string ShowWindowEventName = "Local\\SonyZVE10AutoCopy_ShowWindowEvent";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private CancellationTokenSource? _ipcCts;

    private SettingsService? _settingsService;
    private LocalizationService? _localizationService;
    private CameraSettingsBackupService? _cameraSettingsBackupService;
    private ICamproParser? _camproParser;
    private SonyCardDetector? _cardDetector;
    private TrayService? _trayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogCrash(exArgs.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex)
            {
                LogCrash(ex);
            }
        };

        try
        {
            _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                SignalExistingInstance();
                Shutdown();
                return;
            }

            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
            StartShowWindowListener();

            ApplicationThemeManager.Changed += OnApplicationThemeChanged;
            ApplicationThemeManager.ApplySystemTheme();
            ApplyCustomThemePalette(ApplicationThemeManager.GetAppTheme());

            _settingsService = new SettingsService();
            var settings = _settingsService.Load();

            _localizationService = new LocalizationService(settings.Language);
            _cameraSettingsBackupService = new CameraSettingsBackupService();
            _camproParser = new CamproParser();
            var copyService = new FileCopyService();
            var ejectService = new DriveEjectService();

            _mainViewModel = new MainViewModel(
                _settingsService,
                _localizationService,
                copyService,
                ejectService,
                _cameraSettingsBackupService,
                settings);

            _mainWindow = new MainWindow(
                _mainViewModel,
                ShowCamerasModal,
                ShowAboutDeleteModal,
                ShowSettingsBackupModal);
            MainWindow = _mainWindow;

            _trayService = new TrayService(_localizationService, settings.AutoDetectPaused);
            _trayService.OpenRequested += (_, _) => Dispatcher.Invoke(ShowAndActivateMainWindow);
            _trayService.PauseToggled += (_, paused) => Dispatcher.Invoke(() =>
            {
                if (_mainViewModel is not null)
                {
                    _mainViewModel.AutoDetectPaused = paused;
                }
            });
            _trayService.CamerasRequested += (_, _) => Dispatcher.Invoke(ShowCamerasModal);
            _trayService.M1M4Requested += (_, _) => Dispatcher.Invoke(ShowSettingsBackupModal);
            _trayService.LanguageSelected += (_, lang) => Dispatcher.Invoke(() => _mainViewModel?.SetLanguage(lang));
            _trayService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);

            _cardDetector = new SonyCardDetector();
            _cardDetector.CardArrived += (_, driveRoot) => Dispatcher.Invoke(() =>
            {
                if (_mainViewModel is null) return;
                _mainViewModel.NotifyCardArrived(driveRoot);

                if (!_mainViewModel.AutoDetectPaused)
                {
                    ShowAndActivateMainWindow();
                }
            });
            _cardDetector.CardRemoved += (_, remainingDrive) => Dispatcher.Invoke(() =>
            {
                _mainViewModel?.NotifyCardRemoved(remainingDrive);
            });

            bool startMinimized = e.Args.Any(arg =>
                arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/minimized", StringComparison.OrdinalIgnoreCase));

            if (!startMinimized)
            {
                ShowAndActivateMainWindow();
            }

            // Start WMI watcher off the UI thread so window startup is instantaneous.
            _ = Task.Run(() => _cardDetector.Start());
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            Shutdown(1);
        }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SonyZVE10AutoCopy");
            System.IO.Directory.CreateDirectory(dir);
            var logPath = System.IO.Path.Combine(dir, "error.log");
            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch
        {
            // Ignore logging errors.
        }
    }

    private void StartShowWindowListener()
    {
        _ipcCts = new CancellationTokenSource();
        var token = _ipcCts.Token;

        Task.Run(() =>
        {
            var handles = new WaitHandle[] { _showWindowEvent!, token.WaitHandle };
            while (!token.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0 && !_isExiting)
                {
                    Dispatcher.Invoke(ShowAndActivateMainWindow);
                }
                else
                {
                    break;
                }
            }
        }, token);
    }

    private static void SignalExistingInstance()
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
            existingEvent.Set();
        }
        catch
        {
            // Existing instance might still be initializing.
        }
    }

    public void ShowAndActivateMainWindow()
    {
        if (_mainWindow is null) return;

        if (_mainViewModel is not null)
        {
            _ = _mainViewModel.RefreshDetectedDriveAsync();
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    public void ShowCamerasModal()
    {
        if (_localizationService is null) return;

        var modal = new CamerasModalWindow(_localizationService);
        ShowModalOwned(modal);
    }

    public void ShowAboutDeleteModal()
    {
        if (_localizationService is null) return;

        var modal = new AboutDeleteModalWindow(_localizationService);
        ShowModalOwned(modal);
    }

    public void ShowSettingsBackupModal()
    {
        if (_localizationService is null || _cameraSettingsBackupService is null || _camproParser is null) return;

        var vm = new SettingsBackupViewModel(
            _localizationService,
            _cameraSettingsBackupService,
            _camproParser,
            () => _mainViewModel?.DetectedDriveRoot);

        var modal = new SettingsBackupWindow(vm);
        ShowModalOwned(modal);
    }

    private void ShowModalOwned(Window modal)
    {
        if (_mainWindow is not null && _mainWindow.IsVisible)
        {
            modal.Owner = _mainWindow;
            modal.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            modal.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        modal.ShowDialog();
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        _mainWindow?.AllowRealClose();
        _mainWindow?.Close();

        _ipcCts?.Cancel();
        _ipcCts?.Dispose();
        _cardDetector?.Dispose();
        _trayService?.Dispose();
        _showWindowEvent?.Dispose();

        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch
        {
            // Ignore if not owned.
        }

        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private void OnApplicationThemeChanged(ApplicationTheme currentTheme, MediaColor systemAccent)
    {
        Dispatcher.Invoke(() => ApplyCustomThemePalette(currentTheme));
    }

    private void ApplyCustomThemePalette(ApplicationTheme theme)
    {
        bool isLight = theme == ApplicationTheme.Light;

        SetSolidBrush("AppWindowBackgroundBrush", isLight ? "#F3F5F9" : "#181B20");
        SetSolidBrush("AppCardBackgroundBrush", isLight ? "#FFFFFF" : "#20242B");
        SetSolidBrush("AppCardBorderBrush", isLight ? "#D8DEE8" : "#323842");
        SetSolidBrush("AppReportBackgroundBrush", isLight ? "#FFFFFF" : "#1D2026");
        SetSolidBrush("AppMutedTextBrush", isLight ? "#5B6574" : "#9BA3B0");
        SetSolidBrush("AppTagBackgroundBrush", isLight ? "#EDF1F7" : "#2A303B");
        SetSolidBrush("AppTagBorderBrush", isLight ? "#D0D8E5" : "#3B4352");
        SetSolidBrush("AppTagForegroundBrush", isLight ? "#4B5565" : "#C2CAD6");

        SetGradientBrush(
            "PhotoHeaderBrush",
            isLight ? "#E6F2FF" : "#1F3246",
            isLight ? "#F4F8FD" : "#202733");
        SetSolidBrush("PhotoIconBgBrush", isLight ? "#D4E8FF" : "#244B73");
        SetSolidBrush("PhotoIconFgBrush", isLight ? "#0F6CBD" : "#5BB2FF");

        SetGradientBrush(
            "VideoHeaderBrush",
            isLight ? "#EAEBFF" : "#282B4A",
            isLight ? "#F4F5FD" : "#212434");
        SetSolidBrush("VideoIconBgBrush", isLight ? "#DCDEFF" : "#353B73");
        SetSolidBrush("VideoIconFgBrush", isLight ? "#4B56C9" : "#8F9BFF");

        SetSolidBrush("BadgeDetectedBgBrush", isLight ? "#E6F7EE" : "#153324");
        SetSolidBrush("BadgeDetectedBorderBrush", isLight ? "#A7E3C3" : "#22593C");
        SetSolidBrush("BadgeDetectedFgBrush", isLight ? "#127A43" : "#4CE08A");

        SetSolidBrush("BadgeIdleBgBrush", isLight ? "#EBEEF3" : "#252932");
        SetSolidBrush("BadgeIdleBorderBrush", isLight ? "#D4DAE3" : "#393F4C");
        SetSolidBrush("BadgeIdleFgBrush", isLight ? "#5B6574" : "#9BA3B0");

        SetSolidBrush("SegmentTrackBgBrush", isLight ? "#E9EDF4" : "#22262E");
        SetSolidBrush("SegmentTrackBorderBrush", isLight ? "#D1D8E3" : "#363C47");
        SetSolidBrush("SegmentActiveBgBrush", isLight ? "#0F6CBD" : "#1F4A78");
        SetSolidBrush("SegmentActiveBorderBrush", isLight ? "#0D5DA3" : "#2E6EB3");
        SetSolidBrush("SegmentActiveFgBrush", "#FFFFFF");
        SetSolidBrush("SegmentInactiveFgBrush", isLight ? "#5B6574" : "#9BA3B0");

        SetSolidBrush("ProgressTrackBrush", isLight ? "#DCE3EE" : "#2A2F38");
        SetSolidBrush("NoteBackgroundBrush", isLight ? "#EDF5FF" : "#1C2938");
        SetSolidBrush("NoteBorderBrush", isLight ? "#C5DDFB" : "#2A4463");
        SetSolidBrush("ChipBackgroundBrush", isLight ? "#F1F4F9" : "#262B34");
        SetSolidBrush("ChipBorderBrush", isLight ? "#D8DFE9" : "#383F4D");
        SetSolidBrush("PanelSubtleBgBrush", isLight ? "#F7F9FC" : "#1A1E24");
        SetSolidBrush("DeleteArmedBgBrush", isLight ? "#FDF2F3" : "#2E1E20");
        SetSolidBrush("DeleteArmedBorderBrush", isLight ? "#F1B8BE" : "#6E353B");
        SetSolidBrush("DeleteAccentBrush", isLight ? "#C42B1C" : "#F26B6B");
        SetSolidBrush("M1M4BadgeBgBrush", isLight ? "#FFF7E6" : "#2F2617");
        SetSolidBrush("M1M4BadgeBorderBrush", isLight ? "#F0D18A" : "#6B5224");
        SetSolidBrush("M1M4BadgeFgBrush", isLight ? "#9A6700" : "#F5C04F");
    }

    private void SetSolidBrush(string key, string hex)
    {
        var color = (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        Resources[key] = new SolidColorBrush(color);
    }

    private void SetGradientBrush(string key, string hexStart, string hexEnd)
    {
        var start = (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hexStart);
        var end = (MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hexEnd);
        var brush = new LinearGradientBrush(start, end, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        Resources[key] = brush;
    }
}
