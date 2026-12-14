#:property AllowUnsafeBlocks=true
#:package System.IO.Ports@11.0.1
// Backs up the Remix's firmware through its own DFU (USB firmware update) interface, READ-ONLY:
//   DFU_GETSTATUS / DFU_GETSTATE (read), DFU_DETACH (restart into update mode), DFU_UPLOAD (read firmware),
//   DFU_ABORT (cancel back to idle). DFU_DNLOAD (write) is not in this program.
// Run: dotnet run tools/remix/BackupRemixFirmware.cs -- <output folder>
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

var outDir = args.Length > 0 ? args[0] : @"F:\OpenMega\Backups";
Directory.CreateDirectory(outDir);
var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
var logPath = Path.Combine(outDir, $"remix-firmware-{stamp}.log");
void Log(string s) { var line = $"{DateTime.Now:HH:mm:ss.fff} {s}"; Console.WriteLine(line); File.AppendAllText(logPath, line + Environment.NewLine); }

const byte DETACH = 0, UPLOAD = 2, GETSTATUS = 3, ABORT = 6;
string[] States = ["appIDLE", "appDETACH", "dfuIDLE", "dfuDNLOAD-SYNC", "dfuDNBUSY", "dfuDNLOAD-IDLE", "dfuMANIFEST-SYNC", "dfuMANIFEST", "dfuMANIFEST-WAIT-RESET", "dfuUPLOAD-IDLE", "dfuERROR"];

// 1. The runtime DFU interface: the FT930's interface 7.
var before = Ftdi();
Log("FTDI devices now: " + string.Join(", ", before));
var runtime = before.FirstOrDefault(i => i.Contains("PID_603A&MI_07", StringComparison.OrdinalIgnoreCase));
System.IO.Ports.SerialPort? control = null;
if (runtime is null)
{
    // Start the multi-port chip as Open-Mega and the Polymega app do: wake pulse on the FT232R, then 02 01.
    var com = ComPortOf("VID_0403+PID_6001") ?? throw new Exception("The Remix's control port (FT232R) isn't there.");
    Log($"starting the Remix's multi-port chip via {com}: wake pulse, 02 01");
    control = new System.IO.Ports.SerialPort(com, 115200, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One)
    { Handshake = System.IO.Ports.Handshake.None, DtrEnable = true, RtsEnable = true, ReadTimeout = 50, WriteTimeout = 200 };
    control.Open();
    Thread.Sleep(300); control.RtsEnable = false; Thread.Sleep(1000); control.RtsEnable = true;
    Thread.Sleep(2500); Log("remix said: " + Text(control.ReadExisting()));
    control.Write([0x02, 0x01], 0, 2);
    for (var i = 0; i < 40 && runtime is null; i++)
    {
        Thread.Sleep(500);
        if (control.BytesToRead > 0) Log("remix said: " + Text(control.ReadExisting()));
        runtime = Ftdi().FirstOrDefault(id => id.Contains("PID_603A&MI_07", StringComparison.OrdinalIgnoreCase));
    }
    if (runtime is null) throw new Exception("The update interface didn't appear after 02 01.");
    before = Ftdi();
    Thread.Sleep(1000);
}
Log("update interface: " + runtime);
using (var dev = Usb.Open(runtime))
{
    var (status, state) = GetStatus(dev, 7);
    Log($"runtime status={status} state={States.ElementAtOrDefault(state) ?? state.ToString()}");
    if (state != 0) throw new Exception("The update interface isn't idle; stopping without changing anything.");
    Log("DFU_DETACH (restart into update mode)");
    try { dev.Control(0x21, DETACH, 1000, 7, []); } catch (Exception e) { Log("detach answer: " + e.Message + " (normal when the device restarts at once)"); }
}
// 2. Watch the chip restart, then find the interface that reports update mode (dfuIDLE): a new device,
//    or the same interface 7 if update mode keeps the same USB identity.
var composite = before.FirstOrDefault(id => id.Contains("PID_603A\\", StringComparison.OrdinalIgnoreCase));
var wasPresent = true; var sw = System.Diagnostics.Stopwatch.StartNew();
var seenNew = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
string? dfuEarly = null;
while (sw.ElapsedMilliseconds < 90000 && dfuEarly is null)
{
    foreach (var id in Ftdi().Except(before, StringComparer.OrdinalIgnoreCase))
        if (seenNew.Add(id)) { Log($"NEW device after {sw.ElapsedMilliseconds} ms: {id} (WinUSB {(Usb.InterfaceGuid(id) ?? "none")})"); if (Usb.InterfaceGuid(id) != null) dfuEarly = id; }
    var present = composite != null && Usb.IsPresent(composite);
    if (present != wasPresent) { Log($"{composite} {(present ? "back" : "gone")} after {sw.ElapsedMilliseconds} ms"); wasPresent = present; }
    if (present && sw.ElapsedMilliseconds > 1000) break;
    Thread.Sleep(50);
}
string? dfu = null;
for (var tries = 0; tries < 30 && dfu is null; tries++)
{
Thread.Sleep(500);
var candidates = Ftdi().Except(before, StringComparer.OrdinalIgnoreCase).Concat(dfuEarly is null ? [] : new[] { dfuEarly }).Append(runtime).Distinct(StringComparer.OrdinalIgnoreCase).Where(id => Usb.InterfaceGuid(id) != null).ToList();
Log("candidates: " + string.Join(", ", candidates));
foreach (var id in candidates)
{
    try
    {
        using var d = Usb.Open(id);
        var cfg = d.ConfigDescriptor();
        int iface = 7;
        for (var i = 0; i + 1 < cfg.Length && cfg[i] > 0; i += cfg[i])
            if (cfg[i + 1] == 4 && cfg[i + 5] == 0xFE && cfg[i + 6] == 1) { iface = cfg[i + 2]; Log($"{id}: DFU interface {iface} protocol {cfg[i + 7]} (1 = normal mode, 2 = update mode)"); }
        var (st, state) = GetStatus(d, iface);
        Log($"{id}: status={st} state={States.ElementAtOrDefault(state) ?? state.ToString()}");
        if (state is 2 or 10) { dfu = id; break; }
    }
    catch (Exception e) { Log($"{id}: {e.Message}"); }
}
}
if (dfu is null) throw new Exception("The Remix didn't go into update mode. It's still in normal mode; nothing was changed.");
Log("update-mode device: " + dfu);

using (var dev = Usb.Open(dfu))
{
    // wTransferSize and the interface number from its configuration descriptor
    var cfg = dev.ConfigDescriptor();
    int iface = 0, xfer = 256;
    for (var i = 0; i + 1 < cfg.Length && cfg[i] > 0; i += cfg[i])
    {
        if (cfg[i + 1] == 4 && cfg[i + 5] == 0xFE && cfg[i + 6] == 1) iface = cfg[i + 2];
        if (cfg[i + 1] == 0x21) { xfer = cfg[i + 5] | cfg[i + 6] << 8; Log($"DFU functional descriptor: attrs 0x{cfg[i + 2]:X2} transfer {xfer}"); }
    }
    Log($"config descriptor {Convert.ToHexString(cfg)}");
    var (status, state) = GetStatus(dev, iface);
    Log($"update-mode status={status} state={States.ElementAtOrDefault(state) ?? state.ToString()}");
    if (state == 10) { dev.Control(0x21, 4 /*CLRSTATUS*/, 0, iface, []); (status, state) = GetStatus(dev, iface); Log($"after clear: state={States.ElementAtOrDefault(state)}"); }
    if (state != 2) throw new Exception("Not idle in update mode; stopping.");

    // 3. Read the firmware block by block until a short block.
    var image = new MemoryStream();
    for (ushort block = 0; block < 65535; block++)
    {
        var data = dev.ControlIn(0xA1, UPLOAD, block, iface, xfer);
        image.Write(data);
        if (block % 64 == 0) Log($"block {block}: {image.Length / 1024} KB");
        if (data.Length < xfer) break;
        if (image.Length >= 16 * 1024 * 1024) { Log("stopping at 16 MB"); break; }
    }
    try { dev.Control(0x21, ABORT, 0, iface, []); } catch (Exception e) { Log("abort: " + e.Message); }
    var bytes = image.ToArray();
    var file = Path.Combine(outDir, $"remix-firmware-{stamp}.bin");
    File.WriteAllBytes(file, bytes);
    var blank = bytes.All(b => b == 0xFF) || bytes.All(b => b == 0);
    Log($"saved {bytes.Length} bytes to {file}; SHA-256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}; {(blank ? "ALL BLANK (read-protected)" : $"{bytes.Count(b => b != 0xFF && b != 0)} non-blank bytes")}");
    Log("first 64 bytes: " + Convert.ToHexString(bytes, 0, Math.Min(64, bytes.Length)));
}
Log("Done. Unplug the Remix for a few seconds and plug it back in to start it normally.");

(int Status, int State) GetStatus(Usb dev, int iface)
{
    var r = dev.ControlIn(0xA1, GETSTATUS, 0, iface, 6);
    if (r.Length < 6) throw new Exception("short GETSTATUS");
    var poll = r[1] | r[2] << 8 | r[3] << 16;
    if (poll > 0) Thread.Sleep(Math.Min(poll, 2000));
    return (r[0], r[4]);
}

static string Text(string s) => new(s.Select(c => c >= ' ' && c < 127 ? c : '.').ToArray());

static string? ComPortOf(string vidPid)
{
    using var bus = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\FTDIBUS");
    if (bus is null) return null;
    foreach (var dev in bus.GetSubKeyNames().Where(n => n.StartsWith(vidPid, StringComparison.OrdinalIgnoreCase)))
        using (var k = bus.OpenSubKey(dev)!)
            foreach (var inst in k.GetSubKeyNames())
                if (Usb.IsPresent($@"FTDIBUS\{dev}\{inst}"))
                    using (var p = k.OpenSubKey($@"{inst}\Device Parameters"))
                        if (p?.GetValue("PortName") is string port) return port;
    return null;
}

static List<string> Ftdi()
{
    using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB")!;
    var list = new List<string>();
    foreach (var hw in usb.GetSubKeyNames().Where(n => n.StartsWith("VID_", StringComparison.OrdinalIgnoreCase)))
        using (var k = usb.OpenSubKey(hw)!)
            foreach (var inst in k.GetSubKeyNames())
                if (Usb.IsPresent($@"USB\{hw}\{inst}")) list.Add($@"USB\{hw}\{inst}");
    return list;
}

sealed class Usb : IDisposable
{
    private readonly SafeFileHandle _file;
    private readonly IntPtr _winusb;
    private Usb(SafeFileHandle f, IntPtr w) { _file = f; _winusb = w; }

    public static string? InterfaceGuid(string instanceId)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instanceId}\Device Parameters");
        return (k?.GetValue("DeviceInterfaceGUIDs") as string[])?.FirstOrDefault() ?? k?.GetValue("DeviceInterfaceGUID") as string;
    }

    public static bool IsPresent(string instanceId) =>
        CM_Locate_DevNodeW(out _, instanceId, 0) == 0;

    public static Usb Open(string instanceId)
    {
        var guid = new Guid(InterfaceGuid(instanceId) ?? throw new Exception("no WinUSB interface GUID for " + instanceId));
        var set = SetupDiGetClassDevsW(ref guid, null, IntPtr.Zero, 0x12);
        try
        {
            var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifd); i++)
            {
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                SetupDiGetDeviceInterfaceDetailW(set, ref ifd, IntPtr.Zero, 0, out var need, ref info);
                var buf = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifd, buf, need, out _, ref info)) continue;
                    var path = Marshal.PtrToStringUni(buf + 4)!;
                    var idBuf = new char[512];
                    CM_Get_Device_IDW(info.DevInst, idBuf, idBuf.Length, 0);
                    var id = new string(idBuf).TrimEnd('\0');
                    if (!id.Equals(instanceId, StringComparison.OrdinalIgnoreCase)) continue;
                    var f = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000080, IntPtr.Zero);
                    if (f.IsInvalid) throw new Win32Exception();
                    if (!WinUsb_Initialize(f, out var w)) { var e = new Win32Exception(); f.Dispose(); throw e; }
                    return new Usb(f, w);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        throw new Exception("couldn't open " + instanceId);
    }

    /// <summary>Asks the USB hub above this device to cycle its port (like a replug, without losing power).</summary>
    public static string CyclePort(string instanceId)
    {
        if (CM_Locate_DevNodeW(out var node, instanceId, 0) != 0) throw new Exception("device not found");
        uint port = 0, size = 4;
        if (CM_Get_DevNode_Registry_PropertyW(node, 0x1D /*CM_DRP_ADDRESS*/, out _, ref port, ref size, 0) != 0) throw new Exception("no port number");
        if (CM_Get_Parent(out var parent, node, 0) != 0) throw new Exception("no parent hub");
        var idBuf = new char[512];
        CM_Get_Device_IDW(parent, idBuf, idBuf.Length, 0);
        var hubId = new string(idBuf).TrimEnd('\0');
        var hubGuid = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        var set = SetupDiGetClassDevsW(ref hubGuid, null, IntPtr.Zero, 0x12);
        try
        {
            var ifd = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hubGuid, i, ref ifd); i++)
            {
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                SetupDiGetDeviceInterfaceDetailW(set, ref ifd, IntPtr.Zero, 0, out var need, ref info);
                var buf = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifd, buf, need, out _, ref info)) continue;
                    var b2 = new char[512];
                    CM_Get_Device_IDW(info.DevInst, b2, b2.Length, 0);
                    if (!new string(b2).TrimEnd('\0').Equals(hubId, StringComparison.OrdinalIgnoreCase)) continue;
                    using var hub = CreateFileW(Marshal.PtrToStringUni(buf + 4)!, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (hub.IsInvalid) throw new Win32Exception();
                    var p = new uint[] { port, 0 };
                    if (!DeviceIoControl(hub, 0x00220444 /*IOCTL_USB_HUB_CYCLE_PORT*/, p, 8, p, 8, out _, IntPtr.Zero)) throw new Win32Exception();
                    return $"hub {hubId} port {port} cycled (status {p[1]})";
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        throw new Exception("hub " + hubId + " not found");
    }

    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_Registry_PropertyW(uint node, uint prop, out uint type, ref uint value, ref uint size, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, uint[] inBuf, uint inSize, uint[] outBuf, uint outSize, out uint got, IntPtr o);

    public void Control(byte type, byte request, int value, int index, byte[] data)
    {
        if (request == 1) throw new InvalidOperationException("DFU_DNLOAD (firmware write) is not allowed in this program.");
        var setup = new WINUSB_SETUP_PACKET { RequestType = type, Request = request, Value = (ushort)value, Index = (ushort)index, Length = (ushort)data.Length };
        if (!WinUsb_ControlTransfer(_winusb, setup, data, (uint)data.Length, out _, IntPtr.Zero)) throw new Win32Exception();
    }

    public byte[] ControlIn(byte type, byte request, int value, int index, int length)
    {
        var buf = new byte[length];
        var setup = new WINUSB_SETUP_PACKET { RequestType = type, Request = request, Value = (ushort)value, Index = (ushort)index, Length = (ushort)length };
        if (!WinUsb_ControlTransfer(_winusb, setup, buf, (uint)length, out var got, IntPtr.Zero)) throw new Win32Exception();
        return buf[..(int)got];
    }

    public byte[] ConfigDescriptor()
    {
        var buf = new byte[1024];
        if (!WinUsb_GetDescriptor(_winusb, 2, 0, 0, buf, (uint)buf.Length, out var got)) throw new Win32Exception();
        return buf[..(int)got];
    }

    public void Dispose() { WinUsb_Free(_winusb); _file.Dispose(); }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WINUSB_SETUP_PACKET { public byte RequestType, Request; public ushort Value, Index, Length; }
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public uint Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, string? e, IntPtr h, uint f);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, uint size, out uint need, ref SP_DEVINFO_DATA info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint devInst, char[] buf, int len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint devInst, string id, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_Initialize(SafeFileHandle f, out IntPtr h);
    [DllImport("winusb.dll")] static extern bool WinUsb_Free(IntPtr h);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_ControlTransfer(IntPtr h, WINUSB_SETUP_PACKET s, byte[] b, uint len, out uint got, IntPtr o);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_GetDescriptor(IntPtr h, byte type, byte index, ushort lang, byte[] b, uint len, out uint got);
}
