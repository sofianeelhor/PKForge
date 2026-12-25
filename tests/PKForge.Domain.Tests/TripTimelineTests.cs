using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class TripTimelineTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(8, 6)]
    public void It_leaves_the_first_game_passes_every_one_and_comes_back(int legs, int members)
    {
        var time = new TripTimeline(legs, members);
        Assert.Equal(0, time.At(0).Grown);
        Assert.Equal(0, time.At(0).Place);
        var before = time.At(0);
        for (var tick = 0.5f; tick <= time.Length; tick += 0.5f)
        {
            var now = time.At(tick);
            // Nothing jumps from one frame to the next, and nothing goes backwards.
            Assert.InRange(now.Place - before.Place, 0, 0.15f);
            Assert.InRange(now.Turn - before.Turn, 0, 5);
            Assert.InRange(MathF.Abs(now.Grown - before.Grown), 0, 0.09f);
            Assert.InRange(now.Landed - before.Landed, 0, 1);
            Assert.InRange(now.Back - before.Back, 0, 0.09f);
            before = now;
        }
        Assert.Equal((legs, members, 1f), ((int)before.Place, before.Landed, before.Back));
    }

    [Fact]
    public void Each_one_is_in_its_slot_when_it_counts_as_landed()
    {
        var time = new TripTimeline(1, 5);
        for (var tick = (float)time.Landing; tick < time.Length; tick += 0.5f)
        {
            var landed = time.At(tick).Landed;
            for (var i = 0; i < landed; i++) Assert.Equal(0, time.Of(i, tick).Grown);
        }
        Assert.Equal(5, time.At(time.Arrived).Landed);
        Assert.Equal(1, time.Of(4, time.Landing).Grown);
    }

    [Fact]
    public void The_longest_trip_stays_short() =>
        Assert.InRange(new TripTimeline(8, 6).Length / (float)TripTimeline.PerSecond, 4, 7);
}
