using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenMega.Hardware;

/// <summary>The Remix's control chip (FTDI FT232R), opened one way or another.</summary>
public interface IRemixControlPort : IDisposable
{
    bool IsOpen { get; }
    int BytesToRead { get; }
    int Read(byte[] buffer, int offset, int count);
    void Write(byte[] buffer, int offset, int count);
    bool Rts { set; }
    /// <summary>Blocks until bytes arrive or <paramref name="ms"/> passes.</summary>
    void WaitForData(int ms);
    /// <summary>How quickly the chip passes bytes on, in milliseconds.</summary>
    int LatencyMs { get; }
}

/// <summary>Through the COM port. The FTDI chip holds bytes back up to 16 ms here.</summary>
[SupportedOSPlatform("windows")]
public sealed class SerialControlPort : IRemixControlPort
{
    private readonly SerialPort _port;

    public SerialControlPort(string portName)
    {
        _port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None, DtrEnable = true, RtsEnable = true, ReadTimeout = 50, WriteTimeout = 200,
        };
        _port.Open();
    }

    public bool IsOpen => _port.IsOpen;
    public int BytesToRead => _port.BytesToRead;
    public int Read(byte[] buffer, int offset, int count) => _port.Read(buffer, offset, count);
    public void Write(byte[] buffer, int offset, int count) => _port.Write(buffer, offset, count);
    public bool Rts { set => _port.RtsEnable = value; }
    public int LatencyMs => 16;

    public void WaitForData(int ms)
    {
        var until = Environment.TickCount64 + ms;
        while (_port.BytesToRead == 0 && Environment.TickCount64 < until) Thread.Sleep(1);
    }

    public void Dispose()
    {
        try { _port.Close(); } catch { }
        _port.Dispose();
    }
}

/// <summary>
/// Through FTDI's own driver library (ftd2xx.dll, installed with the FTDI driver). It can set the
/// chip's latency timer to 1 ms for this session, without admin rights, and wakes us the moment
/// bytes arrive. Controllers then answer in about 2 ms instead of 16.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class D2xxControlPort : IRemixControlPort
{
    private const uint OpenBySerial = 1, PurgeRx = 1, PurgeTx = 2, EventRxChar = 1;
    private nint _handle;
    private readonly EventWaitHandle _rxEvent = new(false, EventResetMode.AutoReset);

    public D2xxControlPort(string serial)
    {
        Check(FT_OpenEx(serial, OpenBySerial, out _handle), "open");
        try
        {
            Check(FT_SetBaudRate(_handle, 115200), "baud");
            Check(FT_SetDataCharacteristics(_handle, 8, 0, 0), "8N1");
            Check(FT_SetFlowControl(_handle, 0, 0, 0), "flow");
            Check(FT_SetLatencyTimer(_handle, 1), "latency");
            Check(FT_SetUSBParameters(_handle, 4096, 4096), "usb");
            Check(FT_SetTimeouts(_handle, 50, 200), "timeouts");
            Check(FT_SetDtr(_handle), "dtr");
            Check(FT_SetRts(_handle), "rts");
            Check(FT_Purge(_handle, PurgeRx | PurgeTx), "purge");
            Check(FT_SetEventNotification(_handle, EventRxChar, _rxEvent.SafeWaitHandle.DangerousGetHandle()), "events");
        }
        catch
        {
            FT_Close(_handle);
            _handle = 0;
            throw;
        }
    }

    /// <summary>Opens by serial number, or returns null if the library isn't there or the chip is busy.</summary>
    public static D2xxControlPort? TryOpen(string serial)
    {
        try { return new D2xxControlPort(serial); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or IOException) { return null; }
    }

    public bool IsOpen => _handle != 0;
    public int LatencyMs => 1;

    public int BytesToRead
    {
        get
        {
            Check(FT_GetQueueStatus(_handle, out var n), "status");
            return (int)n;
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        var tmp = offset == 0 ? buffer : new byte[count];
        Check(FT_Read(_handle, tmp, (uint)count, out var got), "read");
        if (offset != 0) Array.Copy(tmp, 0, buffer, offset, got);
        return (int)got;
    }

    public void Write(byte[] buffer, int offset, int count)
    {
        var tmp = offset == 0 && count == buffer.Length ? buffer : buffer.AsSpan(offset, count).ToArray();
        Check(FT_Write(_handle, tmp, (uint)count, out var sent), "write");
        if (sent != count) throw new TimeoutException("The Remix didn't take the command.");
    }

    public bool Rts { set => Check(value ? FT_SetRts(_handle) : FT_ClrRts(_handle), "rts"); }

    public void WaitForData(int ms)
    {
        if (BytesToRead > 0) return;
        _rxEvent.WaitOne(ms);
    }

    public void Dispose()
    {
        if (_handle != 0) FT_Close(_handle);
        _handle = 0;
        _rxEvent.Dispose();
    }

    private static void Check(uint status, string what)
    {
        if (status != 0) throw new IOException($"FTDI {what} failed (status {status}).");
    }

    private const string Lib = "ftd2xx.dll";
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] private static partial uint FT_OpenEx(string arg, uint flags, out nint handle);
    [LibraryImport(Lib)] private static partial uint FT_Close(nint h);
    [LibraryImport(Lib)] private static partial uint FT_SetBaudRate(nint h, uint baud);
    [LibraryImport(Lib)] private static partial uint FT_SetDataCharacteristics(nint h, byte wordLength, byte stopBits, byte parity);
    [LibraryImport(Lib)] private static partial uint FT_SetFlowControl(nint h, ushort flow, byte xon, byte xoff);
    [LibraryImport(Lib)] private static partial uint FT_SetLatencyTimer(nint h, byte ms);
    [LibraryImport(Lib)] private static partial uint FT_SetUSBParameters(nint h, uint inSize, uint outSize);
    [LibraryImport(Lib)] private static partial uint FT_SetTimeouts(nint h, uint readMs, uint writeMs);
    [LibraryImport(Lib)] private static partial uint FT_SetDtr(nint h);
    [LibraryImport(Lib)] private static partial uint FT_SetRts(nint h);
    [LibraryImport(Lib)] private static partial uint FT_ClrRts(nint h);
    [LibraryImport(Lib)] private static partial uint FT_Purge(nint h, uint mask);
    [LibraryImport(Lib)] private static partial uint FT_SetEventNotification(nint h, uint mask, nint eventHandle);
    [LibraryImport(Lib)] private static partial uint FT_GetQueueStatus(nint h, out uint rxBytes);
    [LibraryImport(Lib)] private static partial uint FT_Read(nint h, byte[] buffer, uint count, out uint read);
    [LibraryImport(Lib)] private static partial uint FT_Write(nint h, byte[] buffer, uint count, out uint written);
}
