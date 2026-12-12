using System.Management;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using OpenMega.Core.Hardware;

namespace OpenMega.Hardware;

/// <summary>
/// Polymega Remix support (detection only).
///
/// Observed on a real Remix (Windows device tree):
///   USB hub (VID 1A40 PID 0101)                      ← the Remix's internal hub
///    ├─ USB-SATA bridge (VID 13FD PID 0840) → DVD drive
///    └─ USB hub (VID 1A40 PID 0101)
///        ├─ FTDI FT232R serial (VID 0403 PID 6001)   ← always present while connected
///        └─ FTDI FT930 (VID 0403 PID 603A)            ← multi-port + DFU; appeared only
///                                                        some time after the Polymega app started
///
/// The Remix is recognised by that layout: the hub that holds the DVD bridge, plus an FTDI
/// serial device in the same hub tree. This extension only reads the Windows device list
/// and the disc in the drive. It never opens the COM ports or sends anything to the device.
/// Element Module (cartridge) access needs the Remix protocol, which is not publicly
/// documented, so it is reported as "not available yet".
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class RemixExtension : IHardwareExtension
{
    private const string DriveBridgePrefix = @"USB\VID_13FD&PID_0840\";
    private const string RemixHubPrefix = @"USB\VID_1A40&PID_0101\";
    private const string Ft232Prefix = @"USB\VID_0403&PID_6001\";
    private const string Ft930Prefix = @"USB\VID_0403&PID_603A\";

    public string Id => "remix";
    public string DisplayName => "Polymega Remix";

    private readonly Func<bool> _linkEnabled;

    /// <param name="linkEnabled">Whether OpenMega may talk to the Remix (module detection, controller ports).</param>
    public RemixExtension(Func<bool>? linkEnabled = null) => _linkEnabled = linkEnabled ?? (() => false);

    /// <summary>The serial link to the Remix; opened by <see cref="Scan"/> when allowed.</summary>
    public RemixLink Link { get; } = new();

    public static bool PolymegaAppRunning => System.Diagnostics.Process.GetProcessesByName("PolymegaApp").Length > 0;

    public HardwareSnapshot Scan()
    {
        var devices = QueryDevices();

        // 1. The Remix hub = the hub the DVD bridge hangs off.
        var bridge = devices.FirstOrDefault(d => d.Id.StartsWith(DriveBridgePrefix, StringComparison.OrdinalIgnoreCase));
        var remixHub = bridge is null ? null : DeviceTree.GetParent(bridge.Id);
        if (remixHub != null && !remixHub.StartsWith(RemixHubPrefix, StringComparison.OrdinalIgnoreCase))
            remixHub = null; // a drive with this bridge that isn't inside a Remix

        // 2. Everything that lives under that hub.
        bool InRemix(PnpDevice d) =>
            remixHub != null && DeviceTree.GetAncestors(d.Id).Any(a => a.Equals(remixHub, StringComparison.OrdinalIgnoreCase));
        var inside = remixHub is null ? [] : devices.Where(InRemix).ToList();

        var ft232 = inside.FirstOrDefault(d => d.Id.StartsWith(Ft232Prefix, StringComparison.OrdinalIgnoreCase));
        var ft930 = inside.FirstOrDefault(d => d.Id.StartsWith(Ft930Prefix, StringComparison.OrdinalIgnoreCase));
        string Ports(string pid) => string.Join(", ", inside
            .Where(d => d.Id.StartsWith(@"FTDIBUS\VID_0403+PID_" + pid, StringComparison.OrdinalIgnoreCase))
            .Select(d => ComPort().Match(d.Name) is { Success: true } m ? m.Groups[1].Value : d.Name)
            .OrderBy(p => p.Length).ThenBy(p => p));
        var hasDfu = inside.Any(d => d.Id.Contains("PID_603A&MI_07", StringComparison.OrdinalIgnoreCase));

        var drive = bridge is null ? null : QueryOpticalDrives()
            .FirstOrDefault(c => c.PnpId.Contains(bridge.Id[DriveBridgePrefix.Length..], StringComparison.OrdinalIgnoreCase));

        var connected = remixHub != null && ft232 != null;

        DiscInfo? disc = null;
        if (drive is { MediaLoaded: true, Letter: { } letter })
            disc = DiscIdentifier.Identify(letter + @"\");

        var ft232Ports = Ports("6001");
        var ft930Ports = Ports("603A");

        // The link: only while connected, allowed, and the Polymega app isn't using the Remix.
        var polymega = PolymegaAppRunning;
        var controlPort = ft232Ports.Split(", ", StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(p => p.StartsWith("COM"));
        if (connected && controlPort != null && _linkEnabled() && !polymega) Link.Open(controlPort, ft232!.Id[Ft232Prefix.Length..]);
        else if (Link.IsOpen) Link.Close();

        var (moduleSystem, moduleName) = RemixLink.DescribeModule(Link.ModuleType);
        string linkDetail;
        bool linkOk = Link.IsOpen && Link.ModuleType != null;
        if (polymega) linkDetail = "The Polymega app is using the Remix. OpenMega reconnects when it closes.";
        else if (!_linkEnabled()) linkDetail = "Off. Turn on “Module loader” in Settings to use modules and controller ports.";
        else if (!connected) linkDetail = "Not connected";
        else if (Link.ModuleType is { } mt)
            linkDetail = $"{(moduleName != null ? moduleName + " · " : "")}{mt} module · {(Link.CartridgeInserted ? "cartridge inserted" : "no cartridge")}";
        else if (Link.IsOpen) linkDetail = "Connecting…";
        else linkDetail = Link.LastError is { } err ? "Couldn't connect: " + err : "Waiting…";

        var pads = Link.IsOpen && Link.ConnectedPorts.Count > 0
            ? string.Join(", ", Link.ConnectedPorts.Select(p => $"Port {p}")) + (Link.ConnectedPorts.Count == 1 ? " · controller connected" : " · controllers connected")
            : Link.IsOpen ? "No controller plugged in" : "—";
        var components = new List<HardwareComponent>
        {
            new("Remix USB hub", remixHub != null ? "Detected" : "Not detected. Check the USB cable and power.", remixHub != null),
            new("Serial controller",
                ft232 != null ? $"FTDI FT232R · {(ft232Ports.Length > 0 ? ft232Ports : "no COM port")} · serial {ft232.Id[Ft232Prefix.Length..]}" : "Not detected",
                ft232 != null),
            new("Multi-port interface",
                ft930 != null
                    ? $"FTDI FT930 · {(ft930Ports.Length > 0 ? ft930Ports : "no COM ports")}{(hasDfu ? " · firmware (DFU) interface" : "")}"
                    : "Idle. Only used to read cartridges, which OpenMega doesn't do.",
                ft930 != null),
            new("Optical drive",
                drive is null ? "Not detected"
                    : $"{drive.Name.Replace(" USB Device", "")} · {drive.Letter ?? "no letter"} · {(drive.MediaLoaded ? "disc inserted" : "empty")}",
                drive != null),
            new("Element Module", linkDetail, linkOk),
            new("Module controller ports", pads, Link.IsOpen && Link.ConnectedPorts.Count > 0),
        };

        var summary = connected ? "Connected"
            : remixHub != null ? "Partly detected (drive only)"
            : "Not connected";

        return new HardwareSnapshot(Id, DisplayName, connected, summary, components, disc, DateTime.Now)
        {
            Cartridge = Link.IsOpen && Link.ModuleType is { } type
                ? new CartridgeInfo(type, moduleName, moduleSystem, Link.CartridgeInserted)
                : null,
        };
    }

    private sealed record PnpDevice(string Id, string Name);
    private sealed record OpticalDrive(string Name, string? Letter, string PnpId, bool MediaLoaded);

    private static List<PnpDevice> QueryDevices()
    {
        // Filter in code: WQL LIKE treats '_' and '[' specially, and these IDs contain them.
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
