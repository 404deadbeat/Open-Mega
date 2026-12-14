using OpenMega.Core.Emulation;

namespace OpenMega.Tests;

public class FlashCartTests
{
    // The first 64 bytes the Remix's N64 module read from a SummerCart64 (Open-Mega 1.1.9.8's log).
    private static readonly byte[] SummerCart64 = Convert.FromHexString(
        "3C0AB0003C09A400254B0FC0253D1FF08D5F0040AD3F0040254A0004154BFFFC2529000400004825240A004027ABE0500160000827BFF5600000000000000000");

    [Fact]
    public void A_SummerCart64_is_recognised()
    {
        Assert.Null(N64Rom.TryParse(SummerCart64));
        Assert.Equal("SummerCart64", N64Rom.FlashCartName(SummerCart64));
    }

    [Fact]
    public void Games_are_not_flash_carts()
    {
        var game = new byte[0x40];
        game[0] = 0x80; game[1] = 0x37; game[2] = 0x12; game[3] = 0x40;
        Assert.Null(N64Rom.FlashCartName(game));
        Assert.Null(N64Rom.FlashCartName(new byte[0x40]));
    }
}
