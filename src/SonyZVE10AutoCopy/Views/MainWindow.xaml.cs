using System.ComponentModel;
using System.Windows;
using SonyZVE10AutoCopy.ViewModels;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace SonyZVE10AutoCopy.Views;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;
    private readonly Action _openCamerasModal;
    private readonly Action _openAboutDeleteModal;
    private readonly Action _openM1M4Modal;
    private bool _allowRealClose;

    public MainWindow(
        MainViewModel viewModel,
        Action openCamerasModal,
        Action openAboutDeleteModal,
        Action openM1M4Modal)
    {
        _viewModel = viewModel;
        _openCamerasModal = openCamerasModal;
        _openAboutDeleteModal = openAboutDeleteModal;
        _openM1M4Modal = openM1M4Modal;

        InitializeComponent();
        DataContext = _viewModel;

        Loaded += (_, _) =>
        {
            SystemThemeWatcher.Watch(this);
            MaxHeight = Math.Max(600, SystemParameters.WorkArea.Height - 24);
        };
    }

    public void AllowRealClose()
    {
        _allowRealClose = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            // Hide to System Tray instead of terminating the application.
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void InfoButton_Click(object sender, RoutedEventArgs e)
    {
        _openCamerasModal();
    }

    private void M1M4Button_Click(object sender, RoutedEventArgs e)
    {
        _openM1M4Modal();
    }

    private void AboutDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        _openAboutDeleteModal();
    }

    private void ToggleDeleteOptionsButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsDeleteOptionsExpanded = !_viewModel.IsDeleteOptionsExpanded;

        // If the user previously resized the window manually (disabling SizeToContent),
        // re-enable height auto-fit on Normal state so the roll-down expands/collapses cleanly
        // without ever stretching the Photo/Video cards.
        if (WindowState == WindowState.Normal && SizeToContent != SizeToContent.Height)
        {
            SizeToContent = SizeToContent.Height;
        }
    }

    private void LangSrButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.SetLanguage("sr");
    }

    private void LangEnButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.SetLanguage("en");
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.BrowseTargetFolder();
    }

    private async void EjectButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.EjectCardAsync();
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenTargetFolder();
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.CopyOrCancelAsync();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
