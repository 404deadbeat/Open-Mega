using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenMega.App.Services;

/// <summary>
/// The screens on this PC and the resolutions each can show. A full-screen resolution change is
/// temporary (Windows' CDS_FULLSCREEN): it is undone when OpenMega puts it back or exits.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class DisplayModes
{
    public sealed record Display(string Device, int Number, bool Primary, int X, int Y, int Width, int Height, int Hz)
    {
        public string Label => $"Screen {Number} · {Width} × {Height}{(Primary ? " (main)" : "")}";
    }

    public readonly record struct Mode(int Width, int Height, int Hz)
    {
        public string Label => $"{Width} × {Height} · {Hz} Hz";
        public string Key => $"{Width}x{Height}@{Hz}";

        public static Mode? Parse(string? key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            var p = key.Split('x', '@');
            return p.Length == 3 && int.TryParse(p[0], out var w) && int.TryParse(p[1], out var h) && int.TryParse(p[2], out var hz)
                ? new Mode(w, h, hz) : null;
        }
    }

    private static readonly HashSet<string> Changed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Screens that are part of the desktop, main screen first.</summary>
    public static List<Display> All()
    {
        var list = new List<Display>();
        var dd = new DisplayDevice { cb = (uint)sizeof(DisplayDevice) };
        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++, dd = new DisplayDevice { cb = (uint)sizeof(DisplayDevice) })
        {
            if ((dd.StateFlags & AttachedToDesktop) == 0) continue;
            var name = new string(dd.DeviceName);
            var dm = new DevMode { dmSize = (ushort)sizeof(DevMode) };
            if (!EnumDisplaySettingsW(name, CurrentSettings, ref dm)) continue;
            list.Add(new Display(name, 0, (dd.StateFlags & PrimaryDevice) != 0,
                dm.dmPositionX, dm.dmPositionY, (int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency));
        }
        return list.OrderByDescending(d => d.Primary).ThenBy(d => d.X).ThenBy(d => d.Y)
                   .Select((d, i) => d with { Number = i + 1 }).ToList();
    }

    public static Display? Find(string? device)
    {
        var all = All();
        return all.FirstOrDefault(d => string.Equals(d.Device, device, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
    }

    /// <summary>The screen's resolution in Windows' own settings (what "Desktop" means).</summary>
    public static Mode? DesktopMode(string device)
    {
        var dm = new DevMode { dmSize = (ushort)sizeof(DevMode) };
        return EnumDisplaySettingsW(device, RegistrySettings, ref dm)
            ? new Mode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency) : null;
    }

    /// <summary>Every 32-bit colour mode the screen offers at 640 × 480 or more, biggest first.</summary>
    public static List<Mode> ModesFor(string device)
    {
        var set = new HashSet<Mode>();
        var dm = new DevMode { dmSize = (ushort)sizeof(DevMode) };
        for (var i = 0; EnumDisplaySettingsW(device, i, ref dm); i++)
            if (dm.dmBitsPerPel == 32 && dm.dmPelsWidth >= 640 && dm.dmPelsHeight >= 480 && dm.dmDisplayFrequency > 1)
                set.Add(new Mode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency));
        return set.OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz).ToList();
    }

    /// <summary>Switches the screen to <paramref name="mode"/> until <see cref="Restore"/>. Null when it worked, else why not.</summary>
    public static string? Set(string device, Mode mode)
    {
        var dm = new DevMode
        {
            dmSize = (ushort)sizeof(DevMode),
            dmPelsWidth = (uint)mode.Width,
            dmPelsHeight = (uint)mode.Height,
            dmDisplayFrequency = (uint)mode.Hz,
            dmBitsPerPel = 32,
            dmFields = FieldWidth | FieldHeight | FieldFrequency | FieldBitsPerPel,
        };
        var test = ChangeDisplaySettingsExW(device, &dm, 0, CdsTest, 0);
        if (test != 0) return $"This screen can't show {mode.Label} (Windows said {test}).";
        var result = ChangeDisplaySettingsExW(device, &dm, 0, CdsFullscreen, 0);
        if (result != 0) return $"Windows couldn't change the resolution ({result}).";
        Changed.Add(device);
        return null;
    }

    /// <summary>Puts the screen back to its Windows resolution, if OpenMega changed it.</summary>
    public static void Restore(string device)
    {
        if (!Changed.Remove(device)) return;
        ChangeDisplaySettingsExW(device, null, 0, 0, 0);
    }

    public static void RestoreAll()
    {
        foreach (var d in Changed.ToList()) Restore(d);
    }

    public static bool IsChanged(string device) => Changed.Contains(device);

    private const uint AttachedToDesktop = 0x1, PrimaryDevice = 0x4;
    private const int CurrentSettings = -1, RegistrySettings = -2;
    private const uint CdsTest = 0x2, CdsFullscreen = 0x4;
    private const uint FieldBitsPerPel = 0x40000, FieldWidth = 0x80000, FieldHeight = 0x100000, FieldFrequency = 0x400000;

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public uint cb;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceID[128];
        public fixed char DeviceKey[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevMode // DEVMODEW, display fields
    {
        public fixed char dmDeviceName[32];
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        public fixed char dmFormName[32];
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice dd, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettingsW(string device, int mode, ref DevMode dm);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsExW(string device, DevMode* dm, nint hwnd, uint flags, nint param);
}
