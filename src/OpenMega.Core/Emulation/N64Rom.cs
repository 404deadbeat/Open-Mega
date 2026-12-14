using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;

namespace OpenMega.Core.Emulation;

/// <summary>Reads an N64 ROM header and checks the ROM's built-in checksum.</summary>
public sealed class N64Rom
{
    public string Title { get; }
    /// <summary>4-letter product code, e.g. "NTEE" (cartridge type + game + region).</summary>
    public string GameCode { get; }
    public byte Version { get; }
    public uint Crc1 { get; }
    public uint Crc2 { get; }
    public string? CicChip { get; }

    private N64Rom(byte[] rom)
    {
        Title = Encoding.ASCII.GetString(rom, 0x20, 20).Trim('\0', ' ');
        GameCode = Encoding.ASCII.GetString(rom, 0x3B, 4).Trim('\0', ' ');
        Version = rom[0x3F];
        Crc1 = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x10));
        Crc2 = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x14));
        if (rom.Length >= 0x1000) CicChip = DetectCic(rom);
    }

    /// <summary>True when <paramref name="data"/> starts with a big-endian (.z64) N64 header.</summary>
    public static bool IsZ64(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && data[0] == 0x80 && data[1] == 0x37 && data[2] == 0x12 && data[3] == 0x40;

    public static N64Rom? TryParse(byte[] rom) => rom.Length >= 0x40 && IsZ64(rom) ? new N64Rom(rom) : null;

    /// <summary>
    /// The flash cart in the slot, when the cartridge's start isn't a game header but a flash cart's own start-up code:
    /// "SummerCart64" (seen from the Remix's N64 module: its loader begins lui t2,0xB000 / lui t1,0xA400 / …), or null.
    /// </summary>
    public static string? FlashCartName(ReadOnlySpan<byte> start) =>
        !IsZ64(start) && start.StartsWith(SummerCart64Start) ? "SummerCart64" : null;

    private static readonly byte[] SummerCart64Start = Convert.FromHexString("3C0AB0003C09A400254B0FC0253D1FF08D5F0040AD3F0040");

    /// <summary>The boot code identifies the lockout chip, which decides the checksum seed.</summary>
    private static string? DetectCic(byte[] rom) => Crc32.HashToUInt32(rom.AsSpan(0x40, 0x1000 - 0x40)) switch
    {
        0x6170A4A1 => "6101",
        0x90BB6CB5 => "6102",
        0x0B050EE0 => "6103",
        0x98BC2C86 => "6105",
        0xACC8580A => "6106",
        0x009E9EA3 => "7102",
        _ => null,
    };

    /// <summary>
    /// Recomputes the header checksum over the first 1 MB of game code.
    /// Returns null when the chip is unknown (can't tell), else whether it matches.
    /// </summary>
    public static bool? VerifyChecksum(byte[] rom)
    {
        var info = TryParse(rom);
        if (info?.CicChip is not { } cic || rom.Length < 0x101000) return null;
        uint seed = cic switch { "6103" => 0xA3886759, "6105" => 0xDF26F436, "6106" => 0x1FEA617A, _ => 0xF8CA4DDC };
        uint t1 = seed, t2 = seed, t3 = seed, t4 = seed, t5 = seed, t6 = seed;
        for (var i = 0x1000; i < 0x101000; i += 4)
        {
            var d = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(i));
            if (t6 + d < t6) t4++;
            t6 += d;
            t3 ^= d;
            var r = uint.RotateLeft(d, (int)(d & 0x1F));
            t5 += r;
            if (t2 > d) t2 ^= r; else t2 ^= t6 ^ d;
            if (cic == "6105") t1 += BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x0750 + (i & 0xFF))) ^ d;
            else t1 += t5 ^ d;
        }
        uint c1, c2;
        switch (cic)
        {
            case "6103": c1 = (t6 ^ t4) + t3; c2 = (t5 ^ t2) + t1; break;
            case "6106": c1 = t6 * t4 + t3; c2 = t5 * t2 + t1; break;
            default: c1 = t6 ^ t4 ^ t3; c2 = t5 ^ t2 ^ t1; break;
        }
        return c1 == info.Crc1 && c2 == info.Crc2;
    }

    /// <summary>
    /// True when the data read at <paramref name="offset"/> lies past the end of the cartridge:
    /// it comes back as open bus (each 16-bit word = its own address) or as a mirror of the start.
    /// </summary>
    public static bool IsPastEnd(ReadOnlySpan<byte> chunk, ReadOnlySpan<byte> romStart, int offset) =>
        offset > 0 && chunk.Length >= 4096 && romStart.Length >= 4096 &&
        (IsOpenBus(chunk, offset) || chunk[..4096].SequenceEqual(romStart[..4096]));

    private static bool IsOpenBus(ReadOnlySpan<byte> block, int offset)
    {
        for (var i = 0; i < 64; i += 2)
        {
            var w = (ushort)((block[i] << 8) | block[i + 1]);
            if (w != (ushort)(offset + i)) return false;
        }
        return true;
    }
}
