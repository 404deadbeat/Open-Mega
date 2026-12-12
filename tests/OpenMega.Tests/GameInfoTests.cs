using OpenMega.Core.Artwork;
using Xunit;

namespace OpenMega.Tests;

public class GameInfoTests
{
    [Theory]
    [InlineData("Legend of Zelda, The - Oracle of Ages (USA)", "The Legend of Zelda: Oracle of Ages")]
    [InlineData("007 - GoldenEye", "GoldenEye 007 (USA)")]
    [InlineData("Command&Conquer", "Command & Conquer (USA)")]
    [InlineData("Zelda Majora's Mask", "Zelda Majoras Mask")]
    public void Names_match_whatever_their_word_order_and_tags(string a, string b) =>
        Assert.Equal(GameDatabase.MatchKey(a), GameDatabase.MatchKey(b));

    [Fact]
    public void Different_games_do_not_match() =>
        Assert.NotEqual(GameDatabase.MatchKey("Super Mario 64"), GameDatabase.MatchKey("Super Mario 64 DS"));

    [Fact]
    public void Long_descriptions_end_on_a_whole_sentence()
    {
        var text = string.Join(" ", Enumerable.Repeat("This is a sentence about the game.", 20));
        var s = GameDescriptions.Shorten(text);
        Assert.True(s.Length <= 420);
        Assert.EndsWith(".", s);
    }
}
