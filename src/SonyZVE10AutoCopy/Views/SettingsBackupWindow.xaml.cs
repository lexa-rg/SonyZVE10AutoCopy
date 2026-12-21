using System.Windows;
using System.Windows.Controls;
using SonyZVE10AutoCopy.ViewModels;
using Wpf.Ui.Controls;

namespace SonyZVE10AutoCopy.Views;

public partial class SettingsBackupWindow : FluentWindow
{
    private readonly SettingsBackupViewModel _viewModel;

    public SettingsBackupWindow(SettingsBackupViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = _viewModel;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.RefreshAll();
    }

    private async void BackupButton_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.BackupNowAsync();
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedBackup is null)
        {
            return;
        }

        var conflicts = _viewModel.CheckOverwriteConflicts();
        if (conflicts.Count > 0)
        {
            var body = _viewModel.Loc.Format(
                "M1M4OverwriteConfirmBodyFormat",
                string.Join(", ", conflicts),
                _viewModel.SelectedBackup.DisplayDate);

            var answer = System.Windows.MessageBox.Show(
                this,
                body,
                _viewModel.Loc["M1M4OverwriteConfirmTitle"],
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);

            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }
        }

        await _viewModel.RestoreSelectedAsync();
    }

    private void EditCommentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedBackup is null)
        {
            return;
        }

        var current = _viewModel.SelectedBackup.Metadata.Comment ?? string.Empty;
        var updated = ShowCommentInputDialog(
            _viewModel.Loc["M1M4EditCommentTitle"],
            _viewModel.Loc["M1M4CommentPlaceholder"],
            current);

        if (updated is not null)
        {
            _viewModel.UpdateSelectedComment(updated);
        }
    }

    private void CompareDiffButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.BuildDiffPreview();
    }

    private void CloseDiffButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsDiffVisible = false;
    }

    private void DeleteBackupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedBackup is null)
        {
            return;
        }

        var body = _viewModel.Loc.Format(
            "M1M4DeleteBackupConfirmBodyFormat",
            _viewModel.SelectedBackup.DisplayDate,
            _viewModel.SelectedBackup.Metadata.ModelFolder);

        var answer = System.Windows.MessageBox.Show(
            this,
            body,
            _viewModel.Loc["M1M4DeleteBackupConfirmTitle"],
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);

        if (answer == System.Windows.MessageBoxResult.Yes)
        {
            _viewModel.DeleteSelectedBackup();
        }
    }

    private void OpenBackupsFolder_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.OpenBackupLibraryFolder();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private string? ShowCommentInputDialog(string title, string placeholder, string initialValue)
    {
        string? result = null;

        var dialog = new FluentWindow
        {
            Title = title,
            Width = 440,
            Height = 195,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ShowInTaskbar = false,
            ExtendsContentIntoTitleBar = true,
            WindowBackdropType = WindowBackdropType.Mica,
            WindowCornerPreference = WindowCornerPreference.Round
        };
        dialog.SetResourceReference(BackgroundProperty, "AppWindowBackgroundBrush");

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titleBar = new TitleBar { Height = 32, ShowMinimize = false, ShowMaximize = false, ShowClose = true };
        Grid.SetRow(titleBar, 0);
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(20, 4, 20, 16) };
        Grid.SetRow(body, 1);

        body.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = title,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var inputBox = new Wpf.Ui.Controls.TextBox
        {
            Text = initialValue,
            PlaceholderText = placeholder,
            Height = 36,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14)
        };
        body.Children.Add(inputBox);

        var buttons = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        var cancelBtn = new Wpf.Ui.Controls.Button
        {
            Content = _viewModel.Loc["BtnCancel"],
            Appearance = ControlAppearance.Secondary,
            MinWidth = 84,
            Height = 32,
            Margin = new Thickness(0, 0, 8, 0)
        };
        cancelBtn.Click += (_, _) => dialog.Close();

        var saveBtn = new Wpf.Ui.Controls.Button
        {
            Content = _viewModel.Loc["M1M4BtnSave"],
            Appearance = ControlAppearance.Primary,
            MinWidth = 88,
            Height = 32
        };
        saveBtn.Click += (_, _) =>
        {
            result = inputBox.Text;
            dialog.Close();
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);
        body.Children.Add(buttons);

        root.Children.Add(body);
        dialog.Content = root;
        dialog.Loaded += (_, _) =>
        {
            inputBox.Focus();
            inputBox.SelectAll();
        };

        dialog.ShowDialog();
        return result;
    }
}
