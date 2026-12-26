using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class VersionRouteTests
{
    [Theory]
    [InlineData("Pokémon Elite Redux", 3, "emerald")]
    [InlineData("Radical Red", 3, "emerald")]
    [InlineData("Soul Gold", 3, "emerald")]
    [InlineData("Crystal Advance", 3, "emerald")]
    [InlineData("Pokémon Red", 1, "rb")]
    [InlineData("Pokémon Red", 7, "rb")] // a Virtual Console one, moved up
    [InlineData("Pokémon FireRed", 3, "frlg")]
    [InlineData("Pokémon HeartGold", 4, "hgss")]
    public void AHackIsNotTheOldGameItsNameHolds(string source, int generation, string game) =>
        Assert.Equal(game, VersionSprites.Own(source, generation)!.Key);

    [Theory]
    [InlineData(925, 0, "10257")] // the family of three
    [InlineData(925, 1, "925")] // the family of four
    [InlineData(585, 0, "585")] // a first form with only a named file elsewhere keeps the species' own
    [InlineData(6, 0, "6")]
    public void AFirstFormWithItsOwnPictureIsNotShownAsAnother(int species, int form, string stem) =>
        Assert.Equal(stem, VersionSprites.Stem(new SpriteLook(species, form, false, new SpriteTraits())));

    private static string Keys(string from, string to) =>
        string.Join(" ", VersionSprites.Route(VersionSprites.ByKey(from)!, VersionSprites.ByKey(to)!).Select(g => g.Key));

    [Theory]
    [InlineData("yellow", "bw", "yellow gold rs pt bw")]
    [InlineData("bw", "yellow", "bw pt rs gold yellow")]
    [InlineData("pt", "bw", "pt bw")]
    [InlineData("rb", "sv", "rb gold rs pt bw xy usum swsh sv")]
    public void One_game_per_generation_stands_between_the_two(string from, string to, string route) =>
        Assert.Equal(route, Keys(from, to));

    [Theory]
    [InlineData("dp", "hgss")]
    [InlineData("pt", "pt")]
    public void Two_games_of_one_generation_have_nothing_between_them(string from, string to) =>
        Assert.Equal($"{from} {to}", Keys(from, to));

    [Fact]
    public void Every_pair_starts_and_ends_at_its_own_games_and_never_skips_a_generation()
    {
        foreach (var from in VersionSprites.Games)
            foreach (var to in VersionSprites.Games)
            {
                var route = VersionSprites.Route(from, to);
                Assert.Same(from, route[0]);
                Assert.Same(to, route[^1]);
                for (var i = 1; i < route.Count; i++)
                    Assert.True(Math.Abs(route[i].Generation - route[i - 1].Generation) <= 1);
            }
    }
}
