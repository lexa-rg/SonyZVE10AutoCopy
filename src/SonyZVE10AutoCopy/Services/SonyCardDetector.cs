using System.IO;
using System.Management;

namespace SonyZVE10AutoCopy.Services;

public sealed class SonyCardDetector : IDisposable
{
    private ManagementEventWatcher? _watcher;
    private bool _disposed;

    public event EventHandler<string>? CardArrived;
    public event EventHandler<string?>? CardRemoved;

    public void Start()
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            var query = new WqlEventQuery(
                "SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2 OR EventType = 3");
            _watcher = new ManagementEventWatcher(query);
            _watcher.EventArrived += OnVolumeEventArrived;
            _watcher.Start();
        }
        catch
        {
            // WMI may be unavailable in restricted environments; manual detection still works.
        }
    }

    public static bool IsSonyCard(string driveRoot)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(driveRoot) || !Directory.Exists(driveRoot))
            {
                return false;
            }

            if (Directory.Exists(Path.Combine(driveRoot, "PRIVATE", "M4ROOT", "CLIP")))
            {
                return true;
            }

            if (Directory.Exists(Path.Combine(driveRoot, "PRIVATE", "SONY", "SETTING")))
            {
                return true;
            }

            if (Directory.Exists(Path.Combine(driveRoot, "AVF_INFO")) &&
                Directory.Exists(Path.Combine(driveRoot, "DCIM")))
            {
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public static string? FindFirstSonyCard()
    {
        try
        {
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed))
                    {
                        continue;
                    }

                    if (string.Equals(drive.Name, systemRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (IsSonyCard(drive.Name))
                    {
                        return NormalizeDriveRoot(drive.Name);
                    }
                }
                catch
                {
                    // Skip inaccessible drives.
                }
            }
        }
        catch
        {
            // Ignore drive enumeration failures.
        }

        return null;
    }

    public static string FormatDriveLetter(string driveRoot)
    {
        var trimmed = driveRoot.Trim().TrimEnd('\\');
        return trimmed.EndsWith(':') ? trimmed : $"{trimmed}:";
    }

    private static string NormalizeDriveRoot(string driveName)
    {
        var trimmed = driveName.Trim().TrimEnd('\\');
        return trimmed.EndsWith(':') ? $"{trimmed}\\" : $"{trimmed}:\\";
    }

    private void OnVolumeEventArrived(object sender, EventArrivedEventArgs e)
    {
        try
        {
            var eventType = Convert.ToInt32(e.NewEvent.Properties["EventType"].Value);
            var driveName = e.NewEvent.Properties["DriveName"].Value?.ToString();

            if (eventType == 2) // Configuration / Arrival
            {
                _ = Task.Run(async () =>
                {
                    // Allow ~1 second for Windows to mount the filesystem cleanly.
                    await Task.Delay(1000).ConfigureAwait(false);
                    if (_disposed)
                    {
                        return;
                    }

                    string? detected = null;
                    if (!string.IsNullOrWhiteSpace(driveName))
                    {
                        var candidate = NormalizeDriveRoot(driveName);
                        if (IsSonyCard(candidate))
                        {
                            detected = candidate;
                        }
                    }

                    detected ??= FindFirstSonyCard();
                    if (detected is not null)
                    {
                        CardArrived?.Invoke(this, detected);
                    }
                });
            }
            else if (eventType == 3) // Removal
            {
                _ = Task.Run(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    var remaining = FindFirstSonyCard();
                    CardRemoved?.Invoke(this, remaining);
                });
            }
        }
        catch
        {
            // Ignore malformed WMI events.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_watcher is not null)
        {
            try
            {
                _watcher.EventArrived -= OnVolumeEventArrived;
                _watcher.Stop();
                _watcher.Dispose();
            }
            catch
            {
                // Ignore cleanup errors.
            }
            finally
            {
                _watcher = null;
            }
        }
    }
}
