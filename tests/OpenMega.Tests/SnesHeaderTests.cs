using OpenMega.Core.Emulation;
using Xunit;

namespace OpenMega.Tests;

public class SnesHeaderTests
{
    /// <summary>The 256 bytes at $00:FF00 as the SNES module returned them in the recording (a LoROM cart).</summary>
    private static byte[] Block(byte map = 0x20, byte size = 0x09)
    {
        var b = Enumerable.Repeat((byte)0xFF, 256).ToArray();
        "MONOPOLY             "u8.CopyTo(b.AsSpan(0xC0));
        b[0xD5] = map; b[0xD6] = 0x00; b[0xD7] = size; b[0xD8] = 0x00; b[0xD9] = 0x01; b[0xDA] = 0x73; b[0xDB] = 0x01;
        b[0xDC] = 0x89; b[0xDD] = 0x41; b[0xDE] = 0x76; b[0xDF] = 0xBE;
        return b;
    }

    [Fact]
    public void ParsesTheRecordedHeader()
    {
        var h = SnesHeader.TryParse(Block())!;
        Assert.Equal("MONOPOLY", h.Title);
        Assert.Equal(512 * 1024, h.RomBytes);
        Assert.False(h.ReadsFromC0);
        Assert.Equal("USA", h.RegionName);
        Assert.Equal(0xBE76, h.Checksum);
        Assert.Null(h.Unsupported);
    }

    [Fact]
    public void RejectsBadComplement()
    {
        var b = Block();
        b[0xDC] = 0;
        Assert.Null(SnesHeader.TryParse(b));
        Assert.Null(SnesHeader.TryParse(Enumerable.Repeat((byte)0xFF, 256).ToArray()));
    }

    [Fact]
    public void BoardLayouts()
    {
        Assert.True(SnesHeader.TryParse(Block(0x21))!.ReadsFromC0);   // HiROM
        Assert.True(SnesHeader.TryParse(Block(0x31))!.ReadsFromC0);   // FastROM HiROM
        Assert.True(SnesHeader.TryParse(Block(0x23))!.ReadsFromC0);   // SA-1
        Assert.False(SnesHeader.TryParse(Block(0x30))!.ReadsFromC0);  // FastROM LoROM
        Assert.NotNull(SnesHeader.TryParse(Block(0x35, 0x0D))!.Unsupported); // ExHiROM
        Assert.NotNull(SnesHeader.TryParse(Block(0x20, 0x0C))!.Unsupported); // 4 MB LoROM
    }

    [Fact]
    public void Checksum()
    {
        var rom = new byte[] { 1, 2, 3, 250 };
        Assert.True(SnesHeader.ChecksumMatches(rom, 256));
        Assert.False(SnesHeader.ChecksumMatches(rom, 255));
    }
}
