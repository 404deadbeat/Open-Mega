#:package System.IO.Ports@11.0.1
// Probes the Polymega Remix's control link (FT232R) for commands the Polymega app never sends, with the
// user's permission (2026-12-13). Never sends 02 xx except the known 02 01 (start the cartridge reader), and
// never touches the DFU (firmware) interface. Every byte in and out is logged.
//   dotnet run tools/remix/ProbeRemix.cs -- scan          read SC64 register area + single-byte opcode scan
//   dotnet run tools/remix/ProbeRemix.cs -- read <hexaddr> <blocks>
using System.IO.Ports;
using System.Text;
using Microsoft.Win32;

var mode = args.ElementAtOrDefault(0) ?? "scan";
var logDir = @"F:\OpenMega\Backups\probe";
Directory.CreateDirectory(logDir);
var logPath = Path.Combine(logDir, $"probe-{mode}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
void Log(string s) { var line = $"{DateTime.Now:HH:mm:ss.fff} {s}"; Console.WriteLine(line); File.AppendAllText(logPath, line + Environment.NewLine); }

var com = PortOf("VID_0403+PID_6001", _ => true) ?? throw new Exception("Remix control port not found");
using var ctl = new SerialPort(com, 115200, Parity.None, 8, StopBits.One)
{ Handshake = Handshake.None, DtrEnable = true, RtsEnable = true, ReadTimeout = 50, WriteTimeout = 500 };
ctl.Open();
Log($"control {com}");
Thread.Sleep(300); ctl.RtsEnable = false; Thread.Sleep(1000); ctl.RtsEnable = true;
Listen(2500, "wake");

void Send(params byte[] b) { ctl.Write(b, 0, b.Length); Log("> " + Convert.ToHexString(b)); }
byte[] Listen(int ms, string what = "")
{
    var got = new List<byte>();
    var until = Environment.TickCount64 + ms;
    while (Environment.TickCount64 < until)
    {
        var n = ctl.BytesToRead;
        if (n > 0) { var b = new byte[n]; var r = ctl.Read(b, 0, n); got.AddRange(b[..r]); until = Math.Max(until, Environment.TickCount64 + 150); }
        else Thread.Sleep(2);
    }
    if (got.Count > 0) Log($"< {what} {Convert.ToHexString(got.ToArray())}  |{Printable(got)}|");
    return got.ToArray();
}
bool Alive()
{
    for (var i = 0; i < 3; i++)
    {
        Send(0x0D);
        var r = Listen(400, "sync");
        if (FindSeq(r, [0x31, 0x04])) return true;
    }
    return false;
}

// Cartridge reader (port A)
SerialPort? data = null;
SerialPort Data()
{
    if (data != null) return data;
    var a = PortOf("VID_0403+PID_603A", id => id.EndsWith('A'));
    if (a is null)
    {
        Send(0x02, 0x01);
        for (var i = 0; i < 30 && a is null; i++) { Listen(500, "start"); a = PortOf("VID_0403+PID_603A", id => id.EndsWith('A')); }
        if (a is null) throw new Exception("port A didn't appear");
        Thread.Sleep(800);
    }
    data = new SerialPort(a, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 500, WriteTimeout = 1000, ReadBufferSize = 1 << 22 };
    data.Open();
    byte[] hello = [.. "PLMEMC"u8, 0];
    data.DiscardInBuffer(); data.Write(hello, 0, hello.Length);
    Thread.Sleep(300);
    var echo = new byte[data.BytesToRead]; data.Read(echo, 0, echo.Length);
    Log($"port {a} hello echo {Convert.ToHexString(echo)}");
    Listen(1500, "begin");
    Send(0x01, 0x01); Listen(700, "ready");
    return data;
}

byte[] Read(uint address, int blocks)
{
    var d = Data();
    d.DiscardInBuffer();
    var addr = address >> 8;
    Send(0x04, (byte)(addr >> 16), (byte)(addr >> 8), (byte)addr);
    Send(0x05, (byte)(blocks >> 8), (byte)blocks);
    Send(0x0A);
    var into = new byte[blocks * 512];
    int got = 0; var last = Environment.TickCount64;
    while (got < into.Length && Environment.TickCount64 - last < 3000)
    {
        var n = d.BytesToRead;
        if (n > 0) { got += d.Read(into, got, Math.Min(n, into.Length - got)); last = Environment.TickCount64; } else Thread.Sleep(1);
    }
    Listen(300, "after read");
    Log($"read 0x{address:X8} x{blocks}: got {got} bytes");
    return into[..got];
}
void Dump(byte[] b, uint baseAddr, int max = 64)
{
    for (var i = 0; i < Math.Min(b.Length, max); i += 16)
        Log($"  {baseAddr + i:X8}: {Convert.ToHexString(b, i, Math.Min(16, b.Length - i))}  |{Printable(b.Skip(i).Take(16))}|");
}

if (mode == "read")
{
    var a = Convert.ToUInt32(args[1], 16); var n = int.Parse(args[2]);
    var b = Read(a, n); Dump(b, a, b.Length);
    File.WriteAllBytes(Path.ChangeExtension(logPath, ".bin"), b);
    return;
}

if (mode == "scan")
{
    Log("== known sync: 0D, 10");
    Send(0x0D); Listen(500, "0D");
    Send(0x10); Listen(500, "10");

    Log("== reads");
    Dump(Read(0x10000000, 1), 0x10000000);
    var regs = Read(0x1FFF0000, 1); Dump(regs, 0x1FFF0000, 512);
    Dump(Read(0x1FFE0000, 1), 0x1FFE0000);

    Log("== single-byte opcode scan (02 skipped)");
    var known = new HashSet<byte> { 0x02, 0x04, 0x05, 0x0A };   // 02 firmware area; 04/05 take args, 0A starts a read
    for (var op = 0; op < 0x40; op++)
    {
        var b = (byte)op;
        if (known.Contains(b)) continue;
        Log($"-- opcode {b:X2}");
        Send(b);
        Listen(800, b.ToString("X2"));
        if (!Alive())
        {
            Log($"!! no sync after {b:X2}; feeding 00 filler bytes");
            var ok = false;
            for (var f = 0; f < 8 && !ok; f++) { Send(0x00); Listen(300, "filler"); ok = Alive(); }
            if (!ok) { Log("!! Remix stopped answering; stopping the scan"); break; }
            Log($"   {b:X2} took argument bytes");
        }
    }
}
if (mode == "reach")
{
    foreach (var a in new uint[] { 0x10000000, 0x14000000, 0x18000000, 0x1C000000, 0x11000000, 0x10100000, 0x101C0000, 0x13FF0000, 0x08000000, 0x05000000, 0x06000000, 0x1FC00000, 0x00000000 })
    {
        var b = Read(a, 1);
        Log($"0x{a:X8}: nonzero={b.Count(x => x != 0)} {Convert.ToHexString(b.AsSpan(0, Math.Min(32, b.Length)))}");
    }
}

if (mode == "raw")
{
    // Each argument is one hex command sent as-is, then 2.5 s of listening (e.g. raw 1400 1401 03).
    foreach (var c in args.Skip(1))
    {
        Send(Convert.FromHexString(c));
        Listen(2500, c);
        if (!Alive()) { Log("!! no sync"); for (var f = 0; f < 64 && !Alive(); f++) Send(0x00); }
    }
}

if (mode == "argcount")
{
    // Sends the opcode, then 00 bytes one at a time until the Remix answers: shows how many argument bytes it takes.
    foreach (var opText in args.Skip(1))
    {
        var op = Convert.ToByte(opText, 16);
        var filler = (byte)0x00;
        Log($"== argcount {op:X2}");
        Send(op);
        var r = Listen(500, "op");
        var n = 0;
        while (r.Length == 0 && n < 600)
        {
            ctl.Write([filler], 0, 1); n++;
            r = Listen(n < 16 ? 250 : 30, $"after {n} arg bytes");
        }
        Log($"{op:X2}: answered after {n} argument bytes: {Convert.ToHexString(r)}");
        Listen(1500, "later");
        if (!Alive()) { Log("!! no sync"); break; }
    }
}

if (mode == "unlock")
{
    // Candidate write: 04 + 15 address (SC64 register page), 05 count, 18 len data (16 zero bytes, then the KEY
    // word at +0x10), then a "go" opcode. The three KEY writes 0, "_UNL", "OCK_" unlock the SC64; success shows as
    // "SCv2" at 0x1FFF000C when read back. Zeros to SCR/DATA0/DATA1 are ignored while the SC64 is locked.
    var gos = args.Skip(1).Select(s => s.Split('+').Select(Convert.FromHexString).ToArray()).ToArray();
    uint[] keys = [0x00000000, 0x5F554E4C, 0x4F434B5F];
    foreach (var go in gos)
    {
        var goName = string.Join("+", go.Select(Convert.ToHexString));
        Log($"== go {goName}");
        foreach (var key in keys)
        {
            byte[] payload = [.. new byte[16], (byte)(key >> 24), (byte)(key >> 16), (byte)(key >> 8), (byte)key];
            Send(0x04, 0x1F, 0xFF, 0x00); Send(0x15, 0x1F, 0xFF, 0x00); Send(0x05, 0x00, 0x01);
            Listen(200, "setup");
            Send([0x18, (byte)payload.Length, .. payload]);
            Listen(400, "18");
            foreach (var step in go) { Send(step); Listen(600, "go"); }
            if (!Alive()) { Log("!! no sync"); for (var f = 0; f < 64 && !Alive(); f++) Send(0x00); }
        }
        var back = Read(0x1FFF0000, 1);
        Log($"go {goName}: regs {Convert.ToHexString(back.AsSpan(0, 32))} ID '{Printable(back.Skip(12).Take(4))}'");
        if (Printable(back.Skip(12).Take(4)) == "SCv2") { Log("!!! SC64 UNLOCKED: write path found"); break; }
    }
}

if (mode == "write-scan")
{
    // For each opcode the scan found: 04/05 set up the SC64 register page (writes there are ignored while it's
    // locked, and a zero KEY write only resets its unlock sequencer), then the opcode, then 512 zero bytes on
    // port A. Watch for text on the control link and whether port A answers.
    var d = Data();
    (byte op, byte[] args)[] tries =
    [
        (0x0B, [0x00]), (0x0C, [0x00]), (0x12, [0x00]), (0x14, [0x00]), (0x0E, []), (0x0F, []), (0x13, []), (0x16, []),
        (0x03, []), (0x09, []), (0x15, [0x00, 0x00, 0x00]),
    ];
    foreach (var (op, a) in tries)
    {
        Log($"== try {op:X2} {Convert.ToHexString(a)}");
        d.DiscardInBuffer();
        Send(0x04, 0x1F, 0xFF, 0x00);
        Send(0x05, 0x00, 0x01);
        Listen(200, "setup");
        Send([op, .. a]);
        Listen(1000, "op");
        var zeros = new byte[512];
        d.Write(zeros, 0, zeros.Length);
        Log("A> 512 x 00");
        Listen(1500, "after data");
        Thread.Sleep(200);
        if (d.BytesToRead > 0) { var b = new byte[d.BytesToRead]; d.Read(b, 0, b.Length); Log($"A< {b.Length} bytes {Convert.ToHexString(b.AsSpan(0, Math.Min(64, b.Length)))}"); }
        if (!Alive())
        {
            Log("!! no sync; feeding 00");
            var ok = false;
            for (var f = 0; f < 600 && !ok; f++) { Send(0x00); if (f % 16 == 15) ok = Alive(); }
            if (!ok) { Log("!! Remix stopped answering; stopping"); break; }
        }
        var back = Read(0x1FFF0000, 1);
        Log($"readback nonzero={back.Count(x => x != 0)} first32={Convert.ToHexString(back.AsSpan(0, Math.Min(32, back.Length)))}");
    }
}
data?.Close();
Log("done");

static bool FindSeq(byte[] h, byte[] n) { for (var i = 0; i + n.Length <= h.Length; i++) if (h.AsSpan(i, n.Length).SequenceEqual(n)) return true; return false; }
static string Printable(IEnumerable<byte> b) => new(b.Select(c => c >= 32 && c < 127 ? (char)c : '.').ToArray());

static string? PortOf(string vidPid, Func<string, bool> pick)
{
    using var bus = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\FTDIBUS");
    if (bus is null) return null;
    var present = SerialPort.GetPortNames();
    foreach (var dev in bus.GetSubKeyNames().Where(n => n.StartsWith(vidPid, StringComparison.OrdinalIgnoreCase) && pick(n)))
        using (var k = bus.OpenSubKey(dev)!)
            foreach (var inst in k.GetSubKeyNames())
                using (var p = k.OpenSubKey($@"{inst}\Device Parameters"))
                    if (p?.GetValue("PortName") is string port && present.Contains(port, StringComparer.OrdinalIgnoreCase)) return port;
    return null;
}
