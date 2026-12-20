using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SonyZVE10AutoCopy.Services;

public sealed class DriveEjectService
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;

    private const uint FSCTL_LOCK_VOLUME = 0x00090018;
    private const uint FSCTL_DISMOUNT_VOLUME = 0x00090020;
    private const uint IOCTL_STORAGE_MEDIA_REMOVAL = 0x002D4804;
    private const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    public Task<bool> EjectAsync(string driveRoot)
    {
        return Task.Run(() => EjectDrive(driveRoot));
    }

    private static bool EjectDrive(string driveRoot)
    {
        if (string.IsNullOrWhiteSpace(driveRoot))
        {
            return false;
        }

        var driveLetter = driveRoot.Trim().TrimEnd('\\');
        if (!driveLetter.EndsWith(':'))
        {
            driveLetter += ":";
        }

        var volumePath = $@"\\.\{driveLetter}";

        // Attempt 1: Native Win32 DeviceIoControl (lock, dismount, allow removal, eject)
        if (TryWin32Eject(volumePath))
        {
            return true;
        }

        // Attempt 2: Windows Shell Eject verb (handles USB Mass Storage devices & readers cleanly)
        if (TryShellEject(driveLetter))
        {
            Thread.Sleep(700);
            try
            {
                var info = new DriveInfo(driveLetter);
                if (!info.IsReady)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryWin32Eject(string volumePath)
    {
        using var handle = CreateFile(
            volumePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            return false;
        }

        bool locked = false;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (DeviceIoControl(handle, FSCTL_LOCK_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                locked = true;
                break;
            }

            Thread.Sleep(250);
        }

        if (!locked)
        {
            return false;
        }

        if (!DeviceIoControl(handle, FSCTL_DISMOUNT_VOLUME, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
        {
            return false;
        }

        // Allow media removal (PREVENT_MEDIA_REMOVAL struct = 1 byte of 0)
        var preventPtr = Marshal.AllocHGlobal(1);
        try
        {
            Marshal.WriteByte(preventPtr, 0);
            DeviceIoControl(handle, IOCTL_STORAGE_MEDIA_REMOVAL, preventPtr, 1, IntPtr.Zero, 0, out _, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(preventPtr);
        }

        return DeviceIoControl(handle, IOCTL_STORAGE_EJECT_MEDIA, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
    }

    private static bool TryShellEject(string driveLetter)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return false;
            }

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return false;
            }

            try
            {
                dynamic? myComputer = shell.NameSpace(17); // ssfDRIVES
                dynamic? driveItem = myComputer?.ParseName(driveLetter + "\\");
                if (driveItem is null)
                {
                    return false;
                }

                driveItem.InvokeVerb("Eject");
                return true;
            }
            finally
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
        catch
        {
            return false;
        }
    }
}
