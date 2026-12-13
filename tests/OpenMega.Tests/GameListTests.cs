using OpenMega.Core.Artwork;

namespace OpenMega.Tests;

/// <summary>Open-Mega's own game lists, built into the app: no RetroArch needed.</summary>
public class GameListTests
{
    private const string N64 = "Nintendo - Nintendo 64.rdb";

    [Fact]
    public void Every_system_with_box_art_has_its_own_list()
    {
        foreach (var repo in GameArt.Repositories.Values)
            Assert.True(GameDatabase.HasList(repo.Replace('_', ' ')), repo);
        Assert.True(GameDatabase.HasList("Nintendo - Game Boy Color.rdb"));
        Assert.False(GameDatabase.HasList("Nobody - Nothing"));
    }

    [Theory]
    [InlineData("NFXE", "Star Fox 64")]
    [InlineData("NK4E", "Kirby 64 - The Crystal Shards")]
    [InlineData("NWDE", "WinBack - Covert Operations")]
    [InlineData("CZLE", "The Legend of Zelda - Ocarina of Time")]
    public void N64_codes_give_the_proper_name(string code, string name) =>
        Assert.Equal(name, GameDatabase.ReadableTitle(GameDatabase.NameForCode(N64, code)!));

    [Fact]
    public void An_unlisted_region_finds_the_same_game_from_another_region()
    {
        Assert.StartsWith("Star Fox 64", GameDatabase.NameForCode(N64, "NFXZ"));
        Assert.Null(GameDatabase.NameForCode(N64, "QQQZ"));
    }

    [Fact]
    public void Saved_cartridges_are_renamed_from_the_built_in_list() =>
        Assert.Equal("Star Fox 64", GameDatabase.CartridgeTitle(N64, @"C:\Games\Starfox64 (NFXE).z64", "Starfox64"));

    [Fact]
    public void Years_come_from_the_built_in_list()
    {
        var found = GameDatabase.Find("Nintendo - Super Nintendo Entertainment System.rdb", "Super Mario Kart (USA)", "Super Mario Kart");
        Assert.NotNull(found);
        Assert.Equal(1992, found!.Value.Year);
    }
}
