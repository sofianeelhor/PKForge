using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class FingerGestureTests
{
    private const float Slop = 10f;
    private readonly FingerGesture _finger = new();

    private FingerResult Run(params (FingerPhase Phase, float X, float Y)[] path)
    {
        var result = FingerResult.None;
        foreach (var (phase, x, y) in path) result = _finger.Handle(1, phase, x, y, Slop);
        return result;
    }

    [Fact]
    public void AStillFingerIsATapWhereItWentDown()
    {
        Assert.Equal(FingerResult.Tap, Run((FingerPhase.Down, 100, 100), (FingerPhase.Move, 104, 103), (FingerPhase.Up, 106, 104)));
        Assert.Equal((100f, 100f), _finger.Start);
    }

    [Theory]
    [InlineData(-60, 5, FingerResult.SwipeLeft)]
    [InlineData(60, -5, FingerResult.SwipeRight)]
    [InlineData(5, -60, FingerResult.SwipeUp)]
    [InlineData(-5, 60, FingerResult.SwipeDown)]
    [InlineData(50, 45, FingerResult.Lifted)] // neither way clearly
    [InlineData(25, 0, FingerResult.Lifted)]  // too far for a tap, too short for a swipe
    public void AMovingFingerIsNeverATap(float dx, float dy, FingerResult expected) =>
        Assert.Equal(expected, Run((FingerPhase.Down, 200, 200), (FingerPhase.Move, 200 + dx / 2, 200 + dy / 2), (FingerPhase.Up, 200 + dx, 200 + dy)));

    [Fact]
    public void AMoveNeverHeardStillMakesTheReleaseNoTap() =>
        Assert.Equal(FingerResult.SwipeRight, Run((FingerPhase.Down, 100, 100), (FingerPhase.Up, 180, 100)));

    [Fact]
    public void AFingerThatWentAwayAndCameBackIsNotATap() =>
        Assert.Equal(FingerResult.Lifted, Run((FingerPhase.Down, 100, 100), (FingerPhase.Move, 180, 100), (FingerPhase.Up, 101, 100)));

    [Fact]
    public void ADragStartsWithoutTheSlopAndMissesNothingAfterIt()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        Assert.Equal(FingerResult.None, _finger.Handle(1, FingerPhase.Move, 100, 108, Slop));
        Assert.True(_finger.Pressing);
        Assert.Equal(FingerResult.Drag, _finger.Handle(1, FingerPhase.Move, 100, 112, Slop));
        Assert.Equal(2f, _finger.Delta.Y, 3);
        Assert.False(_finger.Pressing);
        _finger.Handle(1, FingerPhase.Move, 100, 130, Slop);
        Assert.Equal(18f, _finger.Delta.Y, 3);
        // Back inside the slop, it is still the drag.
        Assert.Equal(FingerResult.Drag, _finger.Handle(1, FingerPhase.Move, 100, 101, Slop));
        Assert.Equal(-29f, _finger.Delta.Y, 3);
    }

    [Fact]
    public void ATouchTakenBackBySystemIsCalledOff()
    {
        Assert.Equal(FingerResult.Cancelled, Run((FingerPhase.Down, 100, 100), (FingerPhase.Cancel, 100, 100)));
        Assert.False(_finger.Pressing);
        // Its release, if one still comes, belongs to nothing.
        Assert.Equal(FingerResult.None, Run((FingerPhase.Up, 100, 100)));
        Assert.Equal(FingerResult.Cancelled, Run((FingerPhase.Down, 100, 100), (FingerPhase.Move, 180, 100), (FingerPhase.Cancel, 180, 100)));
    }

    [Fact]
    public void ACancelNamedAfterAnotherFingerCallsOffTheTouch()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        Assert.Equal(FingerResult.Cancelled, _finger.Handle(2, FingerPhase.Cancel, 500, 300, Slop));
        Assert.Equal(FingerResult.None, _finger.Handle(1, FingerPhase.Up, 100, 100, Slop));
    }

    [Fact]
    public void ASecondFingerNeitherEndsNorRestartsTheFirst()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        Assert.Equal(FingerResult.None, _finger.Handle(2, FingerPhase.Down, 500, 300, Slop));
        Assert.Equal(FingerResult.None, _finger.Handle(2, FingerPhase.Move, 700, 300, Slop));
        Assert.Equal(FingerResult.None, _finger.Handle(2, FingerPhase.Up, 700, 300, Slop));
        Assert.True(_finger.Pressing);
        Assert.Equal(1, _finger.Finger);
        Assert.Equal(FingerResult.Tap, _finger.Handle(1, FingerPhase.Up, 102, 101, Slop));
        Assert.Equal((100f, 100f), _finger.Start);
    }

    [Fact]
    public void ATouchWhoseEndWasNeverHeardIsCalledOffByTheNextOne()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        _finger.Handle(1, FingerPhase.Move, 200, 100, Slop);
        Assert.Equal(FingerResult.Cancelled, _finger.Handle(0, FingerPhase.Down, 500, 300, Slop));
        Assert.Equal(FingerResult.None, _finger.Handle(0, FingerPhase.Up, 500, 300, Slop));
        // The one after is heard again, and one that restarts the same finger too.
        _finger.Handle(0, FingerPhase.Down, 500, 300, Slop);
        _finger.Handle(0, FingerPhase.Move, 600, 300, Slop);
        Assert.Equal(FingerResult.Cancelled, _finger.Handle(0, FingerPhase.Down, 40, 40, Slop));
        Assert.Equal(FingerResult.Tap, _finger.Handle(0, FingerPhase.Up, 40, 40, Slop));
    }

    [Fact]
    public void ALongHoldIsNoTapAndCanBeDragged()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        Assert.True(_finger.Hold());
        Assert.False(_finger.Pressing);
        Assert.Equal(FingerResult.Lifted, _finger.Handle(1, FingerPhase.Up, 100, 100, Slop));
        Assert.False(_finger.Moved);

        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        Assert.True(_finger.Hold());
        Assert.Equal(FingerResult.Drag, _finger.Handle(1, FingerPhase.Move, 200, 100, Slop));
        // What is carried is set down, never swiped away.
        Assert.Equal(FingerResult.Lifted, _finger.Handle(1, FingerPhase.Up, 200, 100, Slop));
        Assert.True(_finger.Moved);
    }

    [Fact]
    public void AFingerThatMovedOrLiftedIsNoLongHold()
    {
        Assert.False(_finger.Hold());
        Run((FingerPhase.Down, 100, 100), (FingerPhase.Move, 130, 100));
        Assert.False(_finger.Hold());
        Run((FingerPhase.Up, 130, 100));
        Assert.False(_finger.Hold());
    }

    [Fact]
    public void AnActionDuringTheHoldSwallowsTheRelease()
    {
        _finger.Handle(1, FingerPhase.Down, 100, 100, Slop);
        _finger.Drop();
        Assert.Equal(FingerResult.None, _finger.Handle(1, FingerPhase.Up, 100, 100, Slop));
    }

    [Fact]
    public void TheSpeedIsTheOneOfTheLastMoment()
    {
        _finger.Handle(1, FingerPhase.Down, 0, 0, Slop, 0);
        for (var ms = 10; ms <= 200; ms += 10) _finger.Handle(1, FingerPhase.Move, 2 * ms, 0, Slop, ms);
        Assert.Equal(FingerResult.SwipeRight, _finger.Handle(1, FingerPhase.Up, 400, 0, Slop, 205));
        Assert.Equal(2f, _finger.Speed.X, 3);

        _finger.Handle(1, FingerPhase.Down, 0, 0, Slop, 1000);
        _finger.Handle(1, FingerPhase.Move, 300, 0, Slop, 1050);
        // It rested before it lifted.
        Assert.Equal(FingerResult.SwipeRight, _finger.Handle(1, FingerPhase.Up, 300, 0, Slop, 1400));
        Assert.Equal(0f, _finger.Speed.X);
    }

    [Fact]
    public void AFingerComingBackAsItLiftsDoesNotSwipe()
    {
        _finger.Handle(1, FingerPhase.Down, 0, 0, Slop, 0);
        _finger.Handle(1, FingerPhase.Move, 300, 0, Slop, 200);
        for (var ms = 210; ms <= 320; ms += 10) _finger.Handle(1, FingerPhase.Move, 300 - (ms - 200), 0, Slop, ms);
        Assert.Equal(FingerResult.Lifted, _finger.Handle(1, FingerPhase.Up, 180, 0, Slop, 321));
    }
}
