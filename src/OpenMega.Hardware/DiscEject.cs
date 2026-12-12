using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OpenMega.Hardware;

/// <summary>
/// Ejects a disc the way Windows does (File Explorer's "Eject"): through the drive's standard
/// storage interface, nothing Remix-specific.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class DiscEject
{
    private const uint FSCTL_LOCK_VOLUME = 0x90018, FSCTL_DISMOUNT_VOLUME = 0x90020;
    private const uint IOCTL_STORAGE_MEDIA_REMOVAL = 0x2D4804, IOCTL_STORAGE_EJECT_MEDIA = 0x2D4808;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, ref byte inBuffer, int inSize,
        nint outBuffer, int outSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, nint inBuffer, int inSize,
        nint outBuffer, int outSize, out int returned, nint overlapped);

    /// <summary>Ejects the disc in <paramref name="drive"/> ("E:"). Returns null, or what went wrong.</summary>
    public static string? Eject(string drive)
    {
        try
        {
            using var h = File.OpenHandle($@"\\.\{drive.TrimEnd('\\')}", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            // Let Windows finish with the disc first (these can fail if a file on it is open; eject is still tried).
            DeviceIoControl(h, FSCTL_LOCK_VOLUME, 0, 0, 0, 0, out _, 0);
            DeviceIoControl(h, FSCTL_DISMOUNT_VOLUME, 0, 0, 0, 0, out _, 0);
            byte allow = 0; // PreventMediaRemoval = false
            DeviceIoControl(h, IOCTL_STORAGE_MEDIA_REMOVAL, ref allow, 1, 0, 0, out _, 0);
            if (DeviceIoControl(h, IOCTL_STORAGE_EJECT_MEDIA, 0, 0, 0, 0, out _, 0)) return null;
            return $"The drive didn't eject (error {Marshal.GetLastPInvokeError()}). Is something using the disc?";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Couldn't reach the disc drive: " + ex.Message;
        }
    }
}
