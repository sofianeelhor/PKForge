using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Three to six side by side: who is first on a row, who shares a place, who can't be ranked at all.</summary>
public sealed class MonLineupTests
{
    private static MonSummary Hp(int hp) => MonComparisonTests.Mon(ivs: [hp, 0, 0, 0, 0, 0]);
    private static LineupRow Row(params MonSummary[] mons) => MonLineup.Build(mons)[ComparePage.IVs].Numbers[0];

    [Theory]
    [InlineData(3, new[] { 1, 2, 0 })]
    [InlineData(4, new[] { 1, 2, 0, 3 })]
    [InlineData(5, new[] { 2, 3, 1, 4, 0 })]
    [InlineData(6, new[] { 2, 3, 1, 4, 0, 5 })]
    public void TheBestSitsOnTopAndTheNextOnesRightThenLeft(int count, int[] seats) => Assert.Equal(seats, MonLineup.Seats(count));

    [Fact]
    public void EqualsShareAPlaceAndKeepTheirOrder()
    {
        var row = Row(Hp(20), Hp(31), Hp(31), Hp(4));
        Assert.Equal([3, 1, 1, 4], row.Places);
        Assert.Equal([1, 2, 0, 3], row.Order);
        Assert.Equal(["3rd", "1st", "1st", "4th"], Enumerable.Range(0, 4).Select(row.Rank));
        Assert.Equal([false, true, true, false], Enumerable.Range(0, 4).Select(row.Best));
        Assert.Equal((1f, 0f), (row.Length(1), row.Length(3)));
        Assert.Equal(16 / 27f, row.Length(0), 3);
    }

    [Fact]
    public void WhenAllAreEqualNobodyIsFirst()
    {
        var row = Row(Hp(31), Hp(31), Hp(31));
        Assert.True(row.Even);
        Assert.All(Enumerable.Range(0, 3), i =>
        {
            Assert.False(row.Best(i));
            Assert.Null(row.Rank(i));
            Assert.Equal(0.55f, row.Length(i));
        });
    }

    [Fact]
    public void AMissingValueComesLastWithoutAPlace()
    {
        var row = MonLineup.Build([MonComparisonTests.Mon(stats: []), MonComparisonTests.Mon(), MonComparisonTests.Mon(stats: [200, 1, 1, 1, 1, 1])])[ComparePage.Stats].Numbers[0];
        Assert.Equal([0, 2, 1], row.Places);
        Assert.Equal([2, 1, 0], row.Order);
        Assert.Null(row.Values[0]);
        Assert.Null(row.Rank(0));
        Assert.Equal(0, row.Length(0));
        Assert.Null(row.Top(0));
    }

    [Fact]
    public void AnotherScaleIsNotRankedWithTheRest()
    {
        var old = MonComparisonTests.Mon(generation: 2, caps: new TrainingCaps(15, 65535), ivs: [15, 15, 15, 15, 15, 15]);
        var page = MonLineup.Build([old, Hp(31), Hp(2)])[ComparePage.IVs];
        Assert.False(page.OneScale);
        Assert.Equal([0, 1, 2], page.Numbers[0].Places);
        Assert.Equal(1f, page.Numbers[0].Fraction(0)); // full, by its own measure
        Assert.Equal("IVs", page.Title);
        // Most of them count that way: they are the ones that are ranked.
        Assert.Equal([1, 1, 0], MonLineup.Build([old, old, Hp(31)])[ComparePage.IVs].Numbers[0].Places);
        // Alone in its scale it is first of nobody.
        Assert.True(MonLineup.Build([old, old, Hp(31)])[ComparePage.IVs].Numbers[0].Even);
        Assert.Equal("DVs", MonLineup.Build([old, old, old])[ComparePage.IVs].Title);
    }

    [Fact]
    public void TotalsAreRankedToo()
    {
        var total = MonLineup.Build([Hp(3), MonComparisonTests.Mon(ivs: [1, 1, 1, 1, 1, 1]), Hp(1)])[ComparePage.IVs].Numbers[6];
        Assert.True(total.IsTotal);
        Assert.Equal([2, 1, 3], total.Places);
        Assert.Equal([186, 186, 186], total.Fulls);
    }

    [Fact]
    public void StatsAtOneLevel()
    {
        var line = MonLineup.Build([Hp(1), Hp(2), Hp(3)], new CompareLevel(48, [[1, 1, 1, 1, 1, 1], [9, 1, 1, 1, 1, 1], [5, 1, 1, 1, 1, 1]]));
        Assert.Equal(48, line.StatsLevel);
        Assert.Equal([3, 1, 2], line[ComparePage.Stats].Numbers[0].Places);
        Assert.Null(MonLineup.Build([Hp(1), Hp(2), MonComparisonTests.Mon(level: 3)]).StatsLevel);
        Assert.Equal(50, MonLineup.Build([Hp(1), Hp(2), Hp(3)]).StatsLevel);
    }

    [Fact]
    public void WordsAreNotRankedButShared()
    {
        var line = MonLineup.Build([MonComparisonTests.Mon(nature: "Jolly"), MonComparisonTests.Mon(nature: "Adamant"), MonComparisonTests.Mon(nature: "Jolly"),
            MonComparisonTests.Mon(generation: 2, nature: null, natureId: null)]);
        var nature = line[ComparePage.Profile].Words[0];
        Assert.Equal("Nature", nature.Label);
        Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(i => nature.Same(i, 0)));
        Assert.Equal("2 are Jolly", line.Shared(ComparePage.Profile, 0, 0));
        Assert.Equal("the only Adamant one", line.Shared(ComparePage.Profile, 0, 1));
        Assert.Equal("", line.Shared(ComparePage.Profile, 0, 3)); // its game keeps none
        Assert.True(nature.Same(3, 3));
        Assert.False(nature.Same(0, 3));
    }

    [Fact]
    public void WhoKnowsAMove()
    {
        var line = MonLineup.Build([MonComparisonTests.Mon(moves: [89, 200]), MonComparisonTests.Mon(moves: [89]), MonComparisonTests.Mon(moves: [1, 2, 3, 4])]);
        Assert.Equal([true, true, false], Enumerable.Range(0, 3).Select(i => line.Knows(i, line.Mons[0].Moves[0])));
        Assert.Equal("2 know Move89", line.Shared(ComparePage.Moves, 0, 0));
        Assert.Equal("only one with Move200", line.Shared(ComparePage.Moves, 1, 0));
        Assert.Equal("", line.Shared(ComparePage.Moves, 3, 1));
    }

    [Fact]
    public void NamedForOneSpeciesOrForAll()
    {
        var pikachu = MonComparisonTests.Mon() with { Species = 25, SpeciesName = "Pikachu" };
        Assert.Equal("3 Garchomp", MonLineup.Build([Hp(1), Hp(2), Hp(3)]).Named);
        Assert.Equal("3 Pokémon", MonLineup.Build([Hp(1), pikachu, Hp(3)]).Named);
        Assert.Equal("3 Pokémon", MonLineup.Build([Hp(1), Hp(2) with { IsEgg = true }, Hp(3)]).Named); // an egg doesn't tell
    }

    [Fact]
    public void SpeciesAndBaseAreThereWhenTheyDiffer()
    {
        var alike = MonLineup.Build([Hp(1), Hp(2), Hp(3)]);
        Assert.DoesNotContain(ComparePage.Base, alike.Pages);
        Assert.DoesNotContain(alike[ComparePage.Profile].Words, w => w.Label == "Species");
        var raichu = MonComparisonTests.Mon() with { Species = 26, SpeciesName = "Raichu", Form = 1, FormName = "Alola", BaseStats = [60, 85, 50, 95, 85, 110] };
        var mixed = MonLineup.Build([Hp(1), raichu, Hp(3) with { IsEgg = true }]);
        Assert.Contains(ComparePage.Base, mixed.Pages);
        Assert.Equal(["Garchomp", "Raichu, Alola", MonComparison.Missing], mixed[ComparePage.Profile].Words.Single(w => w.Label == "Species").Values);
        Assert.Equal([1, 2, 0], mixed[ComparePage.Base].Numbers[0].Places);
    }
}
