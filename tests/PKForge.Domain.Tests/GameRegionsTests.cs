using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class GameRegionsTests
{
    [Theory]
    [InlineData("Pokémon Red", "Kanto")]
    [InlineData("Pokémon Red / Blue", "Kanto")]
    [InlineData("Pokémon Blue [INT]/Green [JP]", "Kanto")]
    [InlineData("Pokémon FireRed / LeafGreen", "Kanto")]
    [InlineData("Pokémon Let's Go, Eevee!", "Kanto")]
    [InlineData("Pokémon Crystal", "Johto")]
    [InlineData("Pokémon SoulSilver", "Johto")]
    [InlineData("Pokémon Emerald", "Hoenn")]
    [InlineData("Pokémon Alpha Sapphire", "Hoenn")]
    [InlineData("Pokémon Platinum", "Sinnoh")]
    [InlineData("Pokémon Brilliant Diamond", "Sinnoh")]
    [InlineData("Pokémon Legends: Arceus", "Hisui")]
    [InlineData("Pokémon Legends: Z-A", "Kalos")]
    [InlineData("Pokémon Black 2", "Unova")]
    [InlineData("Pokémon X", "Kalos")]
    [InlineData("Pokémon Ultra Moon", "Alola")]
    [InlineData("Pokémon Shield", "Galar")]
    [InlineData("Pokémon Violet", "Paldea")]
    [InlineData("Pokémon Unbound", "Borrius")]
    [InlineData("Pokémon Radical Red", "Kanto")]
    [InlineData("Pokémon Crystal Advance Redux", "Johto")]
    [InlineData("Pokémon Elite Redux", "Hoenn")]
    [InlineData("Pokémon Origin HeartGold", "Johto")]
    [InlineData("Pokémon Boundless Black 2", "Unova")]
    public void AGameHasItsRegion(string game, string region) => Assert.Equal(region, GameRegions.Of(game));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Generation 3")]
    [InlineData("Emerald-based ROM hack")]
    [InlineData("pokeemerald-expansion hack")]
    [InlineData("ROM hack (Crystal layout)")]
    public void ANameThatDoesNotSayHasNone(string? game) => Assert.Equal("", GameRegions.Of(game));

    [Theory]
    [InlineData(SaveLayoutFamily.UnboundCfru)]
    [InlineData(SaveLayoutFamily.Cfru)]
    [InlineData(SaveLayoutFamily.Quetzal)]
    [InlineData(SaveLayoutFamily.GsChroniclesCfru)]
    [InlineData(SaveLayoutFamily.RechargedYellow)]
    [InlineData(SaveLayoutFamily.SoulGold)]
    [InlineData(SaveLayoutFamily.FireRedExtended)]
    [InlineData(SaveLayoutFamily.CrystalAdvanceRedux)]
    [InlineData(SaveLayoutFamily.EliteRedux)]
    public void EveryHackKnownByNameIsPlaced(SaveLayoutFamily family) =>
        Assert.NotEqual("", GameRegions.Of(SaveIdentityRules.ChoicesFor(family, "").First().Label));
}
