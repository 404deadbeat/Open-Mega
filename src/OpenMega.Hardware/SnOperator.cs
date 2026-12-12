using System.IO.Ports;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace OpenMega.Hardware;

/// <summary>What the SN Operator reports about the cartridge in it.</summary>
public sealed record SnesCartStatus(bool Inserted, ushort Checksum, byte RomSizeCode, byte SramSizeCode)
{
    public int RomBytes => RomSizeCode is >= 7 and <= 13 ? 1024 << RomSizeCode : 0;
    public int SramBytes => SramSizeCode is >= 1 and <= 8 ? 1024 << SramSizeCode : 0;
}

/// <summary>An Epilogue Operator that's plugged in. CanRead: O-Mega knows its read commands (the SN Operator).</summary>
public sealed record OperatorDevice(string Name, string Port, bool CanRead);

/// <summary>A SNES game read from the SN Operator, checked against its own header.</summary>
public sealed record SnesCartImage(byte[] Rom, string Title, ushort Checksum, bool ChecksumOk, bool HiRom);

/// <summary>
/// Epilogue's SN Operator (USB 16D0:123E): reads SNES cartridges over its serial port.
/// Only the commands Epilogue's own Playback app was seen sending are used, byte for byte:
/// 15 (hello), 04 (status), 00 (read the game), 02 (read the save). Nothing is ever written
/// to the cartridge, and the firmware is never touched.
/// Each command is 64 bytes; each answer is 512-byte packets: a "c0de 00" start, the data, a "c0de 01" end.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SnOperator
{
    private const string UsbId = @"USB\VID_16D0&PID_123E&MI_00";

    // Recorded from Playback (the last 4 bytes are its check value for each command).
    private static readonly byte[] Hello = Command("15", "2fb93c26");
    private static readonly byte[] StatusCmd = Command("04", "b3556b81");
    private static readonly byte[] ReadGame = Command("0000000008000008", "9e410a4b");
    private static readonly byte[] ReadSave = Command("0200000008000008", "a8b0087c");

    /// <summary>
    /// Whichever Epilogue Operator is plugged in (SN, GB, ...): the name it reports ("GB Operator") and its
    /// serial port. The SN Operator comes first when several are, since O-Mega can read its cartridges.
    /// </summary>
    public static OperatorDevice? FindOperator()
    {
        using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
        if (usb is null) return null;
        var present = SerialPort.GetPortNames();
        var found = new List<OperatorDevice>();
        foreach (var dev in usb.GetSubKeyNames().Where(k => k.StartsWith("VID_16D0&PID_", StringComparison.OrdinalIgnoreCase) && k.EndsWith("&MI_00", StringComparison.OrdinalIgnoreCase)))
        {
            var baseId = dev[..^6];
            string? port = null;
            using (var serial = usb.OpenSubKey(dev))
                foreach (var inst in serial?.GetSubKeyNames() ?? [])
                {
                    using var p = serial!.OpenSubKey($@"{inst}\Device Parameters");
                    if (p?.GetValue("PortName") is string name && present.Contains(name, StringComparer.OrdinalIgnoreCase)) port = name;
                }
            if (port is null) continue;
            string? title = null;
            foreach (var other in usb.GetSubKeyNames().Where(k => k.StartsWith(baseId + "&MI_", StringComparison.OrdinalIgnoreCase)))
            {
                using var iface = usb.OpenSubKey(other);
                foreach (var inst in iface?.GetSubKeyNames() ?? [])
                {
                    using var i = iface!.OpenSubKey(inst);
                    if (i?.GetValue("FriendlyName") is string fn && fn.EndsWith("Operator", StringComparison.OrdinalIgnoreCase)) title = fn;
                }
            }
            if (title is null) continue; // some other device that shares the vendor number
            found.Add(new OperatorDevice(title, port, baseId.EndsWith("PID_123E", StringComparison.OrdinalIgnoreCase)));
        }
        return found.OrderBy(d => !d.CanRead).FirstOrDefault();
    }

    /// <summary>The SN Operator's serial port ("COM9"), or null when it isn't plugged in.</summary>
    public static string? FindPort()
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{UsbId}");
        if (key is null) return null;
        var present = SerialPort.GetPortNames();
        foreach (var instance in key.GetSubKeyNames())
        {
            using var p = key.OpenSubKey($@"{instance}\Device Parameters");
            if (p?.GetValue("PortName") is string port && present.Contains(port, StringComparer.OrdinalIgnoreCase)) return port;
        }
        return null;
    }

    /// <summary>Asks what's in the slot. Throws IOException / UnauthorizedAccessException (in use by another app).</summary>
    public static SnesCartStatus Status(string port)
    {
        using var s = Open(port);
        Exchange(s, Hello, 4, CancellationToken.None);
        var reply = Exchange(s, StatusCmd, 4, CancellationToken.None);
        if (reply.Length < 17) throw new IOException("The SN Operator didn't answer.");
        var checksum = (ushort)(reply[13] | reply[14] << 8);
        var romCode = reply[16];
        return new SnesCartStatus(checksum != 0 && romCode is >= 7 and <= 13, checksum, romCode, reply[15]);
    }

    /// <summary>Reads the whole game (a few seconds). <paramref name="progress"/> gets (bytes, expected bytes).</summary>
    public static SnesCartImage ReadRom(string port, Action<long, long>? progress, CancellationToken ct)
    {
        using var s = Open(port);
        Exchange(s, Hello, 4, ct);
        var status = Exchange(s, StatusCmd, 4, ct);
        var expected = status.Length >= 17 && status[16] is >= 7 and <= 13 ? 1024L << status[16] : 0;
        var rom = Exchange(s, ReadGame, 16 * 1024 * 1024 / 512, ct, done => progress?.Invoke(done, expected));
        return Check(rom);
    }

    /// <summary>Reads the cartridge's save memory (empty when it has none).</summary>
    public static byte[] ReadSram(string port, CancellationToken ct)
    {
        using var s = Open(port);
        Exchange(s, Hello, 4, ct);
        return Exchange(s, ReadSave, 1024, ct);
    }

    /// <summary>Finds the SNES header (LoROM at 0x7FC0, HiROM at 0xFFC0) and checks the game's checksum.</summary>
    public static SnesCartImage Check(byte[] rom)
    {
        var sum = 0;
        foreach (var b in rom) sum += b;
        var actual = (ushort)sum;
        foreach (var (at, hi) in new[] { (0xFFC0, true), (0x7FC0, false) })
        {
            if (rom.Length < at + 0x20) continue;
            var cks = (ushort)(rom[at + 0x1E] | rom[at + 0x1F] << 8);
            var cmp = (ushort)(rom[at + 0x1C] | rom[at + 0x1D] << 8);
            if ((cks ^ cmp) != 0xFFFF) continue;
            var title = new string(rom.Skip(at).Take(21).Select(b => b is >= 0x20 and < 0x7F ? (char)b : ' ').ToArray()).Trim();
            return new SnesCartImage(rom, title, cks, cks == actual, hi);
        }
        return new SnesCartImage(rom, "", 0, false, false);
    }

    private static SerialPort Open(string port)
    {
        var s = new SerialPort(port, 115200) { ReadTimeout = 3000, WriteTimeout = 2000, DtrEnable = true, ReadBufferSize = 1 << 20 };
        s.Open();
        s.DiscardInBuffer();
        return s;
    }

    /// <summary>Sends a command and returns the data between its start and end packets.</summary>
    private static byte[] Exchange(SerialPort s, byte[] command, int maxPackets, CancellationToken ct, Action<long>? progress = null)
    {
        s.Write(command, 0, command.Length);
        var packet = new byte[512];
        ReadPacket(s, packet, ct);
        if (!IsFrame(packet, 0)) throw new InvalidDataException("The SN Operator answered out of step.");
        // "c0de 00 <command> <its inverse>" starts the answer; "c0de 00 fe <code>" is a refusal.
        if (packet[3] == 0xFE) throw new IOException($"The SN Operator refused the request (code {packet[4]:X2}).");
        using var data = new MemoryStream();
        for (var i = 0; i <= maxPackets; i++)
        {
            ct.ThrowIfCancellationRequested();
            ReadPacket(s, packet, ct);
            if (IsFrame(packet, 1)) return data.ToArray();
            data.Write(packet);
            progress?.Invoke(data.Length);
        }
        throw new InvalidDataException("The SN Operator sent more than expected.");
    }

    private static bool IsFrame(byte[] p, byte kind) => p[0] == 0xC0 && p[1] == 0xDE && p[2] == kind && p.Skip(6).Take(26).All(b => b == 0);

    private static void ReadPacket(SerialPort s, byte[] packet, CancellationToken ct)
    {
        var n = 0;
        while (n < packet.Length)
        {
            ct.ThrowIfCancellationRequested();
            try { n += s.Read(packet, n, packet.Length - n); }
            catch (TimeoutException) { throw new TimeoutException("The SN Operator stopped answering."); }
        }
    }

    private static byte[] Command(string startHex, string checkHex)
    {
        var c = new byte[64];
        var start = Convert.FromHexString(startHex);
        start.CopyTo(c, 0);
        Convert.FromHexString(checkHex).CopyTo(c, 60);
        return c;
    }
}
