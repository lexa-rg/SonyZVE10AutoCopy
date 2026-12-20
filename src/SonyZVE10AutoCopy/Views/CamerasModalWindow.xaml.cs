using System.Reflection;
using System.Windows;
using SonyZVE10AutoCopy.Data;
using SonyZVE10AutoCopy.Localization;
using Wpf.Ui.Controls;

namespace SonyZVE10AutoCopy.Views;

public sealed record LocalizedCameraGroup(string Title, string[] Models);

public partial class CamerasModalWindow : FluentWindow
{
    public LocalizationService Loc { get; }
    public string VersionText { get; }
    public IReadOnlyList<LocalizedCameraGroup> CameraGroups { get; }

    public CamerasModalWindow(LocalizationService loc)
    {
        Loc = loc;

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var versionStr = version is null ? "1.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        VersionText = loc.Format("ModalVersionFormat", versionStr);

        CameraGroups = CompatibleCameras.Groups
            .Select(g => new LocalizedCameraGroup(loc[g.GroupKey], g.Models))
            .ToList();

        InitializeComponent();
        DataContext = this;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
