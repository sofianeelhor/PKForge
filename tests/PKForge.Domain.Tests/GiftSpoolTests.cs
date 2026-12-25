using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class GiftSpoolTests
{
    [Fact]
    public void EveryGroupStartsATurnWithItsLabelAndEndsOnACut()
    {
        var turns = GiftSpool.Wind([new("2013", 0, 10), new("2012", 10, 8), new("2011", 18, 1)], 19, places: 9);

        Assert.Equal(
        [
            new GiftPass(0, true, false, 0, 8), new GiftPass(0, false, true, 8, 2),
            new GiftPass(1, true, true, 10, 8),
            new GiftPass(2, true, true, 18, 1),
        ], turns);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(520)]
    public void EveryGiftIsOnExactlyOneTurn(int count)
    {
        var turns = GiftSpool.Wind([], count, places: 9);

        Assert.Equal(count, turns.Sum(t => t.Count));
        for (var i = 0; i < count; i++)
        {
            var turn = turns[GiftSpool.PassOf(turns, i)];
            Assert.InRange(i, turn.Start, turn.Start + turn.Count - 1);
        }
    }

    [Fact]
    public void NothingWindsNothing() => Assert.Empty(GiftSpool.Wind([], 0, places: 9));

    [Fact]
    public void AnEndlessRibbonGoesOnPastItsEndsAndAShortOneDoesNot()
    {
        Assert.Equal(1, GiftSpool.Turns(from: 19, to: 0, direction: 1, passes: 20));
        Assert.Equal(-1, GiftSpool.Turns(from: 0, to: 19, direction: -1, passes: 20));
        Assert.Equal(5, GiftSpool.Turns(from: 2, to: 7, direction: 1, passes: 20));
        Assert.Equal(-3, GiftSpool.Turns(from: 3, to: 0, direction: 1, passes: 4));
    }
}
