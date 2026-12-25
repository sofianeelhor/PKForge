using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class BirthTimelineTests
{
    private static readonly HashSet<BirthChoice> Nothing = [];

    [Fact]
    public void Old_games_only_decide_what_they_have()
    {
        Assert.Equal([BirthChoice.Level, BirthChoice.Ivs, BirthChoice.Moves], BirthStep.For(1, Nothing).Select(s => s.Choice));
        Assert.Equal([BirthChoice.Level, BirthChoice.Item, BirthChoice.Ivs, BirthChoice.Moves], BirthStep.For(2, new HashSet<BirthChoice> { BirthChoice.Item }).Select(s => s.Choice));
        Assert.Equal([BirthChoice.Level, BirthChoice.Nature, BirthChoice.Ability, BirthChoice.Ball, BirthChoice.Ivs, BirthChoice.Ribbons], BirthStep.For(5, Nothing).Select(s => s.Choice));
    }

    [Fact]
    public void What_the_player_set_is_marked_and_asked_moves_are_told()
    {
        var steps = BirthStep.For(4, new HashSet<BirthChoice> { BirthChoice.Level, BirthChoice.Moves });
        Assert.Equal(7, steps.Count);
        Assert.Equal([BirthChoice.Level, BirthChoice.Moves], steps.Where(s => s.Set).Select(s => s.Choice));
    }

    [Fact]
    public void A_choice_left_to_draw_is_drawn_until_the_answer_comes()
    {
        var time = new BirthTimeline(BirthStep.For(5, Nothing));
        foreach (var tick in new[] { 40f, 400f, 4000f })
        {
            var m = time.At(tick);
            Assert.Equal((0, 0, false, 0f), (m.Decided, m.Telling, m.Told, m.Real));
            Assert.Equal((1f, 1f, 0f, 0f, 0f), (m.In, m.Lit, m.Out, m.Ground, m.Landing));
            Assert.Null(m.Voice);
        }
        time.Known(4000.4f);
        Assert.Equal(4005, time.Locks[0]);
        Assert.Equal(1, time.At(4005).Decided);
    }

    [Fact]
    public void What_the_player_set_goes_by_before_the_answer()
    {
        var time = new BirthTimeline([new(BirthChoice.Level, true), new(BirthChoice.Nature, true), new(BirthChoice.Ball, false)]);
        Assert.Equal(2, time.At(500).Decided);
        Assert.Equal((2, false), (time.At(500).Telling, time.At(500).Told));
        Assert.Equal(2f, time.At(500).Wheel, 3);
    }

    [Fact]
    public void With_everything_set_the_last_one_waits()
    {
        var time = new BirthTimeline([new(BirthChoice.Level, true), new(BirthChoice.Moves, true)]);
        var m = time.At(900);
        Assert.Equal((1, 1, true), (m.Decided, m.Telling, m.Told));
        Assert.True(time.Waiting);
        time.Known(900);
        Assert.Equal(2, time.At(910).Decided);
    }

    [Fact]
    public void An_early_answer_keeps_the_usual_pace()
    {
        var time = new BirthTimeline(BirthStep.For(5, Nothing));
        time.Known(6);
        Assert.Equal([32, 45, 58, 71, 84, 97], time.Locks);
        Assert.Equal((103f, 115f, 127f, 139f, 167f), (time.Full, time.Wall, time.Land, time.Home, time.Length));
        var end = time.At(time.Home);
        Assert.Equal((6, 1f, 1f, 1f, 0f, -1), (end.Decided, end.Real, end.Ground, end.Landing, end.Lit, end.Telling));
        Assert.Equal(1f, end.Rise, 3);
    }

    [Fact]
    public void It_gains_its_colours_step_by_step_and_never_loses_them()
    {
        var time = new BirthTimeline(BirthStep.For(3, new HashSet<BirthChoice> { BirthChoice.Nature }));
        time.Known(50);
        var before = 0f;
        for (var tick = 0f; tick <= time.Length; tick += 0.5f)
        {
            var real = time.At(tick).Real;
            Assert.InRange(real, before, 1);
            before = real;
        }
        Assert.Equal(1, before);
    }

    [Fact]
    public void Refused_it_goes_back_to_what_stops_it_and_the_window_returns()
    {
        var time = new BirthTimeline(BirthStep.For(5, new HashSet<BirthChoice> { BirthChoice.Level }));
        time.Refuse(60.2f, 0);
        Assert.Equal(61, time.Stop);
        Assert.Equal(1f, time.At(60).Wheel, 3);
        var there = time.At(time.Stop + 8);
        Assert.Equal((0, true, 0f), (there.Telling, there.Refused, there.Wheel));
        Assert.Equal(0f, there.Real, 3);
        var end = time.At(time.Length);
        Assert.Equal((0f, 1f, 0f), (end.Page, end.Going, end.Lit));
        time.Known(200);
        Assert.False(time.IsKnown);
    }

    [Fact]
    public void Refused_for_no_choice_alone_points_at_none()
    {
        var time = new BirthTimeline(BirthStep.For(5, Nothing));
        time.Refuse(2, -1);
        Assert.True(time.Stop >= BirthTimeline.Begin + 12);
        for (var tick = time.Stop; tick < time.Length; tick++) Assert.False(time.At(tick).Refused);
    }

    [Fact]
    public void No_moment_is_ever_out_of_its_bounds()
    {
        foreach (var refused in new[] { false, true })
        {
            var time = new BirthTimeline(BirthStep.For(1, Nothing));
            for (var tick = 0f; tick < 80; tick++) Check(time.At(tick));
            if (refused) time.Refuse(80, 1); else time.Known(80);
            for (var tick = 80f; tick < time.Length + 5; tick += 0.25f) Check(time.At(tick));
        }

        static void Check(BirthMoment m)
        {
            foreach (var share in new[] { m.Real, m.In, m.Out, m.Lit, m.Page, m.Light, m.Travel, m.Ground, m.Landing, m.Going, m.Rise }) Assert.InRange(share, 0, 1);
            Assert.InRange(m.Wheel, 0, 2);
            Assert.InRange(m.Telling, -1, 2);
        }
    }
}
