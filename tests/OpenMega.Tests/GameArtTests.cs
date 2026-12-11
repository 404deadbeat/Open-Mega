using OpenMega.Core.Artwork;
using Xunit;

namespace OpenMega.Tests;

public class GameArtTests
{
    private static readonly string[] N64Names =
    [
        "Legend of Zelda, The - Majora's Mask (Europe) (En,Fr,De,Es) (Rev 1) (Debug)",
        "Legend of Zelda, The - Majora's Mask (Europe) (En,Fr,De,Es)",
        "Legend of Zelda, The - Majora's Mask (USA) (Demo) (Kiosk)",
        "Legend of Zelda, The - Majora's Mask (USA) (GameCube)",
        "Legend of Zelda, The - Majora's Mask (USA) - SymbolicLink",
        "Legend of Zelda, The - Majora's Mask (USA)",
        "Legend of Zelda, The - Majora's Mask - Redux (USA)",
        "Legend of Zelda, The - Ocarina of Time (USA)",
        "1080 Snowboarding (Japan, USA) (En,Ja)",
        "Mario Kart 64 (USA)",
        "Super Mario 64 (USA)",
    ];

    [Theory]
    [InlineData("Zelda Majora's Mask", "USA", "Legend of Zelda, The - Majora's Mask (USA)")]
    [InlineData("Zelda Majora's Mask", "Europe", "Legend of Zelda, The - Majora's Mask (Europe) (En,Fr,De,Es)")]
    [InlineData("1080 Snowboarding", "USA", "1080 Snowboarding (Japan, USA) (En,Ja)")]
    [InlineData("Mario Kart 64", "USA", "Mario Kart 64 (USA)")]
    [InlineData("Super Mario 64", null, "Super Mario 64 (USA)")]
    public void Cartridge_titles_find_the_right_picture(string title, string? region, string expected) =>
        Assert.Equal(expected, GameArt.Best(title, region, N64Names));

    [Fact]
    public void Unknown_games_find_nothing() => Assert.Null(GameArt.Best("Banjo Kazooie", "USA", N64Names));

    [Theory]
    [InlineData("NZSE", "USA")]
    [InlineData("NZSJ", "Japan")]
    [InlineData("NZSP", "Europe")]
    [InlineData(null, null)]
    public void N64_game_codes_give_the_region(string? code, string? region) => Assert.Equal(region, GameArt.N64Region(code));
}
