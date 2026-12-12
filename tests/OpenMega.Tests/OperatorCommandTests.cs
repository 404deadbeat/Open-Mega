using OpenMega.Hardware;
using Xunit;

namespace OpenMega.Tests;

public class OperatorCommandTests
{
    // Commands recorded from Epilogue's Playback (the first bytes and the 4-byte check at the end).
    [Theory]
    [InlineData(0x04, 0, 0, "b3556b81")]       // status
    [InlineData(0x15, 0, 0, "2fb93c26")]       // hello
    [InlineData(0x00, 8, 0x0800, "9e410a4b")]  // SN: read Super Mario Kart (512 KB, 2 KB save)
    [InlineData(0x02, 8, 0x0800, "a8b0087c")]  // SN: read its save
    [InlineData(0x02, 32, 0x8000, "f9779360")] // GB: Pokemon Gold's save (2 MB, 32 KB save)
    [InlineData(0x00, 16, 0x2000, "ec6af450")] // GB: read Oracle of Ages (1 MB, 8 KB save)
    [InlineData(0x02, 16, 0x2000, "da9bf667")] // GB: its save
    [InlineData(0x09, 0, 0, "9c0be428")]
    public void Commands_come_out_as_Playback_sends_them(int command, int gameUnits, int saveBytes, string check)
    {
        if (!OperatingSystem.IsWindows()) return;
        var c = SnOperator.Build((byte)command, (ushort)gameUnits, (ushort)saveBytes);
        Assert.Equal(64, c.Length);
        Assert.Equal(check, Convert.ToHexString(c, 60, 4).ToLowerInvariant());
    }

    [Fact]
    public void Game_Boy_sizes_come_from_the_header_codes()
    {
        var oracle = new GbCartStatus(true, 0x1B, 5, 2, 0xEE, 0);
        Assert.Equal(1024 * 1024, oracle.RomBytes);
        Assert.Equal(8 * 1024, oracle.RamBytes);
        Assert.Equal(32 * 1024, new GbCartStatus(true, 0x10, 6, 3, 0, 0).RamBytes);
    }
}
