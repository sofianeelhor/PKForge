using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class GiftTargetsTests
{
    private static DetectedSave Save(string game, int generation) => new("id", "a.sav", game, default, false, null, generation);

    [Theory]
    [InlineData("Pokémon Black", 5, "PGF", 5, true)]
    [InlineData("Pokémon Black", 5, "WC6", 6, false)]
    [InlineData("Pokémon Alpha Sapphire", 6, "WC6", 6, true)]
    [InlineData("Pokémon Ultra Sun", 7, "WC7", 7, true)]
    [InlineData("Pokémon Ultra Sun", 7, "WB7", 7, false)]
    [InlineData("Pokémon: Let's Go, Eevee!", 7, "WB7", 7, true)]
    [InlineData("Pokémon Sword", 8, "WC8", 8, true)]
    [InlineData("Pokémon Sword", 8, "WB8", 8, false)]
    [InlineData("Pokémon Brilliant Diamond", 8, "WB8", 8, true)]
    [InlineData("Pokémon Legends: Arceus", 8, "WA8", 8, true)]
    [InlineData("Pokémon Legends: Arceus", 8, "WC8", 8, false)]
    [InlineData("Pokémon Scarlet", 9, "WC9", 9, true)]
    [InlineData("Pokémon Legends: Z-A", 9, "WC9", 9, false)]
    [InlineData("Pokémon Legends: Z-A", 9, "WA9", 9, true)]
    public void AGiftGoesToTheGamesOfItsOwnFormat(string game, int generation, string format, int cards, bool takes) =>
        Assert.Equal(takes, GiftTargets.Takes(Save(game, generation), format, cards));

    [Theory]
    [InlineData("WC9", 9, "Scarlet and Violet")]
    [InlineData("WA9", 9, "Legends: Z-A")]
    [InlineData("WA8", 8, "Legends: Arceus")]
    [InlineData("PGF", 5, "Gen 5 games")]
    public void ACardNamesItsGamesWhenItsGenerationHasOthers(string format, int generation, string games) =>
        Assert.Equal(games, GiftTargets.GamesOf(format, generation));
}
