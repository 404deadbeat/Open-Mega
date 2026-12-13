using OpenMega.Core.Artwork;

namespace OpenMega.Tests;

public class DescriptionSearchTests
{
    [Theory]
    [InlineData("Pokémon Stadium", "Pokemon Stadium")]
    [InlineData("Big Bird's Hide & Speak", "Big Bird's Hide and Speak")]
    public void Accents_and_ampersands_do_not_stop_a_match(string a, string b) =>
        Assert.Equal(GameDatabase.MatchKey(a), GameDatabase.MatchKey(b));

    [Fact]
    public void Shorter_names_are_tried_after_the_full_name()
    {
        Assert.Equal(["WinBack - Covert Operations", "WinBack"], GameDescriptions.SearchNames("WinBack - Covert Operations"));
        Assert.Equal(["004 Pokemon - Crystal Version", "Pokemon - Crystal Version", "Pokemon"], GameDescriptions.SearchNames("004 Pokemon - Crystal Version"));
        Assert.Equal(["Phantasy Star Online Ver. 2", "Phantasy Star Online"], GameDescriptions.SearchNames("Phantasy Star Online Ver. 2"));
        Assert.Equal(["1942"], GameDescriptions.SearchNames("1942"));
        Assert.Equal(["007 - GoldenEye", "GoldenEye"], GameDescriptions.SearchNames("007 - GoldenEye"));
    }
}
