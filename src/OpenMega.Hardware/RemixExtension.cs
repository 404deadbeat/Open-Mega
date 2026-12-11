using System.Management;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using OpenMega.Core.Hardware;

namespace OpenMega.Hardware;

/// <summary>
/// Polymega Remix support (detection only).
///
/// What Windows shows for a Remix:
///  - an FTDI FT930 composite USB device (VID 0403, PID 603A) with several virtual COM
///    ports and a DFU (firmware update) interface — the Remix controller;
///  - a USB optical drive behind a USB-SATA bridge (VID 13FD, PID 0840).
///
/// This extension only reads the Windows device list and the disc in the drive. It never
/// opens the COM ports or sends anything to the device, so it can run alongside the
/// Polymega app. Element Module (cartridge) access needs the Remix protocol, which is not
/// publicly documented, so it is reported as "not available yet".
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class RemixExtension : IHardwareExtension
{
    private const string ControllerPrefix = @"USB\VID_0403&PID_603A\";
    private const string PortPrefix = @"FTDIBUS\VID_0403+PID_603A";
    private const string DfuMarker = "PID_603A&MI_07";
    private const string DriveBridgePrefix = @"USB\VID_13FD&PID_0840\";

    public string Id => "remix";
    public string DisplayName => "Polymega Remix";

    public HardwareSnapshot Scan()
    {
        var devices = QueryDevices();

        var controller = devices.FirstOrDefault(d => d.Id.StartsWith(ControllerPrefix, StringComparison.OrdinalIgnoreCase));
        var ports = devices
            .Where(d => d.Id.StartsWith(PortPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(d => ComPort().Match(d.Name) is { Success: true } m ? m.Groups[1].Value : d.Name)
            .OrderBy(p => p.Length).ThenBy(p => p)
            .ToList();
        var hasDfu = devices.Any(d => d.Id.Contains(DfuMarker, StringComparison.OrdinalIgnoreCase));

        var bridgeSerials = devices
            .Where(d => d.Id.StartsWith(DriveBridgePrefix, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Id[DriveBridgePrefix.Length..])
            .ToList();
        var drive = QueryOpticalDrives()
            .FirstOrDefault(c => bridgeSerials.Any(s => c.PnpId.Contains(s, StringComparison.OrdinalIgnoreCase)));

        var connected = controller != null;
        var serial = controller?.Id[ControllerPrefix.Length..];

        DiscInfo? disc = null;
        if (drive is { MediaLoaded: true, Letter: { } letter })
            disc = DiscIdentifier.Identify(letter + @"\");

        var components = new List<HardwareComponent>
        {
            new("Remix controller",
                connected ? $"FTDI FT930 · serial {serial}" : "Not detected. Check the USB cable and power.",
                connected),
            new("Serial interfaces",
                ports.Count > 0 ? string.Join(", ", ports) : "None",
                ports.Count > 0),
            new("Firmware interface", hasDfu ? "DFU runtime present" : "Not detected", hasDfu),
            new("Optical drive",
                drive is null ? "Not detected"
                    : $"{drive.Name.Replace(" USB Device", "")} · {drive.Letter ?? "no letter"} · {(drive.MediaLoaded ? "disc inserted" : "empty")}",
                drive != null),
            new("Element Modules (cartridges)",
                "Not available yet. Needs the Remix protocol, which isn't publicly documented.",
                false, IsPlanned: true),
        };

        var summary = (connected, drive != null) switch
        {
            (true, _) => "Connected",
            (false, true) => "Controller not detected (drive only)",
            _ => "Not connected",
        };

        return new HardwareSnapshot(Id, DisplayName, connected, summary, components, disc, DateTime.Now);
    }

    private sealed record PnpDevice(string Id, string Name);
    private sealed record OpticalDrive(string Name, string? Letter, string PnpId, bool MediaLoaded);

    private static List<PnpDevice> QueryDevices()
    {
        // Filtering in code: WQL LIKE treats '_' and '[' specially, which these IDs contain.
        using var s = new ManagementObjectSearcher("SELECT DeviceID, Name FROM Win32_PnPEntity");
        var list = new List<PnpDevice>();
        foreach (var o in s.Get())
            using (o)
            {
                var id = o["DeviceID"] as string ?? "";
                if (id.Contains("VID_0403", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("VID_13FD", StringComparison.OrdinalIgnoreCase))
                    list.Add(new PnpDevice(id, o["Name"] as string ?? ""));
            }
        return list;
    }

    private static List<OpticalDrive> QueryOpticalDrives()
    {
        using var s = new ManagementObjectSearcher("SELECT Name, Drive, PNPDeviceID, MediaLoaded FROM Win32_CDROMDrive");
        var list = new List<OpticalDrive>();
        foreach (var o in s.Get())
            using (o)
                list.Add(new OpticalDrive(
                    o["Name"] as string ?? "Optical drive",
                    o["Drive"] as string,
                    o["PNPDeviceID"] as string ?? "",
                    o["MediaLoaded"] as bool? ?? false));
        return list;
    }

    [GeneratedRegex(@"\((COM\d+)\)")]
    private static partial Regex ComPort();
}
