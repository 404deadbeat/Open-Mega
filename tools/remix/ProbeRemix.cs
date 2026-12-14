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

if (mode == "sweep")
{
    // sweep <prefix hex> [suffix hex]: sends prefix + v + suffix for v = 00..FF. Logs every answer and any port A data,
    // then a per-answer summary so values that behave differently stand out.
    var prefix = Convert.FromHexString(args[1]);
    var suffix = args.Length > 2 ? Convert.FromHexString(args[2]) : [];
    var d = Data();
    var byReply = new Dictionary<string, List<int>>();
    for (var v = 0; v < 256; v++)
    {
        d.DiscardInBuffer();
        Send([.. prefix, (byte)v, .. suffix]);
        var r = Listen(600, $"{Convert.ToHexString(prefix)}{v:X2}");
        var portA = d.BytesToRead;
        var key = Convert.ToHexString(r) + (portA > 0 ? $" +portA {portA}" : "");
        if (portA > 0) { var b = new byte[portA]; d.Read(b, 0, portA); Log($"!! port A after {v:X2}: {Convert.ToHexString(b.AsSpan(0, Math.Min(32, portA)))}"); }
        if (!byReply.TryGetValue(key, out var list)) byReply[key] = list = [];
        list.Add(v);
        if (!Alive())
        {
            Log($"!! no sync after {v:X2}; feeding 00");
            var ok = false;
            for (var f = 0; f < 300 && !ok; f++) { Send(0x00); if (f % 8 == 7) ok = Alive(); }
            if (!ok) { Log("!! Remix stopped answering; stopping"); break; }
        }
    }
    Log($"== summary for {Convert.ToHexString(prefix)} xx {Convert.ToHexString(suffix)}");
    foreach (var (reply, values) in byReply.OrderByDescending(kv => kv.Value.Count))
        Log($"   {values.Count,3} values -> '{reply}' |{Printable(Convert.FromHexString(reply.Split(' ')[0]))}| : {(values.Count > 24 ? string.Join(",", values.Take(24).Select(x => x.ToString("X2"))) + ",..." : string.Join(",", values.Select(x => x.ToString("X2"))))}");
}

if (mode == "ports")
{
    // Starts the data chip (02 01 + hello on port A), then lists every FTDI interface and probes B..G: listen, send the
    // "PLMEMC" hello, then 0D and 00, logging all bytes and the control link's text.
    Data();
    Ft.Check(Ft.FT_CreateDeviceInfoList(out var count), "list");
    var serials = new List<string>();
    for (uint i = 0; i < count; i++)
    {
        var sn = new byte[64]; var desc = new byte[64];
        Ft.FT_GetDeviceInfoDetail(i, out var flags, out var type, out var id, out var loc, sn, desc, out _);
        var s = Encoding.ASCII.GetString(sn).TrimEnd('\0'); var d = Encoding.ASCII.GetString(desc).TrimEnd('\0');
        Log($"ftdi {i}: serial '{s}' desc '{d}' id {id:X8} type {type} flags {flags:X} loc {loc:X}");
        serials.Add(s);
    }
    foreach (var sn in serials.Where(s => s.Length > 0 && s[^1] is >= 'B' and <= 'G' && s.StartsWith("FT930", StringComparison.OrdinalIgnoreCase)).OrderBy(s => s))
    {
        Log($"== port {sn[^1]} ({sn})");
        if (Ft.FT_OpenEx(sn, 1, out var h) != 0) { Log("   couldn't open"); continue; }
        try
        {
            Ft.FT_SetBaudRate(h, 115200); Ft.FT_SetDataCharacteristics(h, 8, 0, 0); Ft.FT_SetTimeouts(h, 300, 500);
            Log("   listen: " + Ft.ReadFor(h, 1500));
            byte[] hello = [.. "PLMEMC"u8, 0];
            Log($"   write hello: {Ft.Write(h, hello)}");
            Log("   after hello: " + Ft.ReadFor(h, 2000));
            Listen(500, "control");
            foreach (var probe in new byte[][] { [0x0D], [0x00], [0x10] })
            {
                Log($"   write {Convert.ToHexString(probe)}: {Ft.Write(h, probe)}");
                Log("   answer: " + Ft.ReadFor(h, 1000));
                Listen(300, "control");
            }
        }
        finally { Ft.FT_Close(h); }
        if (!Alive()) { Log("!! control link not answering"); break; }
    }
}

if (mode == "ops")
{
    // Single-byte opcode scan over a range: ops <from> <to> (hex). Reports only answers other than "Command Error".
    var from = Convert.ToInt32(args[1], 16); var to = Convert.ToInt32(args[2], 16);
    for (var op = from; op <= to; op++)
    {
        var b = (byte)op;
        if (b is 0x02 or 0x04 or 0x05 or 0x0A) continue;
        Send(b);
        var r = Listen(500, b.ToString("X2"));
        var err = Encoding.ASCII.GetString(r).Contains("Command Error");
        if (!err) Log($"!! {b:X2} answered: {Convert.ToHexString(r)} |{Printable(r)}|");
        if (!Alive())
        {
            Log($"!! no sync after {b:X2}; feeding 00");
            var ok = false;
            for (var f = 0; f < 64 && !ok; f++) { Send(0x00); ok = Alive(); }
            if (!ok) { Log("!! Remix stopped answering; stopping"); break; }
        }
    }
}

if (mode == "two")
{
    // 02 xx for the given values: logs the Remix's text and any USB devices that appear or go.
    static string Devices() => string.Join(",", SerialPort.GetPortNames().OrderBy(p => p));
    foreach (var v in args.Skip(1).Select(s => Convert.ToByte(s, 16)))
    {
        var before = Devices();
        Log($"== 02 {v:X2} (ports {before})");
        Send(0x02, v);
        Listen(1200, $"02{v:X2}");
        var after = Devices();
        if (after != before) Log($"!! ports changed: {before} -> {after}");
        if (!Alive())
        {
            Log($"!! no sync after 02 {v:X2}; feeding 00");
            var ok = false;
            for (var f = 0; f < 64 && !ok; f++) { Send(0x00); ok = Alive(); }
            if (!ok) { Log("!! Remix stopped answering; stopping"); break; }
        }
    }
}

if (mode == "sramwrite")
{
    // The user allowed writing to this Ocarina of Time cart's save (2026-12-13). Target: 0x08007F00, past OoT's six
    // save slots (they end at 0x7A20). Candidate write: 04 + 15 address, 05 count, 18 len pattern, then a "go"
    // (none / given). After each, read 0x08007E00 x2 and look for the pattern.
    byte[] pattern = [0xA5, 0x5A, 0xC3, 0x3C, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0, 0x0F, 0x1E, 0x2D, 0x3C];
    var before = Read(0x08007E00, 2);
    File.WriteAllBytes(Path.Combine(logDir, "sram-7E00-before.bin"), before);
    Log($"before 7F00: {Convert.ToHexString(before, 0x100, 32)}");
    var gos = args.Skip(1).Select(s => s == "-" ? Array.Empty<byte[]>() : s.Split('+').Select(Convert.FromHexString).ToArray()).ToArray();
    foreach (var go in gos)
    {
        var goName = go.Length == 0 ? "(none)" : string.Join("+", go.Select(Convert.ToHexString));
        Log($"== write try {goName}");
        Send(0x04, 0x08, 0x00, 0x7F); Send(0x15, 0x08, 0x00, 0x7F); Send(0x05, 0x00, 0x01);
        Listen(200, "setup");
        Send([0x18, (byte)pattern.Length, .. pattern]);
        Listen(400, "18");
        foreach (var step in go) { Send(step); Listen(600, "go"); }
        if (!Alive()) { Log("!! no sync"); for (var f = 0; f < 64 && !Alive(); f++) Send(0x00); }
        var after = Read(0x08007E00, 2);
        var changed = Enumerable.Range(0, after.Length).Where(k => k < before.Length && after[k] != before[k] && (k & ~1) % 0x200 != 0 && (k & ~1) % 0x100 != 0xFE).ToList();
        var hit = Enumerable.Range(0, after.Length - 4).Where(k => after.AsSpan(k, 4).SequenceEqual(pattern.AsSpan(2, 4))).ToList();
        Log($"{goName}: {changed.Count} bytes changed {string.Join(",", changed.Take(16).Select(k => (0x7E00 + k).ToString("X")))} pattern at {string.Join(",", hit.Select(k => (0x7E00 + k).ToString("X")))}");
        if (changed.Count > 0) { Log("!!! SRAM CHANGED: " + Convert.ToHexString(after, 0xF0, 48)); break; }
    }
}

if (mode == "go")
{
    // 04 0x08000000 / 05 one block, then the given "go" command; collects whatever port A sends for 2.5 s.
    var d = Data();
    foreach (var g in args.Skip(1))
    {
        d.DiscardInBuffer();
        Send(0x04, 0x08, 0x00, 0x00); Send(0x05, 0x00, 0x01);
        Listen(200, "setup");
        Send(Convert.FromHexString(g));
        var got = new List<byte>();
        var until = Environment.TickCount64 + 2500;
        while (Environment.TickCount64 < until) { if (d.BytesToRead > 0) { var b = new byte[d.BytesToRead]; d.Read(b, 0, b.Length); got.AddRange(b); } Thread.Sleep(5); if (ctl.BytesToRead > 0) Listen(50, g); }
        var arr = got.ToArray();
        Log($"go {g}: port A {arr.Length} bytes {Convert.ToHexString(arr.AsSpan(0, Math.Min(24, arr.Length)))} FE:{(arr.Length > 0x102 ? Convert.ToHexString(arr, 0xFE, 4) : "")}");
        if (arr.Length > 0) File.WriteAllBytes(Path.Combine(logDir, $"go-{g}.bin"), arr);
        if (!Alive()) { Log("!! no sync"); for (var f = 0; f < 64 && !Alive(); f++) Send(0x00); }
    }
}

if (mode == "timing2")
{
    // Aligned OoT SRAM starts 0000 0098 0910 215A 454C 4441. Shows the start and the page-edge halfwords per setting.
    string Show(byte[] b) => $"{Convert.ToHexString(b, 0, 12)} | FE:{Convert.ToHexString(b, 0xFE, 4)} 1FE:{Convert.ToHexString(b, 0x1FE, 4)}";
    Log("now      " + Show(Read(0x08000000, 2)));
    foreach (var op in args.Skip(1).Select(s => Convert.ToByte(s, 16)))
        for (var v = 0; v < 16; v++)
        {
            Send(op, (byte)v); Listen(250, "set");
            var b = Read(0x08000000, 2);
            Log($"{op:X2} {v:X2}: {Show(b)}{(b[2] == 0 && b[3] == 0x98 ? "  <== ALIGNED" : "")}");
        }
}

if (mode == "saveprobe")
{
    // Reads the save area several ways and saves each, to map which halfwords are unreliable.
    (uint at, int blocks)[] reads = [(0x08000000, 1), (0x08000000, 1), (0x08000000, 2), (0x08000000, 8), (0x08000000, 16), (0x08000000, 64), (0x08000000, 64), (0x08000100, 1), (0x08000200, 1), (0x08001000, 1), (0x08008000, 64)];
    var i = 0;
    foreach (var (at, blocks) in reads)
    {
        var b = Read(at, blocks);
        File.WriteAllBytes(Path.Combine(logDir, $"save-{i++:D2}-{at:X8}-{blocks}.bin"), b);
    }
}

if (mode == "timing")
{
    // Tries each 1-byte setting command with a few values before reading the start of the N64 save area.
    // A correct read of Ocarina of Time's SRAM starts 00 00 00 98 09 10 21 5A ("...ZELDA").
    var baseline = Read(0x08000000, 1);
    Log($"baseline {Convert.ToHexString(baseline.AsSpan(0, 16))}");
    foreach (var op in new byte[] { 0x0B, 0x0C, 0x12 })
        foreach (var v in new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0xFF })
        {
            Send(op, v); Listen(300, "set");
            var b = Read(0x08000000, 1);
            var ok = b.Length >= 8 && b[3] == 0x98 && b[4] == 0x09;
            Log($"{op:X2} {v:X2}: {Convert.ToHexString(b.AsSpan(0, Math.Min(16, b.Length)))}{(ok ? "  <== ALIGNED" : "")}");
        }
    Send(0x08); Listen(3000, "reset");
    var after = Read(0x08000000, 1);
    Log($"after reset {Convert.ToHexString(after.AsSpan(0, 16))}");
    Log($"rom after reset {Convert.ToHexString(Read(0x10000000, 1).AsSpan(0x20, 16))}");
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
        var opBytes = Convert.FromHexString(opText); var op = opBytes[^1];
        var filler = (byte)0x00;
        Log($"== argcount {opText}");
        Send(opBytes);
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

static class Ft
{
    const string Lib = "ftd2xx.dll";
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_CreateDeviceInfoList(out uint count);
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_GetDeviceInfoDetail(uint index, out uint flags, out uint type, out uint id, out uint loc, byte[] serial, byte[] desc, out nint handle);
    [System.Runtime.InteropServices.DllImport(Lib, CharSet = System.Runtime.InteropServices.CharSet.Ansi)] public static extern uint FT_OpenEx(string arg, uint flags, out nint handle);
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_Close(nint h);
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_SetBaudRate(nint h, uint baud);
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_SetDataCharacteristics(nint h, byte bits, byte stop, byte parity);
    [System.Runtime.InteropServices.DllImport(Lib)] public static extern uint FT_SetTimeouts(nint h, uint read, uint write);
    [System.Runtime.InteropServices.DllImport(Lib)] static extern uint FT_GetQueueStatus(nint h, out uint rx);
    [System.Runtime.InteropServices.DllImport(Lib)] static extern uint FT_Read(nint h, byte[] buf, uint len, out uint got);
    [System.Runtime.InteropServices.DllImport(Lib)] static extern uint FT_Write(nint h, byte[] buf, uint len, out uint done);
    public static void Check(uint s, string what) { if (s != 0) throw new Exception($"FTDI {what} failed: {s}"); }
    public static string Write(nint h, byte[] b) => FT_Write(h, b, (uint)b.Length, out var n) == 0 ? $"{n} bytes sent" : "write failed";
    public static string ReadFor(nint h, int ms)
    {
        var all = new List<byte>(); var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            if (FT_GetQueueStatus(h, out var n) == 0 && n > 0) { var b = new byte[n]; FT_Read(h, b, n, out var got); all.AddRange(b[..(int)got]); }
            else Thread.Sleep(5);
        }
        return all.Count == 0 ? "(nothing)" : $"{all.Count} bytes {Convert.ToHexString(all.Take(64).ToArray())} |{new string(all.Take(64).Select(c => c >= 32 && c < 127 ? (char)c : '.').ToArray())}|";
    }
}
