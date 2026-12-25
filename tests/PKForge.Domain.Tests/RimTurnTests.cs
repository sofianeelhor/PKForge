using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class RimTurnTests
{
    private static RimTurn Walk(RimTurn at, int way, int times, int count, int room)
    {
        for (var i = 0; i < times; i++) at = at.Step(way, count, room);
        return at;
    }

    [Fact]
    public void WhenAllShowTheCursorGoesRoundThem()
    {
        Assert.Equal(new RimTurn(0, 4), Walk(default, 1, 4, 5, 14));
        Assert.Equal(new RimTurn(0, 0), Walk(default, 1, 5, 5, 14));
        Assert.Equal(new RimTurn(0, 4), Walk(default, -1, 1, 5, 14));
    }

    [Fact]
    public void OneAloneStaysUnderTheCursorAndNobodyIsFine()
    {
        Assert.Equal(new RimTurn(0, 0), Walk(default, 1, 3, 1, 14));
        Assert.Equal(default, new RimTurn(4, 9).Step(1, 0, 14));
        Assert.Equal(0, RimTurn.IndexOf(3, 0));
    }

    [Fact]
    public void PastWhatShowsTheRingTurnsAndThreeStayInSightAhead()
    {
        Assert.Equal(new RimTurn(0, 10), Walk(default, 1, 10, 40, 14));
        Assert.Equal(new RimTurn(1, 11), Walk(default, 1, 11, 40, 14));
        // Back up: the cursor crosses what shows first.
        Assert.Equal(new RimTurn(1, 4), Walk(new RimTurn(1, 11), -1, 7, 40, 14));
        Assert.Equal(new RimTurn(0, 3), Walk(new RimTurn(1, 11), -1, 8, 40, 14));
    }

    [Fact]
    public void ARoundComesBackToTheFirstAndKeepsTheCursorInSight()
    {
        var at = default(RimTurn);
        for (var i = 1; i <= 200; i++)
        {
            at = at.Step(1, 40, 14);
            Assert.Equal(i % 40, at.Index(40));
            Assert.InRange(at.Place - at.Top, 0, 13);
        }
        for (var i = 1; i <= 300; i++)
        {
            at = at.Step(-1, 40, 14);
            Assert.InRange(at.Place - at.Top, 0, 13);
        }
        Assert.Equal(RimTurn.IndexOf(200 - 300, 40), at.Index(40));
    }

    [Fact]
    public void GoingToOneInSightDoesNotTurnTheRing()
    {
        Assert.Equal(new RimTurn(0, 9), default(RimTurn).To(9, 40, 14));
        // The first ones show again after the last.
        Assert.Equal(new RimTurn(30, 42), new RimTurn(30, 33).To(2, 40, 14));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(39)]
    [InlineData(25)]
    public void GoingToOneOutOfSightTakesTheShortWay(int index)
    {
        var at = new RimTurn(0, 2).To(index, 40, 14);
        Assert.Equal(index, at.Index(40));
        Assert.InRange(at.Place - at.Top, 3, 10);
        Assert.InRange(Math.Abs(at.Place - 2), 0, 20);
    }

    [Fact]
    public void WithLessRoomTheCursorStaysInSight()
    {
        Assert.Equal(new RimTurn(7, 20), new RimTurn(0, 20).In(40, 14));
        Assert.Equal(new RimTurn(0, 20), new RimTurn(0, 20).In(40, 29));
        Assert.Equal(new RimTurn(0, 1), new RimTurn(38, 41).In(40, 40));
    }

    [Fact]
    public void AFingerTurnsWhatShowsAndTheCursorGoesAlong()
    {
        Assert.Equal(new RimTurn(5, 5), new RimTurn(0, 2).Turned(5, 40, 14));
        Assert.Equal(new RimTurn(-3, 2), new RimTurn(0, 2).Turned(-3, 40, 14));
        Assert.Equal(new RimTurn(0, 2), new RimTurn(0, 2).Turned(5, 10, 14));
    }
}
