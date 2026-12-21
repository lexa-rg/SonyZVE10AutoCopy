using System.Windows;
using SonyZVE10AutoCopy.Localization;
using Wpf.Ui.Controls;

namespace SonyZVE10AutoCopy.Views;

public partial class AboutDeleteModalWindow : FluentWindow
{
    public LocalizationService Loc { get; }

    public AboutDeleteModalWindow(LocalizationService loc)
    {
        Loc = loc;
        InitializeComponent();
        DataContext = this;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
