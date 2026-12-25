using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class NarrowLinesTests
{
    // Every letter as wide as the next.
    private static string Lines(string text, float room = 9, float wished = 9, int most = 3) =>
        string.Join('|', NarrowLines.Of(text, t => t.Length, room, wished, most));

    [Theory]
    [InlineData("Adamant", "Adamant")]
    [InlineData("Route 15", "Route 15")]
    [InlineData("Entree Forest", "Entree|Forest")]
    [InlineData("Nature Preserve", "Nature|Preserve")]
    [InlineData("2026-12-24", "2026|12-24")]
    [InlineData("Dragonspiral Tower", "Dragon-|spiral|Tower")]
    [InlineData("Intimidate", "Intimi-|date")]
    [InlineData("Regenerator", "Regenera-|tor")]
    [InlineData("Lightning Rod", "Lightning|Rod")]
    [InlineData("ポケモンコロシアムのばしょ", "ポケモンコロシアム|のばしょ")]
    public void NothingIsCutWhenItCanBeBroken(string text, string lines) => Assert.Equal(lines, Lines(text));

    [Fact]
    public void AWordAloneMayBeWiderThanALineOfSeveral()
    {
        Assert.Equal("Dragonite", Lines("Dragonite", room: 9, wished: 6));
        Assert.Equal("Sand|Stream", Lines("Sand Stream", room: 20, wished: 6));
    }

    [Fact]
    public void TheLastLineTakesWhatIsLeft() =>
        Assert.Equal("Pokémon|Day Care Couple", Lines("Pokémon Day Care Couple", most: 2));

    [Fact]
    public void NothingIsLostWhateverTheRoom()
    {
        foreach (var text in new[] { "Protosynthesis", "Mega Launcher", "WWWWWWWWWW", "Dragonspiral Tower", "Q" })
            for (var room = 1; room < 20; room++)
                Assert.Equal(text.Replace(" ", ""), Lines(text, room, room, 9).Replace("-|", "").Replace("|", "").Replace(" ", ""));
    }
}
