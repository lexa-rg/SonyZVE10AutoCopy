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
    private bool _allowRealClose;

    public MainWindow(MainViewModel viewModel, Action openCamerasModal)
    {
        _viewModel = viewModel;
        _openCamerasModal = openCamerasModal;

        InitializeComponent();
        DataContext = _viewModel;

        Loaded += (_, _) => SystemThemeWatcher.Watch(this);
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
