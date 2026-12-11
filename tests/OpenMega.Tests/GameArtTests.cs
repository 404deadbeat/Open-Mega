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

public class RegionTests
{
    [Theory]
    [InlineData("Zelda Majora's Mask (NZSE)", "Zelda Majora's Mask", "USA")]
    [InlineData("Zelda Majora's Mask (NZSP)", "Zelda Majora's Mask", "Europe")]
    [InlineData("Super Mario 64 (USA)", "Super Mario 64", "USA")]
    [InlineData("Mario Kart 64 (J) [!]", "Mario Kart 64", "Japan")]
    [InlineData("Wave Race 64", "Wave Race 64", null)]
    public void Library_names_give_title_and_region(string name, string title, string? region) =>
        Assert.Equal((title, region), GameArt.FromFileTitle(name));

    [Theory]
    [InlineData("SLUS-00594", "USA")]
    [InlineData("SCES_000.01", "Europe")]
    [InlineData("SLPS-01234", "Japan")]
    [InlineData("MK-81088", "USA")]
    [InlineData("T-7001H-50", "Europe")]
    [InlineData(null, null)]
    public void Disc_serials_give_the_region(string? code, string? region) => Assert.Equal(region, GameArt.DiscRegion(code));

    [Fact]
    public void Region_picks_that_regions_box()
    {
        string[] names = ["Legend of Zelda, The - Majora's Mask (Europe) (En,Fr,De,Es)", "Legend of Zelda, The - Majora's Mask (USA)"];
        Assert.Equal(names[1], GameArt.Best("Zelda Majora's Mask", "USA", names));
        Assert.Equal(names[0], GameArt.Best("Zelda Majora's Mask", "Europe", names));
        Assert.Equal(names[1], GameArt.Best("Zelda Majora's Mask", null, names)); // no region known: the US box
        Assert.Equal(names[0], GameArt.Best("Zelda Majora's Mask", "Japan", names[..1])); // only another region's: still a picture
    }
}
