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

                // Verify SizeToContent=Height and DeleteOptionsPanel layout regression guards
                loc.SetLanguage("en");
                Assert.Equal(SizeToContent.Height, mainWindow.SizeToContent);

                var rollDown = mainWindow.FindName("DeleteOptionsPanel") as System.Windows.Controls.Border;
                Assert.NotNull(rollDown);
                var visBinding = System.Windows.Data.BindingOperations.GetBinding(rollDown!, UIElement.VisibilityProperty);
                Assert.NotNull(visBinding);
                Assert.Equal("IsDeleteOptionsExpanded", visBinding!.Path.Path);

                mainVm.DeleteAfterCopy = true;
                mainVm.IsDeleteOptionsExpanded = true;
                rollDown!.Visibility = Visibility.Visible;
                rollDown.Measure(new System.Windows.Size(800, 400));
                Assert.True(rollDown.DesiredSize.Height > 80, $"Expected DeleteOptionsPanel height > 80, got {rollDown.DesiredSize.Height}");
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
