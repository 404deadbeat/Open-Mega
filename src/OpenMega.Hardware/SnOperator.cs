using System.IO.Ports;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace OpenMega.Hardware;

/// <summary>Which Epilogue Operator it is. Unknown: one O-Mega recognises but can't read yet.</summary>
public enum OperatorKind { Unknown, Sn, Gb }

/// <summary>An Epilogue Operator that's plugged in: the name it reports ("GB Operator") and its serial port.</summary>
public sealed record OperatorDevice(string Name, string Port, OperatorKind Kind)
{
    public bool CanRead => Kind != OperatorKind.Unknown;
}

/// <summary>What the SN Operator reports about the cartridge in it.</summary>
public sealed record SnesCartStatus(bool Inserted, ushort Checksum, byte RomSizeCode, byte SramSizeCode)
{
    public int RomBytes => RomSizeCode is >= 7 and <= 13 ? 1024 << RomSizeCode : 0;
    public int SramBytes => SramSizeCode is >= 1 and <= 8 ? 1024 << SramSizeCode : 0;
}

/// <summary>A SNES game read from the SN Operator, checked against its own header.</summary>
public sealed record SnesCartImage(byte[] Rom, string Title, ushort Checksum, bool ChecksumOk, bool HiRom);

/// <summary>What the GB Operator reports: the Game Boy cartridge header's type, size codes and checksums.</summary>
public sealed record GbCartStatus(bool Inserted, byte CartType, byte RomSizeCode, byte RamSizeCode, byte HeaderCheck, ushort GlobalChecksum)
{
    /// <summary>The game's size (32 KB doubled per size code).</summary>
    public int RomBytes => RomSizeCode <= 8 ? 32 * 1024 << RomSizeCode : 0;

    /// <summary>The save memory's size, from the header's code.</summary>
    public int RamBytes => RamSizeCode switch { 1 => 2 * 1024, 2 => 8 * 1024, 3 => 32 * 1024, 4 => 128 * 1024, 5 => 64 * 1024, _ => 0 };

    /// <summary>A checksum-like number naming this cartridge, to tell carts apart.</summary>
    public ushort Id => (ushort)(GlobalChecksum ^ HeaderCheck << 8 ^ CartType);
}

/// <summary>A Game Boy game read from the GB Operator, checked against its own header.</summary>
public sealed record GbCartImage(byte[] Rom, string Title, bool Color, bool ChecksumOk);

/// <summary>
/// Epilogue's Operators (USB 16D0): the SN Operator (SNES, 123E) and the GB Operator (Game Boy, 123D),
/// over their serial ports. Only the commands Epilogue's own Playback app was seen sending are used:
/// 15 (hello), 04 (status), 00 (read the game), 02 (read the save). Playback puts the cartridge's game
/// and save sizes in 00 and 02 (from the cartridge's header) and ends every command with a CRC; O-Mega
/// builds them the same way, and they come out byte for byte as recorded. Nothing is ever written to
/// a cartridge (Playback's 03, which writes the save back, is never sent), and the firmware is never touched.
/// Each command is 64 bytes; each answer is 512-byte packets: a "c0de 00" start, the data, a "c0de 01" end.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SnOperator
{
    private static readonly byte[] Hello = Build(0x15);
    private static readonly byte[] StatusCmd = Build(0x04);

    /// <summary>
    /// A command as Playback sends it: the command byte, the game's size in 64 KB units and the save's size
    /// in bytes (both low byte first, at 4 and 6), zeros, then CRC-32/MPEG-2 of the first 60 bytes, low byte first.
    /// </summary>
    public static byte[] Build(byte command, ushort gameUnits = 0, ushort saveBytes = 0)
    {
        var c = new byte[64];
        c[0] = command;
        c[4] = (byte)gameUnits;
        c[5] = (byte)(gameUnits >> 8);
        c[6] = (byte)saveBytes;
        c[7] = (byte)(saveBytes >> 8);
        var crc = Crc32Mpeg2(c, 60);
        c[60] = (byte)crc;
        c[61] = (byte)(crc >> 8);
        c[62] = (byte)(crc >> 16);
        c[63] = (byte)(crc >> 24);
        return c;
    }

    private static uint Crc32Mpeg2(byte[] data, int length)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < length; i++)
        {
            crc ^= (uint)data[i] << 24;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 0x80000000) != 0 ? crc << 1 ^ 0x04C11DB7 : crc << 1;
        }
        return crc;
    }

    /// <summary>
    /// Whichever Epilogue Operator is plugged in (SN, GB, ...): the name it reports ("GB Operator") and its
    /// serial port. One O-Mega can read comes first when several are.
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
            var kind = baseId.EndsWith("PID_123E", StringComparison.OrdinalIgnoreCase) ? OperatorKind.Sn
                : baseId.EndsWith("PID_123D", StringComparison.OrdinalIgnoreCase) ? OperatorKind.Gb
                : OperatorKind.Unknown;
            found.Add(new OperatorDevice(title, port, kind));
        }
        return found.OrderBy(d => !d.CanRead).FirstOrDefault();
    }

    // ---- SN Operator (Super Nintendo) ----

    /// <summary>Asks what's in the slot. Throws IOException / UnauthorizedAccessException (in use by another app).</summary>
    public static SnesCartStatus Status(string port)
    {
        using var s = Open(port);
        var reply = AskStatus(s, CancellationToken.None);
        if (reply.Length < 17) throw new IOException("The SN Operator didn't answer.");
        var checksum = (ushort)(reply[13] | reply[14] << 8);
        var romCode = reply[16];
        return new SnesCartStatus(checksum != 0 && romCode is >= 7 and <= 13, checksum, romCode, reply[15]);
    }

    /// <summary>Reads the whole game (about a second). <paramref name="progress"/> gets (bytes, expected bytes).</summary>
    public static SnesCartImage ReadRom(string port, Action<long, long>? progress, CancellationToken ct)
    {
        using var s = Open(port);
        var status = Status(AskStatus(s, ct));
        if (!status.Inserted) throw new IOException("There's no cartridge in the SN Operator.");
        var rom = Exchange(s, Build(0x00, (ushort)(status.RomBytes / 65536), SaveField(status.SramBytes)), status.RomBytes / 512 + 8, ct,
            done => progress?.Invoke(done, status.RomBytes));
        return Check(rom);
    }

    /// <summary>Reads the cartridge's save memory (empty when it has none).</summary>
    public static byte[] ReadSram(string port, CancellationToken ct)
    {
        using var s = Open(port);
        var status = Status(AskStatus(s, ct));
        if (!status.Inserted || status.SramBytes is 0 or > 0xFFFF) return [];
        return Exchange(s, Build(0x02, (ushort)(status.RomBytes / 65536), (ushort)status.SramBytes), status.SramBytes / 512 + 8, ct);
    }

    private static SnesCartStatus Status(byte[] reply) =>
        reply.Length < 17 ? new SnesCartStatus(false, 0, 0, 0)
            : new SnesCartStatus((reply[13] | reply[14] << 8) != 0 && reply[16] is >= 7 and <= 13, (ushort)(reply[13] | reply[14] << 8), reply[16], reply[15]);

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

    // ---- GB Operator (Game Boy / Game Boy Color) ----

    /// <summary>Asks the GB Operator what's in the slot.</summary>
    public static GbCartStatus GbStatus(string port)
    {
        using var s = Open(port);
        return GbStatus(AskStatus(s, CancellationToken.None));
    }

    private static GbCartStatus GbStatus(byte[] r)
    {
        if (r.Length < 20) return new GbCartStatus(false, 0, 0, 0, 0, 0);
        // A Game Boy cartridge's header: type, sizes and checksums, as the cartridge has them.
        var header = r.AsSpan(14, 6);
        var blank = !header.ContainsAnyExcept((byte)0) || !header.ContainsAnyExcept((byte)0xFF);
        var inserted = r[0] == 0x0A && !blank && r[15] <= 8;
        return new GbCartStatus(inserted, r[14], r[15], r[16], r[17], (ushort)(r[18] << 8 | r[19]));
    }

    /// <summary>
    /// Whether O-Mega can read this cartridge the way Playback does: a game of at least 64 KB and a save
    /// that fits the command (up to 32 KB). Null when it can, else why not.
    /// </summary>
    public static string? GbUnsupported(GbCartStatus st) =>
        st.RomBytes < 65536 ? "O-Mega can't read cartridges this small yet."
        : st.RamBytes > 0xFFFF ? "O-Mega can't read this cartridge's big save yet."
        : null;

    /// <summary>Reads the whole Game Boy game. <paramref name="progress"/> gets (bytes, expected bytes).</summary>
    public static GbCartImage ReadGbRom(string port, Action<long, long>? progress, CancellationToken ct)
    {
        using var s = Open(port);
        var st = GbStatus(AskStatus(s, ct));
        if (!st.Inserted) throw new IOException("There's no cartridge in the GB Operator.");
        if (GbUnsupported(st) is { } why) throw new IOException(why);
        var rom = Exchange(s, Build(0x00, (ushort)(st.RomBytes / 65536), (ushort)st.RamBytes), st.RomBytes / 512 + 8, ct,
            done => progress?.Invoke(done, st.RomBytes));
        return CheckGb(rom);
    }

    /// <summary>Reads the Game Boy cartridge's save (empty when it has none).</summary>
    public static byte[] ReadGbSave(string port, CancellationToken ct)
    {
        using var s = Open(port);
        var st = GbStatus(AskStatus(s, ct));
        if (!st.Inserted || st.RamBytes == 0 || GbUnsupported(st) != null) return [];
        return Exchange(s, Build(0x02, (ushort)(st.RomBytes / 65536), (ushort)st.RamBytes), st.RamBytes / 512 + 8, ct);
    }

    /// <summary>Checks a Game Boy game against its header's two checksums, and reads its title.</summary>
    public static GbCartImage CheckGb(byte[] rom)
    {
        if (rom.Length < 0x150) return new GbCartImage(rom, "", false, false);
        var header = 0;
        for (var i = 0x134; i <= 0x14C; i++) header = header - rom[i] - 1;
        var global = 0;
        for (var i = 0; i < rom.Length; i++) if (i is not (0x14E or 0x14F)) global += rom[i];
        var ok = (byte)header == rom[0x14D] && (ushort)global == (rom[0x14E] << 8 | rom[0x14F]);
        var color = rom[0x143] is 0x80 or 0xC0;
        // The title is 16 characters on early games, 11 (or 15) on Color-era ones.
        var length = color ? 11 : 16;
        var title = new string(rom.Skip(0x134).Take(length).TakeWhile(b => b != 0).Select(b => b is >= 0x20 and < 0x7F ? (char)b : ' ').ToArray()).Trim();
        return new GbCartImage(rom, title, color, ok);
    }

    // ---- Shared ----

    /// <summary>The save size field of a command: 0 when it doesn't fit (O-Mega won't read such a save).</summary>
    private static ushort SaveField(int bytes) => bytes is > 0 and <= 0xFFFF ? (ushort)bytes : (ushort)0;

    private static byte[] AskStatus(SerialPort s, CancellationToken ct)
    {
        Exchange(s, Hello, 4, ct);
        return Exchange(s, StatusCmd, 4, ct);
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
        if (!IsFrame(packet, 0)) throw new InvalidDataException("The Operator answered out of step.");
        // "c0de 00 <command> <its inverse>" starts the answer; "c0de 00 fe <code>" is a refusal.
        if (packet[3] == 0xFE) throw new IOException($"The Operator refused the request (code {packet[4]:X2}).");
        using var data = new MemoryStream();
        for (var i = 0; i <= maxPackets; i++)
        {
            ct.ThrowIfCancellationRequested();
            ReadPacket(s, packet, ct);
            if (IsFrame(packet, 1)) return data.ToArray();
            data.Write(packet);
            progress?.Invoke(data.Length);
        }
        throw new InvalidDataException("The Operator sent more than expected.");
    }

    private static bool IsFrame(byte[] p, byte kind) => p[0] == 0xC0 && p[1] == 0xDE && p[2] == kind && p.Skip(6).Take(26).All(b => b == 0);

    private static void ReadPacket(SerialPort s, byte[] packet, CancellationToken ct)
    {
        var n = 0;
        while (n < packet.Length)
        {
            ct.ThrowIfCancellationRequested();
            try { n += s.Read(packet, n, packet.Length - n); }
            catch (TimeoutException) { throw new TimeoutException("The Operator stopped answering."); }
        }
    }
}
