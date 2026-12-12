using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("OpenMega.Tests")]

namespace OpenMega.Hardware;

/// <summary>State of one controller port on the Remix's Element Module (N64 controller layout).</summary>
/// <summary>
/// State of one controller port on the Remix's Element Module. N64 layout by default; with the SNES module (EM02)
/// <see cref="IsSnes"/> is set and <see cref="Snes"/> holds the pressed buttons.
/// </summary>
public readonly record struct RemixPadState(int Port, byte Buttons1, byte Buttons2, sbyte StickX, sbyte StickY, SnesButtons Snes = 0, bool IsSnes = false)
{
    public bool A => (Buttons1 & 0x80) != 0;
    public bool B => (Buttons1 & 0x40) != 0;
    public bool Z => (Buttons1 & 0x20) != 0;
    public bool Start => (Buttons1 & 0x10) != 0;
    public bool DUp => (Buttons1 & 0x08) != 0;
    public bool DDown => (Buttons1 & 0x04) != 0;
    public bool DLeft => (Buttons1 & 0x02) != 0;
    public bool DRight => (Buttons1 & 0x01) != 0;
    public bool L => (Buttons2 & 0x20) != 0;
    public bool R => (Buttons2 & 0x10) != 0;
    public bool CUp => (Buttons2 & 0x08) != 0;
    public bool CDown => (Buttons2 & 0x04) != 0;
    public bool CLeft => (Buttons2 & 0x02) != 0;
    public bool CRight => (Buttons2 & 0x01) != 0;
}

/// <summary>Buttons held on a SNES pad in the EM02 module.</summary>
[Flags]
public enum SnesButtons : ushort
{
    None = 0,
    B = 1 << 0, Y = 1 << 1, Select = 1 << 2, Start = 1 << 3,
    Up = 1 << 4, Down = 1 << 5, Left = 1 << 6, Right = 1 << 7,
    A = 1 << 8, X = 1 << 9, L = 1 << 10, R = 1 << 11,
    /// <summary>The Polymega button on Polymega's own SNES pad. The pad reports it as Start + Up in the same reading.</summary>
    Polymega = 1 << 12,
}

/// <summary>
/// Talks to the Polymega Remix over its FT232R serial link (115200 8N1), without the Polymega app.
///
/// Protocol, as observed from the Polymega app (see F:\OpenMega\Captures):
///   wake      RTS low 1 s → high. The Remix prints "EM Type: N64", "EM Ready.", "Game Inserted" as
///             length-prefixed text: 00 LEN ascii.
///   0x17 0x00 controller info for the 4 ports → 19 0D + 3 bytes per port (FF FF FF = empty,
///             05 00 xx = N64 controller) + status byte.
///   0x17 0x04..07  sent once when a controller appears in port 1..4 → 19 04 + 05 00 00 + status.
///   0x17 0x0C..0F  read the controller in port 1..4 → 19 05 + 4 bytes (buttons, buttons, stick X, stick Y)
///             + status. (0x0F is port 4 only: capture remix-n64-pads-20261212-110331.pcap.)
///   0x06      → 07: turns the SNES module's controller reports on. Needed before 0x11 answers, and again
///             after a cartridge read (the Polymega app sends it then too).
///   0x11      SNES module (EM02) controllers → AB 21 + 2 bytes per port (2 ports), active low: 00 00 = no pad,
///             FF FF = nothing pressed. Second byte B Y Select Start Up Down Left Right (bit 7..0), first byte
///             A X L R (bit 7..4). The Polymega app sends it ~50 times a second during a game
///             (capture remix-snes-pads-20261212-094212.pcap).
///   01 01     → 02, sent before reading (readies the cartridge).
///   02 01     start the multi-port chip; it appears as a new FTDI device (port A = cartridge data).
///             The PC writes "PLMEMC\0" there, the Remix echoes it and says "Begin work".
///   04 AA AA AA / 05 LL LL / 0A   read LL LL × 512 bytes of cartridge from bus address AAAAAA × 256
///             (N64 cartridges start at 0x10000000). The bytes arrive on port A.
///
/// This class sends ONLY what the Polymega app was seen sending:
///   always       the RTS wake pulse, 0x17 0x00, 0x17 0x04..07 and 0x17 0x0C..0F (module + N64 controllers), 06 + 0x11 (SNES controllers);
///   on request   02 01, the "PLMEMC" hello, 01 01 and 04 / 05 / 0A to read an N64 or SNES cartridge
///                (SNES: then 01 00, as the Polymega app sends after reading),
///                (<see cref="ReadCartridge"/>), only when the user asks to play or save it.
/// It never writes to a cartridge and never touches the firmware (DFU) interface.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class RemixLink : IDisposable
{
    private static readonly byte[] InfoCommand = [0x17, 0x00];
    /// <summary>Reads the N64 controller in one port (1-4): 17 0C..0F.</summary>
    internal static byte[] PollCommandFor(int portNo) => [0x17, (byte)(0x0B + portNo)];
    private readonly System.Collections.Concurrent.ConcurrentQueue<int> _n64Greet = new();
    private int _n64Next;
    private volatile int _pollingPort;
    private static readonly byte[] SnesPollCommand = [0x11];
    /// <summary>Turns the SNES module's controller reports on (answered 07); until then 11 gets no answer.</summary>
    private static readonly byte[] SnesPadsOnCommand = [0x06];
    /// <summary>06 has been sent to the SNES module since it was put in or a cartridge was read; and 11s unanswered since.</summary>
    private volatile bool _snesPadsOn;
    private int _snesUnanswered;
    private long _snesPadsOnAt;
    private readonly SnesButtons[] _snesHeld = new SnesButtons[2];
    private readonly SnesButtons[] _snesRaw = new SnesButtons[2];
    private readonly bool[] _polymegaHeld = new bool[2];

    /// <summary>
    /// Polymega's SNES pad sends its Polymega button as Start + Up, both appearing in one reading (seen in every
    /// press in the beta58 log and the Polymega app recording; a person can't press both within 3 ms). That is
    /// reported as <see cref="SnesButtons.Polymega"/> instead, until Start or Up is let go.
    /// </summary>
    internal SnesButtons PolymegaButton(int port, SnesButtons raw)
    {
        const SnesButtons both = SnesButtons.Start | SnesButtons.Up;
        var before = _snesRaw[port];
        _snesRaw[port] = raw;
        if ((raw & both) == both && (before & both) == 0) _polymegaHeld[port] = true;
        else if ((raw & both) != both) _polymegaHeld[port] = false;
        return _polymegaHeld[port] ? (raw & ~both) | SnesButtons.Polymega : raw;
    }

    private readonly Lock _gate = new();
    /// <summary>Held by whoever is using the serial port: the poll loop, or a cartridge read.</summary>
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly StringBuilder _textLog = new();
    private SerialPort? _dataPort;
    private int _readWaiting;
    private IRemixControlPort? _port;
    private int _replies;
    private Thread? _thread;
    private volatile bool _stop;
    private readonly List<byte> _rx = [];
    private readonly StringBuilder _text = new();
    private int[] _connectedPorts = [];

    public string? PortName { get; private set; }
    public bool IsOpen => _port?.IsOpen == true;
    public string? ModuleType { get; private set; }
    public bool CartridgeInserted { get; private set; }
    public string? FirmwareTag { get; private set; }
    public string? LastError { get; private set; }
    /// <summary>Controller ports (1-4) that have a controller, from the last info poll.</summary>
    public IReadOnlyList<int> ConnectedPorts => _connectedPorts;

    /// <summary>Raised on the link's thread ~60 times a second for each connected controller.</summary>
    public event Action<RemixPadState>? PadState;
    /// <summary>Raised on the link's thread when the module, cartridge or controllers change, or the link opens/closes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Opens the link on <paramref name="portName"/> if it isn't already open there. With the chip's
    /// <paramref name="serial"/> it goes through FTDI's library for 1 ms latency; otherwise the COM port.
    /// </summary>
    public void Open(string portName, string? serial = null)
    {
        lock (_gate)
        {
            if (IsOpen && PortName == portName) return;
            CloseCore();
            try
            {
                IRemixControlPort p = (serial != null ? (IRemixControlPort?)D2xxControlPort.TryOpen(serial) : null) ?? new SerialControlPort(portName);
                _port = p;
                PortName = portName;
                LastError = null;
                ModuleType = null;
                CartridgeInserted = false;
                _connectedPorts = [];
                _stop = false;
                _thread = new Thread(Run) { IsBackground = true, Name = "RemixLink" };
                _thread.Start();
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                _port = null;
                PortName = null;
            }
        }
        Changed?.Invoke();
    }

    public void Close()
    {
        lock (_gate) CloseCore();
        Changed?.Invoke();
    }

    private void CloseCore()
    {
        _stop = true;
        var t = _thread;
        _thread = null;
        if (t != null && t != Thread.CurrentThread) t.Join(500);
        try { _port?.Dispose(); } catch { }
        try { _dataPort?.Close(); } catch { }
        _dataPort = null;
        _port = null;
        PortName = null;
        _connectedPorts = [];
    }

    private void Run()
    {
        var port = _port;
        if (port is null) return;
        try
        {
            // Wake pulse, exactly as the Polymega app does it.
            _io.Wait();
            try
            {
                Thread.Sleep(300);
                port.Rts = false;
                Thread.Sleep(1000);
                port.Rts = true;
                ReadFor(port, 2500); // boot messages: module type, cartridge
            }
            finally { _io.Release(); }

            var nextInfo = DateTime.MinValue;
            while (!_stop)
            {
                if (_readWaiting > 0) { Thread.Sleep(20); continue; } // a cartridge read wants the port
                if (!_io.Wait(100)) continue;
                try
                {
                    // The status check (17 00) goes out whatever module is in, as the Polymega app does: it's also how
                    // the Remix notices a module put in ("> Initializing Hardware … EM Type: N64"). The N64 module
                    // answers with its controller ports; other modules answer "Command Error … Ping OK".
                    var n64 = ModuleType?.Contains("N64", StringComparison.OrdinalIgnoreCase) == true;
                    var snes = DescribeModule(ModuleType).SystemId == "snes";
                    if (!n64 && !snes && _connectedPorts.Length > 0) { _connectedPorts = []; Changed?.Invoke(); }
                    if (DateTime.UtcNow >= nextInfo)
                    {
                        var before = _replies;
                        var saidBefore = _said;
                        Send(port, InfoCommand);
                        WaitForReply(port, n64 ? 40 : 80);
                        // Note when the Remix stops answering and starts again (e.g. while a module is swapped).
                        var answered = _replies != before || !n64 && _said != saidBefore;
                        if (answered != _answering)
                        {
                            _answering = answered;
                            Log(answered ? "answering again" : "stopped answering");
                            // A module is back but its announcement was missed: the same wake pulse as on connect makes
                            // the Remix name it again.
                            if (answered && ModuleType is null)
                            {
                                Log("module answering but unnamed: wake pulse");
                                Thread.Sleep(300);
                                port.Rts = false;
                                Thread.Sleep(1000);
                                port.Rts = true;
                                ReadFor(port, 2500);
                            }
                        }
                        // A module says nothing when it's pulled out; it just stops answering. About a second of
                        // silence means it's gone (cartridge reads pause these checks, so they don't count).
                        // The Remix is also silent while it sets up a cartridge read ("Waiting for Handshake"): not counted.
                        _misses = answered || Environment.TickCount64 < _busyUntil ? 0 : _misses + 1;
                        if (_misses == 4 && ModuleType != null)
                        {
                            Log("module removed");
                            ModuleType = null;
                            CartridgeInserted = false;
                            _connectedPorts = [];
                            Changed?.Invoke();
                            continue;
                        }
                        nextInfo = DateTime.UtcNow.AddMilliseconds(250); // soon notices an unplugged controller
                    }
                    // Controllers: the N64 module answers 17 0F, the SNES module 11. Others: just read what the Remix says.
                    if (!n64 && !snes) { WaitForReply(port, 50); continue; }
                    // Ask again the moment the last answer is in, so the freshest state is always waiting
                    // when the emulator reads input. A round trip takes ~2 ms through FTDI's library.
                    // (No Sleep here: Windows rounds short sleeps up to ~15.6 ms.)
                    var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (snes && !_snesPadsOn && Environment.TickCount64 - _snesPadsOnAt > 1000)
                    {
                        _snesPadsOnAt = Environment.TickCount64;
                        Send(port, SnesPadsOnCommand);
                        ReadFor(port, 100);
                        _snesPadsOn = true;
                        _snesUnanswered = 0;
                        Log("SNES controller reports on (06)");
                    }
                    var polled = _replies;
                    if (snes) Send(port, SnesPollCommand);
                    else
                    {
                        // N64: one controller per command, by port (17 0C..0F = ports 1-4), as the Polymega app does.
                        // A controller that just appeared first gets its port's 17 04..07, once.
                        var ports = _connectedPorts;
                        if (ports.Length == 0) { WaitForReply(port, 20); continue; }
                        if (_n64Greet.TryDequeue(out var fresh) && ports.Contains(fresh))
                        {
                            Send(port, [0x17, (byte)(0x03 + fresh)]);
                            WaitForReply(port, 30);
                        }
                        var portNo = ports[_n64Next++ % ports.Length];
                        _pollingPort = portNo;
                        Send(port, PollCommandFor(portNo));
                    }
                    WaitForReply(port, 30);
                    // No answers for a while (the module was swapped, or a cartridge read switched reports off): 06 again.
                    // A pad unplugged mid-game can do this too: then nothing is held any more.
                    if (snes && (_replies == polled ? ++_snesUnanswered : _snesUnanswered = 0) >= 10)
                    {
                        _snesPadsOn = false;
                        if (_connectedPorts.Length > 0)
                        {
                            _connectedPorts = [];
                            Array.Clear(_snesHeld);
                            Log("SNES pads stopped answering: ports now []");
                            Changed?.Invoke();
                        }
                    }
                    PollTimes?.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                    if (port.LatencyMs > 1) Thread.Sleep(1); // COM-port fallback: replies take 16 ms anyway
                }
                finally { _io.Release(); }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            // Unplugged or taken by another program.
            LastError = ex.Message;
            lock (_gate) { try { _port?.Dispose(); } catch { } _port = null; PortName = null; _connectedPorts = []; }
            Changed?.Invoke();
        }
    }

    private int _logPads;
    private bool _answering = true;
    private int _misses;
    private int _said;
    private long _busyUntil;

    /// <summary>Where controller-port changes are noted (Data\\Logs\\remix.log), for tracking down controller trouble.</summary>
    public static string? LogPath { get; set; }

    private string? _lastSaid;
    private int _repeats;

    /// <summary>Notes a message from the Remix; the same message over and over is noted once, with a count.</summary>
    private void LogSaid(string s)
    {
        // Other modules' everyday answer to the status check; "stopped answering" / "answering again" cover it.
        // They can arrive joined to other news ("… Command Error … Initializing Hardware … EM Type: SNES"): keep the rest.
        s = Regex.Replace(s, @"\*\* Command Error found, purge RX buffer\.*|Ping OK", "").Trim();
        if (s.Length == 0) return;
        if (s == _lastSaid) { _repeats++; return; }
        if (_repeats > 0) Log($"  (said that {_repeats} more time{(_repeats == 1 ? "" : "s")})");
        _lastSaid = s;
        _repeats = 0;
        Log($"says: {s}");
    }

    public static void Log(string line)
    {
        if (LogPath is null) return;
        try
        {
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > 256 * 1024) File.Move(LogPath, Path.ChangeExtension(LogPath, ".old.log"), overwrite: true); // keep the last one
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void Send(IRemixControlPort port, byte[] command) => port.Write(command, 0, command.Length);

    /// <summary>For measuring: when set, each controller read's round trip (ms) is added.</summary>
    public List<double>? PollTimes { get; set; }

    /// <summary>How quickly the control chip passes bytes on: 1 ms through FTDI's library, 16 ms via the COM port.</summary>
    public int LatencyMs => _port?.LatencyMs ?? 0;

    /// <summary>Reads until one more reply (19 …) has been parsed, or the time is up.</summary>
    private void WaitForReply(IRemixControlPort port, int ms)
    {
        var before = _replies;
        var until = Environment.TickCount64 + ms;
        var buf = new byte[256];
        while (_replies == before && !_stop)
        {
            var left = until - Environment.TickCount64;
            if (left <= 0) return;
            port.WaitForData((int)left);
            var n = port.BytesToRead;
            if (n == 0) continue;
            var r = port.Read(buf, 0, Math.Min(n, buf.Length));
            for (var i = 0; i < r; i++) _rx.Add(buf[i]);
            Parse();
        }
    }

    // ───────────── cartridge reading ─────────────

    private const int MB = 1 << 20;
    private const int MaxCartridge = 64 * MB;

    /// <summary>
    /// Reads the whole N64 cartridge in the module and returns it as a .z64 image.
    /// Blocks for several seconds; call it on a background thread. Controllers pause meanwhile.
    /// </summary>
    /// <param name="progress">Receives (bytes read, best guess of total).</param>
    public byte[] ReadCartridge(Action<long, long>? progress = null, CancellationToken ct = default) =>
        WithCartridge(ct, (port, data) =>
        {
            var rom = new MemoryStream();
            var chunk = new byte[MB];
            byte[] start = [];
            for (var offset = 0; offset < MaxCartridge; offset += MB)
            {
                ct.ThrowIfCancellationRequested();
                ReadBlock(port, data, offset, chunk, ct);
                if (offset == 0)
                {
                    start = (byte[])chunk.Clone();
                    if (!Core.Emulation.N64Rom.IsZ64(start))
                    {
                        var at = start.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x80, 0x37, 0x12, 0x40]);
                        throw new InvalidDataException("The cartridge didn't read cleanly. Reseat it in the module and try again. " +
                            $"(first bytes {Convert.ToHexString(start, 0, 32)}, header at {at})");
                    }
                }
                else if (offset >= 4 * MB && Core.Emulation.N64Rom.IsPastEnd(chunk, start, offset))
                    break;
                else if (offset >= 4 * MB && offset % (4 * MB) == 0 && IsZero(chunk) && RestIsEmpty(port, data, offset, ct))
                    break; // the Remix returns zeros past the end of the cartridge
                rom.Write(chunk);
                progress?.Invoke(rom.Length, Math.Max(16 * MB, rom.Length + MB));
            }
            return rom.ToArray();
        });

    /// <summary>Reads just the first 4 KB of the cartridge: its header (title, product code, checksums).</summary>
    public byte[] ReadCartridgeHeader(CancellationToken ct = default) =>
        WithCartridge(ct, (port, data) =>
        {
            var header = new byte[4096];
            ReadBlock(port, data, 0, header, ct);
            return header;
        });

    /// <summary>True when the module in the Remix is the SNES one (EM02).</summary>
    public bool IsSnesModule => DescribeModule(ModuleType).SystemId == "snes";

    /// <summary>
    /// SNES module: reads the 256 bytes at $00:FF00, which hold the cartridge's header (at $FFC0).
    /// The same read the Polymega app makes first when a SNES cartridge goes in.
    /// </summary>
    public byte[] ReadSnesHeader(CancellationToken ct = default) =>
        WithCartridge(ct, (port, data) =>
        {
            var block = new byte[256];
            ReadBus(port, data, 0x00FF00, 1, block, 0, ct);
            return block;
        });

    /// <summary>
    /// SNES module: reads <paramref name="romBytes"/> of game. LoROM boards are read whole banks from
    /// $00:0000, as the Polymega app does, keeping each bank's $8000-$FFFF half; HiROM boards straight
    /// through from $C0:0000. Blocks for a few seconds; call it on a background thread.
    /// </summary>
    public byte[] ReadSnesCartridge(int romBytes, bool fromC0, Action<long, long>? progress = null, CancellationToken ct = default) =>
        WithCartridge(ct, (port, data) =>
        {
            var rom = new byte[romBytes];
            if (fromC0)
            {
                for (var offset = 0; offset < romBytes; offset += MB)
                {
                    var part = new byte[Math.Min(MB, romBytes - offset)];
                    ReadBus(port, data, 0xC00000u + (uint)offset, part.Length / 256, part, offset, ct);
                    part.CopyTo(rom, offset);
                    progress?.Invoke(offset + part.Length, romBytes);
                }
            }
            else
            {
                const int Bank = 0x10000, Half = 0x8000;
                var banks = romBytes / Half;
                for (var first = 0; first < banks; first += 16)
                {
                    var count = Math.Min(16, banks - first);
                    var raw = new byte[count * Bank];
                    ReadBus(port, data, (uint)first << 16, raw.Length / 256, raw, first * Half, ct);
                    for (var b = 0; b < count; b++) Array.Copy(raw, b * Bank + Half, rom, (first + b) * Half, Half);
                    progress?.Invoke((first + count) * (long)Half, romBytes);
                }
            }
            return rom;
        });

    private T WithCartridge<T>(CancellationToken ct, Func<IRemixControlPort, SerialPort, T> work)
    {
        if (!IsOpen || _port is not { } port) throw new InvalidOperationException("The Remix isn't connected.");
        var snes = IsSnesModule;
        if (ModuleType is null || !snes && !ModuleType.Contains("N64", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Reading cartridges works with the N64 (EM05) and SNES (EM02) modules so far.");
        if (!CartridgeInserted) throw new InvalidOperationException("There's no cartridge in the module.");

        Interlocked.Increment(ref _readWaiting);
        try { if (!_io.Wait(10000, ct)) throw new TimeoutException("The Remix is busy."); }
        finally { Interlocked.Decrement(ref _readWaiting); }
        try
        {
            var data = EnsureDataPort(port, ct);
            // 01 01 → 02: sent by the Polymega app right before every read (readies the cartridge).
            Send(port, [0x01, 0x01]);
            ReadFor(port, 700);
            var result = work(port, data);
            // 01 00: the Polymega app sends it once it has finished reading a SNES cartridge.
            if (snes) { Send(port, [0x01, 0x00]); ReadFor(port, 300); }
            _snesPadsOn = false; // the Polymega app sends 06 again after a read
            return result;
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>Blank space past the end of a cartridge reads as zeros with a little bus noise.</summary>
    private static bool IsZero(ReadOnlySpan<byte> b) => b.Length - b.Count((byte)0) < b.Length / 32; // measured: ~0.5% noise vs 75%+ in game data

    /// <summary>
    /// A blank megabyte at <paramref name="end"/> could be padding inside a bigger game. Sample 64 KB
    /// every 4 MB up to twice that size: all blank means the cartridge ended.
    /// </summary>
    private bool RestIsEmpty(IRemixControlPort control, SerialPort data, int end, CancellationToken ct)
    {
        var sample = new byte[64 * 1024];
        for (var offset = end + 4 * MB; offset < Math.Min(2 * end, MaxCartridge); offset += 4 * MB)
        {
            ReadBlock(control, data, offset, sample, ct);
            if (!IsZero(sample)) return false;
        }
        return true;
    }

    /// <summary>Sends one read (04/05/0A) and collects its bytes from the data port.</summary>
    private void ReadBlock(IRemixControlPort control, SerialPort data, int offset, byte[] into, CancellationToken ct) =>
        ReadBus(control, data, (0x10000000u + (uint)offset) >> 8, into.Length / 512, into, offset, ct);

    /// <summary>
    /// One read as the Polymega app sends it: 04 + 3-byte address, 05 + 2-byte count, 0A. The N64 module
    /// counts 512-byte blocks from address × 256; the SNES module 256-byte blocks from a plain 24-bit address.
    /// </summary>
    private void ReadBus(IRemixControlPort control, SerialPort data, uint address, int blocks, byte[] into, int offset, CancellationToken ct)
    {
        data.DiscardInBuffer();
        Send(control, [0x04, (byte)(address >> 16), (byte)(address >> 8), (byte)address]);
        Send(control, [0x05, (byte)(blocks >> 8), (byte)blocks]);
        Send(control, [0x0A]);

        var got = 0;
        var lastData = Environment.TickCount64;
        while (got < into.Length)
        {
            ct.ThrowIfCancellationRequested();
            var n = data.BytesToRead;
            if (n > 0)
            {
                got += data.Read(into, got, Math.Min(n, into.Length - got));
                lastData = Environment.TickCount64;
            }
            else
            {
                if (Environment.TickCount64 - lastData > 4000)
                    throw new TimeoutException($"The cartridge stopped sending at {(offset + got) / 1024} KB.");
                Thread.Sleep(1);
            }
            if (control.BytesToRead > 0) DrainControl(control);
        }
        DrainControl(control);
    }

    private void DrainControl(IRemixControlPort control)
    {
        var n = control.BytesToRead;
        if (n == 0) return;
        var buf = new byte[n];
        var r = control.Read(buf, 0, n);
        for (var i = 0; i < r; i++) _rx.Add(buf[i]);
        Parse();
    }

    /// <summary>Starts the multi-port chip and says hello on its port A, unless that's already done.</summary>
    private SerialPort EnsureDataPort(IRemixControlPort control, CancellationToken ct)
    {
        if (_dataPort is { IsOpen: true } open) return open;

        lock (_textLog) _textLog.Clear();
        var portA = FindDataPort();
        if (portA is null)
        {
            Send(control, [0x02, 0x01]);
            WaitForText(control, "Waiting for Handshake", 10000, ct);
            for (var i = 0; i < 40 && portA is null; i++)
            {
                ReadFor(control, 500);
                portA = FindDataPort();
            }
            if (portA is null) throw new IOException("The Remix's cartridge reader didn't appear in Windows.");
            Thread.Sleep(500);
        }

        var data = new SerialPort(portA, 115200, Parity.None, 8, StopBits.One) { ReadTimeout = 500, WriteTimeout = 500, ReadBufferSize = 4 * MB };
        data.Open();
        try
        {
            byte[] hello = [.. "PLMEMC"u8, 0];
            data.DiscardInBuffer();
            data.Write(hello, 0, hello.Length);
            var echo = new byte[hello.Length];
            var got = 0;
            var until = Environment.TickCount64 + 2000;
            while (got < echo.Length && Environment.TickCount64 < until)
            {
                if (data.BytesToRead > 0) got += data.Read(echo, got, echo.Length - got);
                else Thread.Sleep(2);
            }
            if (got < echo.Length || !echo.AsSpan().SequenceEqual(hello))
                throw new IOException("The Remix's cartridge reader didn't answer.");
            WaitForText(control, "Begin work", 5000, ct);
        }
        catch
        {
            data.Close();
            throw;
        }
        _dataPort = data;
        return data;
    }

    private void WaitForText(IRemixControlPort control, string text, int ms, CancellationToken ct)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            ct.ThrowIfCancellationRequested();
            ReadFor(control, 100);
            FlushText();
            lock (_textLog) if (_textLog.ToString().Contains(text, StringComparison.OrdinalIgnoreCase)) return;
        }
        throw new TimeoutException($"The Remix didn't say “{text}”.");
    }

    /// <summary>COM port of the multi-port chip's port A (FTDIBUS\VID_0403+PID_603A+...A\...).</summary>
    private static string? FindDataPort()
    {
        // Windows can still list the reader after it went away (left over from the Polymega app): only a
        // port that exists right now counts.
        var present = SerialPort.GetPortNames();
        using var searcher = new System.Management.ManagementObjectSearcher(
            "SELECT Name, DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'FTDIBUS\\\\VID_0403+PID_603A+%'");
        foreach (var o in searcher.Get())
        {
            var id = o["DeviceID"] as string ?? "";
            var name = o["Name"] as string ?? "";
            var parts = id.Split('\\');
            if (parts.Length < 2 || !parts[1].EndsWith('A')) continue;
            var m = Regex.Match(name, @"\((COM\d+)\)");
            if (m.Success && present.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) return m.Groups[1].Value;
        }
        return null;
    }

    private void ReadFor(IRemixControlPort port, int ms)
    {
        var until = Environment.TickCount64 + ms;
        var buf = new byte[256];
        while (Environment.TickCount64 < until && !_stop)
        {
            var n = port.BytesToRead;
            if (n == 0) { Thread.Sleep(2); continue; }
            var r = port.Read(buf, 0, Math.Min(n, buf.Length));
            for (var i = 0; i < r; i++) _rx.Add(buf[i]);
            Parse();
        }
    }

    /// <summary>Feeds bytes as if they came from the Remix (for tests).</summary>
    internal void Feed(params byte[] bytes) { _rx.AddRange(bytes); Parse(); }
    /// <summary>For tests: the N64 port the last 17 0C..0F asked about.</summary>
    internal void AskedPort(int portNo) => _pollingPort = portNo;

    /// <summary>Splits the incoming bytes into controller replies (19 LEN ...) and text (00 LEN ascii).</summary>
    private void Parse()
    {
        var i = 0;
        while (i < _rx.Count)
        {
            var b = _rx[i];
            if (b == 0xAB && i + 1 < _rx.Count && _rx[i + 1] == 0x21)
            {
                // SNES module controllers: AB 21 + 2 bytes for each of its 2 ports.
                if (i + 6 > _rx.Count) break; // wait for the rest
                OnSnesPads(_rx[i + 2], _rx[i + 3], _rx[i + 4], _rx[i + 5]);
                i += 6;
            }
            else if (b == 0xAB && i + 1 >= _rx.Count) break; // need the next byte
            else if ((b == 0x19 || b == 0x00) && i + 1 < _rx.Count)
            {
                var len = _rx[i + 1];
                if (i + 2 + len > _rx.Count) break; // wait for the rest
                var payload = _rx.GetRange(i + 2, len).ToArray();
                if (b == 0x19) OnReply(payload);
                else OnText(Encoding.ASCII.GetString(payload).TrimEnd('\0'));
                i += 2 + len;
            }
            else if (b is 0x19 or 0x00) break; // need the length byte
            else
            {
                // Prompt ('>'), separators and other loose bytes: keep printable ones as text.
                if (b >= 0x20 && b < 0x7f) _text.Append((char)b); else FlushText();
                i++;
            }
        }
        _rx.RemoveRange(0, i);
        if (_rx.Count > 4096) _rx.Clear();
    }

    private void FlushText()
    {
        if (_text.Length == 0) return;
        OnText(_text.ToString());
        _text.Clear();
    }

    private void OnText(string s)
    {
        lock (_textLog) _textLog.Append(s).Append('\n');
        _said++;
        // Setting up a cartridge read: the Remix doesn't answer the status check until it's done ("Begin work").
        if (s.Contains("Initializing D2XX", StringComparison.OrdinalIgnoreCase) || s.Contains("Waiting for", StringComparison.OrdinalIgnoreCase)
            || s.Contains("Handshake", StringComparison.OrdinalIgnoreCase) || s.Contains("Downloading", StringComparison.OrdinalIgnoreCase))
            _busyUntil = Environment.TickCount64 + 30_000;
        if (s.Contains("Begin work", StringComparison.OrdinalIgnoreCase) || s.Contains("Game Downloaded", StringComparison.OrdinalIgnoreCase))
            _busyUntil = Environment.TickCount64 + 2_000;
        LogSaid(s); // every message the Remix sends (module swaps, cartridges), to learn how it reports them
        var changed = false;
        // A module was put in (or the Remix restarted): it starts over and then names the new module.
        if (s.Contains("Initializing Hardware", StringComparison.OrdinalIgnoreCase) && (ModuleType != null || CartridgeInserted))
        {
            ModuleType = null;
            CartridgeInserted = false;
            _connectedPorts = [];
            changed = true;
        }
        if (EmType().Match(s) is { Success: true } m && ModuleType != m.Groups[1].Value)
        {
            ModuleType = m.Groups[1].Value;
            Log($"module now {ModuleType}");
            _snesPadsOn = false;
            changed = true;
        }
        if (s.Contains("Game Inserted", StringComparison.OrdinalIgnoreCase) && !CartridgeInserted) { CartridgeInserted = true; changed = true; }
        if ((s.Contains("Game Removed", StringComparison.OrdinalIgnoreCase) || s.Contains("No Game", StringComparison.OrdinalIgnoreCase)) && CartridgeInserted)
        { CartridgeInserted = false; changed = true; }
        if (Serial().Match(s) is { Success: true } sm) FirmwareTag = sm.Value;
        if (changed) Changed?.Invoke();
    }

    private void OnReply(byte[] p)
    {
        _replies++;
        if (p.Length == 13)
        {
            // Info: 4 ports × 3 bytes + status. FF FF FF = no controller.
            var ports = new List<int>();
            for (var port = 0; port < 4; port++)
                if (p[port * 3] != 0xFF) ports.Add(port + 1);
            if (!ports.SequenceEqual(_connectedPorts))
            {
                foreach (var fresh in ports.Except(_connectedPorts)) _n64Greet.Enqueue(fresh); // its 17 04..07, once
                _connectedPorts = ports.ToArray();
                Log($"ports now [{string.Join(",", _connectedPorts)}] info {Convert.ToHexString(p)}");
                _logPads = 6;
                Changed?.Invoke();
            }
        }
        else if (p.Length >= 5 && (p.Length - 1) % 4 == 0)
        {
            // Controllers: 4 bytes each, in port order, + status.
            var count = (p.Length - 1) / 4;
            if ((p[0] | p[1]) != 0 && Environment.GetEnvironmentVariable("OPENMEGA_PADLOG") is { Length: > 0 } padLog)
                File.AppendAllText(padLog, $"{DateTime.Now:HH:mm:ss.fff} remix reply 19 {p.Length:X2} {Convert.ToHexString(p)}\n");
            if (_logPads > 0) { _logPads--; Log($"pads {Convert.ToHexString(p)} (ports [{string.Join(",", _connectedPorts)}])"); }
            // The reply has one reading per port with a controller, in port order. Right after a
            // controller is plugged in or out the count no longer matches the ports we know of, and
            // there's no telling whose reading is whose: skip it until the next port check (≤ 250 ms).
            // One reading: the port that was just asked (17 0C..0F).
            if (count == 1 && _pollingPort is var asked and > 0)
            {
                if (!_connectedPorts.Contains(asked)) return;
                if ((p[0] & p[1] & p[2] & p[3]) == 0xFF) return; // no controller after all
                PadState?.Invoke(new RemixPadState(asked, p[0], p[1], (sbyte)p[2], (sbyte)p[3]));
                return;
            }
            var connected = _connectedPorts;
            if (count != connected.Length) return;
            for (var k = 0; k < count; k++)
            {
                var portNo = connected[k];
                // FF FF FF FF: no controller after all.
                if ((p[k * 4] & p[k * 4 + 1] & p[k * 4 + 2] & p[k * 4 + 3]) == 0xFF) continue;
                PadState?.Invoke(new RemixPadState(portNo, p[k * 4], p[k * 4 + 1], (sbyte)p[k * 4 + 2], (sbyte)p[k * 4 + 3]));
            }
        }
    }

    /// <summary>The SNES module's 2 ports: 00 00 = no pad; otherwise active-low buttons (see <see cref="SnesButtons"/>).</summary>
    private void OnSnesPads(byte a1, byte b1, byte a2, byte b2)
    {
        _replies++;
        var readings = new[] { (a1, b1), (a2, b2) };
        var ports = new List<int>();
        for (var k = 0; k < 2; k++) if ((readings[k].Item1 | readings[k].Item2) != 0) ports.Add(k + 1);
        if (!ports.SequenceEqual(_connectedPorts))
        {
            _connectedPorts = ports.ToArray();
            Log($"SNES ports now [{string.Join(",", _connectedPorts)}] pads {a1:X2}{b1:X2}{a2:X2}{b2:X2}");
            _logPads = 6;
            Changed?.Invoke();
        }
        if (_logPads > 0) { _logPads--; Log($"SNES pads {a1:X2}{b1:X2}{a2:X2}{b2:X2}"); }
        foreach (var portNo in _connectedPorts)
        {
            var (hi, lo) = readings[portNo - 1];
            var raw = SnesPressed(hi, lo);
            // Up+Down or Left+Right can't be pressed on a real D-pad: a garbled reading (a pad being
            // unplugged gives one). Skip it rather than hold every button it shows.
            if (Impossible(raw)) continue;
            var held = PolymegaButton(portNo - 1, raw);
            // Button changes go in the log by name, to check a pad: "SNES pad 1: A+Right".
            if (_snesHeld[portNo - 1] != held)
            {
                _snesHeld[portNo - 1] = held;
                Log($"SNES pad {portNo}: {(held == SnesButtons.None ? "released" : held.ToString().Replace(", ", "+"))}");
            }
            PadState?.Invoke(new RemixPadState(portNo, 0, 0, 0, 0, held, IsSnes: true));
        }
    }

    /// <summary>Opposite D-pad directions at once: not a real reading.</summary>
    public static bool Impossible(SnesButtons b) =>
        (b & (SnesButtons.Up | SnesButtons.Down)) == (SnesButtons.Up | SnesButtons.Down)
        || (b & (SnesButtons.Left | SnesButtons.Right)) == (SnesButtons.Left | SnesButtons.Right);

    /// <summary>Pressed buttons from one SNES port's two bytes (A X L R in the first, B Y Select Start Up Down Left Right in the second; 0 = held).</summary>
    public static SnesButtons SnesPressed(byte first, byte second)
    {
        var held = (byte)~second;
        var top = (byte)~first;
        var b = SnesButtons.None;
        // second byte, bit 7 → 0: B Y Select Start Up Down Left Right
        for (var bit = 0; bit < 8; bit++) if ((held & (0x80 >> bit)) != 0) b |= (SnesButtons)(1 << bit);
        // first byte, bit 7 → 4: A X L R
        for (var bit = 0; bit < 4; bit++) if ((top & (0x80 >> bit)) != 0) b |= (SnesButtons)(1 << (8 + bit));
        return b;
    }

    /// <summary>Maps the module type the Remix reports to an OpenMega system id and module name.</summary>
    public static (string? SystemId, string? Module) DescribeModule(string? type) => type?.ToUpperInvariant() switch
    {
        null => (null, null),
        var t when t.Contains("N64") => ("n64", "EM05"),
        var t when t.Contains("SNES") || t.Contains("SFC") => ("snes", "EM02"),
        var t when t.Contains("NES") || t == "FC" => ("nes", "EM01"),
        var t when t.Contains("GEN") || t.Contains("MD") => ("genesis", "EM03"),
        var t when t.Contains("PCE") || t.Contains("TG") => ("tg16", "EM04"),
        _ => (null, null),
    };

    public void Dispose() => Close();

    [GeneratedRegex(@"EM Type:\s*([A-Za-z0-9\-]+)")]
    private static partial Regex EmType();

    [GeneratedRegex(@"\b[A-Z]\d{4}[A-Z]\d{4}\b")]
    private static partial Regex Serial();
}
