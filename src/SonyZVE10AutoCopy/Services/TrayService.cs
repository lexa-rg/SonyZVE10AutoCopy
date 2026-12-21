using System.Drawing;
using System.IO;
using System.Windows.Forms;
using SonyZVE10AutoCopy.Localization;

namespace SonyZVE10AutoCopy.Services;

public sealed class TrayService : IDisposable
{
    private readonly LocalizationService _loc;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _camerasItem;
    private readonly ToolStripMenuItem _m1m4Item;
    private readonly ToolStripMenuItem _languageItem;
    private readonly ToolStripMenuItem _langSrItem;
    private readonly ToolStripMenuItem _langEnItem;
    private readonly ToolStripMenuItem _exitItem;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler<bool>? PauseToggled;
    public event EventHandler? CamerasRequested;
    public event EventHandler? M1M4Requested;
    public event EventHandler<string>? LanguageSelected;
    public event EventHandler? ExitRequested;

    public TrayService(LocalizationService loc, bool initialPaused)
    {
        _loc = loc;

        _menu = new ContextMenuStrip();
        _openItem = new ToolStripMenuItem();
        _openItem.Font = new Font(_openItem.Font, FontStyle.Bold);
        _openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _pauseItem = new ToolStripMenuItem
        {
            CheckOnClick = true,
            Checked = initialPaused
        };
        _pauseItem.CheckedChanged += (_, _) => PauseToggled?.Invoke(this, _pauseItem.Checked);

        _camerasItem = new ToolStripMenuItem();
        _camerasItem.Click += (_, _) => CamerasRequested?.Invoke(this, EventArgs.Empty);

        _m1m4Item = new ToolStripMenuItem();
        _m1m4Item.Click += (_, _) => M1M4Requested?.Invoke(this, EventArgs.Empty);

        _languageItem = new ToolStripMenuItem();
        _langSrItem = new ToolStripMenuItem("Srpski (SR)");
        _langSrItem.Click += (_, _) => LanguageSelected?.Invoke(this, "sr");
        _langEnItem = new ToolStripMenuItem("English (EN)");
        _langEnItem.Click += (_, _) => LanguageSelected?.Invoke(this, "en");
        _languageItem.DropDownItems.Add(_langSrItem);
        _languageItem.DropDownItems.Add(_langEnItem);

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(_openItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_m1m4Item);
        _menu.Items.Add(_camerasItem);
        _menu.Items.Add(_languageItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "Sony ZV-E10 AutoCopy",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };

        _loc.LanguageChanged += OnLanguageChanged;
        UpdateLocalizedText();
    }

    public void SetPausedState(bool paused)
    {
        if (_pauseItem.Checked != paused)
        {
            _pauseItem.Checked = paused;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateLocalizedText();
    }

    private void UpdateLocalizedText()
    {
        _openItem.Text = _loc["TrayOpenWindow"];
        _pauseItem.Text = _loc["TrayPauseDetection"];
        _m1m4Item.Text = _loc["TrayM1M4Settings"];
        _camerasItem.Text = _loc["TrayCompatibleCameras"];
        _languageItem.Text = _loc["TrayLanguage"];
        _exitItem.Text = _loc["TrayExit"];

        _langSrItem.Checked = string.Equals(_loc.CurrentLanguage, "sr", StringComparison.OrdinalIgnoreCase);
        _langEnItem.Checked = string.Equals(_loc.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback below.
        }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                return Icon.ExtractAssociatedIcon(exePath) ?? SystemIcons.Application;
            }
        }
        catch
        {
            // Fallback below.
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loc.LanguageChanged -= OnLanguageChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
