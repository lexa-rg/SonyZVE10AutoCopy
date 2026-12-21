using System.Windows;
using SonyZVE10AutoCopy.Localization;
using SonyZVE10AutoCopy.Models;
using SonyZVE10AutoCopy.Services;
using SonyZVE10AutoCopy.Services.Campro;
using SonyZVE10AutoCopy.ViewModels;
using SonyZVE10AutoCopy.Views;
using Xunit;

namespace SonyZVE10AutoCopy.Tests;

public sealed class WpfUiSmokeTests
{
    [Fact]
    public void AllWindows_InstantiateCleanlyOnStaThread_WithZeroXamlErrors()
    {
        Exception? captured = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current is null)
                {
                    var app = new App();
                    app.InitializeComponent();
                }

                var loc = new LocalizationService("sr");
                var settingsService = new SettingsService();
                var copyService = new FileCopyService();
                var ejectService = new DriveEjectService();
                var backupService = new CameraSettingsBackupService(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"UiSmoke_{Guid.NewGuid():N}"));
                var parser = new CamproParser();
                var settings = new AppSettings();

                var mainVm = new MainViewModel(
                    settingsService,
                    loc,
                    copyService,
                    ejectService,
                    backupService,
                    settings);

                var mainWindow = new MainWindow(mainVm, () => { }, () => { }, () => { });
                mainWindow.AllowRealClose();
                mainWindow.Measure(new System.Windows.Size(840, 670));

                var aboutDelete = new AboutDeleteModalWindow(loc);
                aboutDelete.Measure(new System.Windows.Size(580, 540));

                var cameras = new CamerasModalWindow(loc);
                cameras.Measure(new System.Windows.Size(560, 510));

                var m1m4Vm = new SettingsBackupViewModel(loc, backupService, parser, () => null);
                var m1m4Window = new SettingsBackupWindow(m1m4Vm);
                m1m4Window.Measure(new System.Windows.Size(780, 680));

                // Also switch language to EN to verify live binding updates
                loc.SetLanguage("en");
                mainVm.IsDeleteOptionsExpanded = true;
                mainVm.DeleteAfterCopy = true;
                mainWindow.Measure(new System.Windows.Size(840, 820));
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(captured);
    }
}
