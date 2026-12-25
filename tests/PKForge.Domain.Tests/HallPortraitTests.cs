using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class HallPortraitTests
{
    private static PortraitBody Block(float width, float height) => new(width, height, (_, _) => true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void EveryoneStandsOnceAndLeftToRight(int count)
    {
        var team = Enumerable.Range(0, count).Select(i => Block(60 + i * 30, 70 + i * 22)).ToArray();
        var spots = HallPortrait.Compose(team, 112, 632, 70, 302);
        Assert.Equal(Enumerable.Range(0, count), spots.Select(s => s.Member).Order());
        Assert.Equal(spots.Select(s => s.X).Order(), spots.Select(s => s.X));
    }

    [Fact]
    public void ASmallOneIsNeverHiddenByTheLargeOnes()
    {
        // Two tiny ones among four giants: as they come, a giant would stand in front of one.
        PortraitBody[] team = [Block(200, 200), Block(40, 40), Block(210, 190), Block(190, 210), Block(36, 36), Block(180, 180)];
        var spots = HallPortrait.Compose(team, 112, 632, 70, 302);
        foreach (var small in spots.Where(s => s.Member is 1 or 4))
        {
            var left = small.X - team[small.Member].Width / 2;
            var covered = spots.Where(s => s.Member != small.Member && s.Lift < small.Lift
                && s.X - team[s.Member].Width / 2 <= left && s.X + team[s.Member].Width / 2 >= left + team[small.Member].Width);
            Assert.Empty(covered);
        }
    }

    [Fact]
    public void GiantsStayUnderTheTop()
    {
        var team = Enumerable.Repeat(Block(180, 225), 6).ToArray();
        foreach (var spot in HallPortrait.Compose(team, 112, 632, 70, 302))
        {
            Assert.InRange(spot.Lift, 0, 302 - 70 - 225);
            Assert.Equal(302 - spot.Lift, spot.Y);
        }
    }

    [Fact]
    public void TheTeamStaysBetweenItsSides()
    {
        var team = Enumerable.Range(0, 6).Select(i => Block(120 + i * 8, 120)).ToArray();
        foreach (var spot in HallPortrait.Compose(team, 112, 632, 70, 302))
            Assert.InRange(spot.X, 112, 632);
    }
}
