using System.IO.Ports;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("OpenMega.Tests")]

namespace OpenMega.Hardware;

/// <summary>State of one controller port on the Remix's Element Module (N64 controller layout).</summary>
public readonly record struct RemixPadState(int Port, byte Buttons1, byte Buttons2, sbyte StickX, sbyte StickY)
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

/// <summary>
/// Talks to the Polymega Remix over its FT232R serial link (115200 8N1), without the Polymega app.
///
/// Protocol, as observed from the Polymega app (see F:\OpenMega\Captures):
///   wake      RTS low 1 s → high. The Remix prints "EM Type: N64", "EM Ready.", "Game Inserted" as
///             length-prefixed text: 00 LEN ascii.
///   0x17 0x00 controller info for the 4 ports → 19 0D + 3 bytes per port (FF FF FF = empty,
///             05 00 xx = N64 controller) + status byte.
///   0x17 0x0F read controllers → 19 LEN + 4 bytes per connected controller + status byte.
///
/// This class sends ONLY 0x17 0x00 and 0x17 0x0F (plus the RTS wake pulse). It never sends the
/// cartridge-read commands (04/05/0A), never starts the multi-port chip (02 01), and never touches
/// the firmware (DFU) interface.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class RemixLink : IDisposable
{
    private static readonly byte[] InfoCommand = [0x17, 0x00];
    private static readonly byte[] PollCommand = [0x17, 0x0F];

    private readonly Lock _gate = new();
    private SerialPort? _port;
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

    /// <summary>Opens the link on <paramref name="portName"/> if it isn't already open there.</summary>
    public void Open(string portName)
    {
        lock (_gate)
        {
            if (IsOpen && PortName == portName) return;
            CloseCore();
            try
            {
                var p = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
                {
                    Handshake = Handshake.None,
                    DtrEnable = true,
                    RtsEnable = true,
                    ReadTimeout = 50,
                    WriteTimeout = 200,
                };
                p.Open();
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
        try { _port?.Close(); } catch { }
        _port?.Dispose();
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
            Thread.Sleep(300);
            port.RtsEnable = false;
            Thread.Sleep(1000);
            port.RtsEnable = true;
            ReadFor(port, 2500); // boot messages: module type, cartridge

            var nextInfo = DateTime.MinValue;
            while (!_stop)
            {
                if (DateTime.UtcNow >= nextInfo)
                {
                    Send(port, InfoCommand);
                    ReadFor(port, 40);
                    nextInfo = DateTime.UtcNow.AddSeconds(1);
                }
                Send(port, PollCommand);
                ReadFor(port, 16);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            // Unplugged or taken by another program.
            LastError = ex.Message;
            lock (_gate) { try { _port?.Close(); } catch { } _port = null; PortName = null; _connectedPorts = []; }
            Changed?.Invoke();
        }
    }

    private static void Send(SerialPort port, byte[] command) => port.Write(command, 0, command.Length);

    private void ReadFor(SerialPort port, int ms)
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

    /// <summary>Splits the incoming bytes into controller replies (19 LEN ...) and text (00 LEN ascii).</summary>
    private void Parse()
    {
        var i = 0;
        while (i < _rx.Count)
        {
            var b = _rx[i];
            if ((b == 0x19 || b == 0x00) && i + 1 < _rx.Count)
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
        var changed = false;
        if (EmType().Match(s) is { Success: true } m && ModuleType != m.Groups[1].Value)
        {
            ModuleType = m.Groups[1].Value;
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
        if (p.Length == 13)
        {
            // Info: 4 ports × 3 bytes + status. FF FF FF = no controller.
            var ports = new List<int>();
            for (var port = 0; port < 4; port++)
                if (p[port * 3] != 0xFF) ports.Add(port + 1);
            if (!ports.SequenceEqual(_connectedPorts))
            {
                _connectedPorts = ports.ToArray();
                Changed?.Invoke();
            }
        }
        else if (p.Length >= 5 && (p.Length - 1) % 4 == 0)
        {
            // Controllers: 4 bytes each, in port order, + status.
            var count = (p.Length - 1) / 4;
            for (var k = 0; k < count; k++)
            {
                var portNo = k < _connectedPorts.Length ? _connectedPorts[k] : k + 1;
                PadState?.Invoke(new RemixPadState(portNo, p[k * 4], p[k * 4 + 1], (sbyte)p[k * 4 + 2], (sbyte)p[k * 4 + 3]));
            }
        }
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
