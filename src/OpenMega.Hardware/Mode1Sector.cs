namespace OpenMega.Hardware;

/// <summary>
/// Builds a full 2352-byte CD sector (mode 1, as on Saturn and Sega CD discs) from its 2048 bytes of
/// data: sync, address, EDC and the ECC error-correction bytes (ECMA-130). Used when a drive won't
/// hand over raw mode-1 sectors; the result is byte-for-byte what a raw read gives.
/// </summary>
public static class Mode1Sector
{
    private static readonly byte[] EccF = new byte[256], EccB = new byte[256];
    private static readonly uint[] Edc = new uint[256];

    static Mode1Sector()
    {
        for (var i = 0; i < 256; i++)
        {
            var j = (i << 1) ^ ((i & 0x80) != 0 ? 0x11D : 0);
            EccF[i] = (byte)j;
            EccB[i ^ j] = (byte)i;
            var edc = (uint)i;
            for (var k = 0; k < 8; k++) edc = (edc >> 1) ^ ((edc & 1) != 0 ? 0xD8018001u : 0);
            Edc[i] = edc;
        }
    }

    /// <summary>Writes the full sector for <paramref name="lba"/> into <paramref name="sector"/> (2352 bytes).</summary>
    public static void Build(ReadOnlySpan<byte> data2048, int lba, Span<byte> sector)
    {
        sector[0] = 0;
        sector[1..11].Fill(0xFF);
        sector[11] = 0;
        var msf = lba + 150;
        sector[12] = Bcd(msf / 75 / 60);
        sector[13] = Bcd(msf / 75 % 60);
        sector[14] = Bcd(msf % 75);
        sector[15] = 1;
        data2048[..2048].CopyTo(sector[16..]);
        var edc = 0u;
        foreach (var b in sector[..0x810]) edc = (edc >> 8) ^ Edc[(edc ^ b) & 0xFF];
        sector[0x810] = (byte)edc;
        sector[0x811] = (byte)(edc >> 8);
        sector[0x812] = (byte)(edc >> 16);
        sector[0x813] = (byte)(edc >> 24);
        sector[0x814..0x81C].Clear();
        EccBlock(sector, 86, 24, 2, 86, 0x81C);  // P parity
        EccBlock(sector, 52, 43, 86, 88, 0x8C8); // Q parity
    }

    private static void EccBlock(Span<byte> sector, int majorCount, int minorCount, int majorMult, int minorInc, int dest)
    {
        var src = sector[0xC..];
        var size = majorCount * minorCount;
        for (var major = 0; major < majorCount; major++)
        {
            var index = (major >> 1) * majorMult + (major & 1);
            byte a = 0, b = 0;
            for (var minor = 0; minor < minorCount; minor++)
            {
                var t = src[index];
                index += minorInc;
                if (index >= size) index -= size;
                a ^= t;
                b ^= t;
                a = EccF[a];
            }
            a = EccB[EccF[a] ^ b];
            sector[dest + major] = a;
            sector[dest + major + majorCount] = (byte)(a ^ b);
        }
    }

    private static byte Bcd(int v) => (byte)((v / 10 << 4) | (v % 10));
}
