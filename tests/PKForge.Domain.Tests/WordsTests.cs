using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class WordsTests
{
    [Theory]
    [InlineData(0, "item", "0 items")]
    [InlineData(1, "item", "1 item")]
    [InlineData(2, "item", "2 items")]
    [InlineData(1, "Pokémon", "1 Pokémon")]
    [InlineData(3, "Pokémon", "3 Pokémon")]
    [InlineData(3, "event Pokémon", "3 event Pokémon")]
    [InlineData(2, "Pokédex", "2 Pokédex")]
    [InlineData(2, "Mega", "2 Mega")]
    [InlineData(2, "Pokémon preset", "2 Pokémon presets")]
    public void ACountTakesAnSOnlyWhenItShould(int n, string one, string said) => Assert.Equal(said, Words.Count(n, one));

    [Theory]
    [InlineData(0, "0 copies")]
    [InlineData(1, "1 copy")]
    [InlineData(2, "2 copies")]
    public void APluralCanBeGiven(int n, string said) => Assert.Equal(said, Words.Count(n, "copy", "copies"));
}
