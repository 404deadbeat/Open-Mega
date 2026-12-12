namespace OpenMega.Core.Emulation;

/// <summary>
/// A SNES cartridge's label, read from the 256 bytes at bus address $00:FF00 (the header is at
/// $00:FFC0 for both LoROM and HiROM boards).
/// </summary>
public sealed record SnesHeader(string Title, byte MapMode, byte CartType, byte RomSizeCode, byte SramSizeCode, byte Region, ushort Checksum)
{
    /// <summary>Size the header gives: 1 KB shifted by its code (0x09 = 512 KB).</summary>
    public int RomBytes => 1024 << RomSizeCode;

    /// <summary>
    /// HiROM boards (and SA-1 / S-DD1, which show the ROM the same way at power-on) are read straight
    /// through from bank $C0. LoROM boards show 32 KB per bank at $8000-$FFFF from bank $00.
    /// </summary>
    public bool ReadsFromC0 => (MapMode & 0x0F) is 0x01 or 0x03 || MapMode == 0x32;

    /// <summary>ExHiROM (over 4 MB) and very large LoROM boards are laid out differently: not read yet.</summary>
    public string? Unsupported =>
        (MapMode & 0x0F) == 0x05 ? "Cartridges over 4 MB (ExHiROM) can't be read through the module yet."
        : !ReadsFromC0 && RomBytes > 2 << 20 ? "LoROM cartridges over 2 MB can't be read through the module yet."
        : null;

    public string? RegionName => Region switch
    {
        0x00 => "Japan",
        0x01 => "USA",
        0x02 or >= 0x03 and <= 0x0C => "Europe",
        0x0D => "Korea",
        _ => null,
    };

    /// <summary>Parses the 256 bytes read at $00:FF00. Null if they aren't a valid header.</summary>
    public static SnesHeader? TryParse(ReadOnlySpan<byte> block)
    {
        if (block.Length < 0xE0) return null;
        var complement = (ushort)(block[0xDC] | block[0xDD] << 8);
        var checksum = (ushort)(block[0xDE] | block[0xDF] << 8);
        if ((checksum ^ complement) != 0xFFFF) return null;
        if (block[0xD7] is < 0x07 or > 0x0D) return null;
        var title = new string(block.Slice(0xC0, 21).ToArray().Select(b => b is >= 0x20 and < 0x7F ? (char)b : ' ').ToArray()).Trim();
        return new SnesHeader(title, block[0xD5], block[0xD6], block[0xD7], block[0xD8], block[0xD9], checksum);
    }

    /// <summary>True when the sum of every byte matches the checksum in the header.</summary>
    public static bool ChecksumMatches(byte[] rom, ushort checksum)
    {
        var sum = 0;
        foreach (var b in rom) sum += b;
        return (ushort)sum == checksum;
    }
}
