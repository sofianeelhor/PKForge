using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>Counting with PKForge closed: when the step service runs, how its batches are counted,
/// how rarely it writes, and when its notification changes.</summary>
public sealed class WalkerBackgroundTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private static WalkerState Walking(int course = 0) =>
        WalkerRules.Start(new WalkerState(), WalkerCourses.All[course], "bank:x", "Dragonite", 149, 0, false, "fp",
            [ParkType.Dragon, ParkType.Flying], 42, Noon);

    [Fact]
    public void The_service_runs_only_for_a_walk_that_can_count_with_the_setting_on()
    {
        var walk = Walking();
        var on = new WalkerBackgroundSettings();
        Assert.True(on.CountWhenClosed); // on by default
        Assert.True(WalkerBackground.ShouldRun(walk, on, WalkerStepSource.Pedometer));
        Assert.False(WalkerBackground.ShouldRun(new WalkerState(), on, WalkerStepSource.Pedometer));
        Assert.False(WalkerBackground.ShouldRun(walk, on, WalkerStepSource.NoSensor));
        Assert.False(WalkerBackground.ShouldRun(walk, on, WalkerStepSource.NeedsPermission));
        Assert.False(WalkerBackground.ShouldRun(walk, on with { CountWhenClosed = false }, WalkerStepSource.Pedometer));
        var home = new WalkerPendingHome("k", walk.Walk!, new WalkerHomecoming(0, 0, 0, [], []), [], []);
        Assert.False(WalkerBackground.ShouldRun(walk with { Homecoming = home }, on, WalkerStepSource.Pedometer));
    }

    [Fact]
    public void Stop_counting_holds_for_that_walk_only()
    {
        var walk = Walking();
        var stopped = new WalkerBackgroundSettings(StoppedFor: walk.Walk!.Started);
        Assert.True(stopped.StoppedForWalk(walk));
        Assert.False(WalkerBackground.ShouldRun(walk, stopped, WalkerStepSource.Pedometer));
        // The next walk starts at another moment: the setting applies again.
        var next = WalkerRules.Start(new WalkerState(), WalkerCourses.All[1], "bank:y", "Pikachu", 25, 0, false, null,
            [ParkType.Electric], 7, Noon.AddHours(3));
        Assert.False(stopped.StoppedForWalk(next));
        Assert.True(WalkerBackground.ShouldRun(next, stopped, WalkerStepSource.Pedometer));
    }

    [Fact]
    public void A_lower_reading_in_a_batch_is_a_replay_and_never_a_reboot()
    {
        Assert.Equal(5000, WalkerBackground.Latest(null, 5000));
        Assert.Equal(5200, WalkerBackground.Latest(5000, 5200));
        // Android replays an old value on registration: the highest stays.
        Assert.Equal(5200, WalkerBackground.Latest(5200, 4900));
        var state = WalkerRules.Count(Walking(), 5200);
        Assert.Same(state, WalkerRules.Count(state, WalkerBackground.Latest(5200, 4900)));
    }

    [Fact]
    public void The_walk_file_is_written_at_most_once_a_minute_or_every_500_steps()
    {
        Assert.True(WalkerBackground.ShouldPersist(null, null, 100, Noon));
        Assert.False(WalkerBackground.ShouldPersist(100, Noon, 100, Noon.AddHours(1)));    // nothing new
        Assert.False(WalkerBackground.ShouldPersist(100, Noon, 300, Noon.AddSeconds(30))); // too soon
        Assert.True(WalkerBackground.ShouldPersist(100, Noon, 300, Noon.AddMinutes(1)));   // a minute on
        Assert.True(WalkerBackground.ShouldPersist(100, Noon, 600, Noon.AddSeconds(5)));   // 500 steps on
    }

    /// <summary>
    /// The service as it runs: batches of readings arrive (each event the counter's running total),
    /// the highest is kept, the file is written when the rules say so, and once more when it stops.
    /// </summary>
    private static (WalkerState State, int Writes) Service(WalkerState file, IEnumerable<(TimeSpan At, long[] Batch)> batches, long? boot = null)
    {
        long? latest = null, written = null;
        DateTimeOffset? writtenAt = null;
        var writes = 0;
        foreach (var (at, batch) in batches)
        {
            foreach (var reading in batch) latest = WalkerBackground.Latest(latest, reading);
            if (latest is not { } now || !WalkerBackground.ShouldPersist(written, writtenAt, now, Noon + at)) continue;
            file = WalkerRules.Count(file, now, boot);
            (written, writtenAt) = (now, Noon + at);
            writes++;
        }
        if (latest is { } last && last != written)
        {
            file = WalkerRules.Count(file, last, boot);
            writes++;
        }
        return (file, writes);
    }

    [Fact]
    public void Batches_count_every_step_once_whatever_the_writes()
    {
        var start = WalkerRules.Count(Walking(), 10_000);
        // An hour's walk: a batch every 5 minutes, 100 events of 5 steps each.
        var batches = Enumerable.Range(1, 12).Select(b => (TimeSpan.FromMinutes(5 * b),
            Enumerable.Range(1, 100).Select(e => 10_000L + (b - 1) * 500 + e * 5).ToArray())).ToList();
        var (state, writes) = Service(start, batches);
        Assert.Equal(6000, state.Walk!.Steps);
        Assert.Equal(300, state.Watts);
        Assert.Equal(16_000, state.SensorLast);
        Assert.Equal(12, writes); // once per batch, never once per event
        // The same readings counted one by one give the same walk.
        var oneByOne = batches.SelectMany(b => b.Item2).Aggregate(start, (s, r) => WalkerRules.Count(s, r));
        Assert.Equal(oneByOne.Walk!.Steps, state.Walk.Steps);
        Assert.Equal(oneByOne.Watts, state.Watts);
        Assert.Equal(oneByOne.StepRemainder, state.StepRemainder);
    }

    [Fact]
    public void Quick_batches_are_written_once_a_minute_and_the_rest_when_the_service_stops()
    {
        var start = WalkerRules.Count(Walking(), 0);
        // A batch every 10 seconds for a minute and a half, 20 steps each.
        var batches = Enumerable.Range(1, 9).Select(b => (TimeSpan.FromSeconds(10 * b), new[] { 20L * b })).ToList();
        var (state, writes) = Service(start, batches);
        Assert.Equal(180, state.Walk!.Steps);
        Assert.Equal(3, writes); // the first, a minute later, and the rest on the way out
    }

    [Fact]
    public void A_replayed_value_at_registration_adds_nothing()
    {
        var start = WalkerRules.Count(Walking(), 20_000);
        var (state, _) = Service(start, [(TimeSpan.Zero, [20_000]), (TimeSpan.FromMinutes(5), [19_500, 20_100, 20_300])]);
        // 19,500 was replayed from before the walk: taken as is, it would look like a reboot.
        Assert.Equal(300, state.Walk!.Steps);
    }

    [Fact]
    public void A_reboot_while_walking_counts_the_steps_since_and_keeps_the_rest()
    {
        // The service wrote 20,300 (boot 1) before the phone restarted; after the boot (2) it starts again.
        var start = WalkerRules.Count(WalkerRules.Count(Walking(), 20_000, 1), 20_300, 1);
        var (state, _) = Service(start, [(TimeSpan.FromMinutes(5), [40, 90])], boot: 2);
        Assert.Equal(390, state.Walk!.Steps);
        Assert.Equal(90, state.SensorLast);
        Assert.Equal(2, state.SensorBoot);
        // In the same boot those low readings would be stale replays: nothing added.
        var (same, _) = Service(start, [(TimeSpan.FromMinutes(5), [40, 90])], boot: 1);
        Assert.Equal(300, same.Walk!.Steps);
    }

    private static WalkerNotice Notice(int steps, int watts = 0, long today = 0)
    {
        var state = Walking() with { Watts = watts };
        state = state with { Walk = state.Walk! with { Steps = steps } };
        return WalkerNotice.For(state, today)!;
    }

    [Fact]
    public void The_notice_says_who_walks_where_and_how_far()
    {
        var notice = Notice(5678, watts: 2, today: 1234);
        Assert.Equal("DRAGONITE is on a walk", notice.Title);
        Assert.Equal("5,678 steps · 1,234 today · 2 W", notice.Text);
        Assert.Equal("5,678 steps this walk, 1,234 today\n2 watts", notice.Detail);
        Assert.Equal("Refreshing Field", notice.Course);
        Assert.Equal("40 steps · 0 W", Notice(40).Text);
        Assert.Null(WalkerNotice.For(new WalkerState(), 0));
    }

    [Fact]
    public void The_notice_marks_a_search_that_is_ready()
    {
        var dowse = Notice(600, watts: 3);
        Assert.True(dowse.CanDowse);
        Assert.False(dowse.CanRadar);
        Assert.StartsWith("! ", dowse.Text);
        Assert.EndsWith("! Dowsing is ready (3 W).", dowse.Detail);
        Assert.EndsWith("! The Poké Radar and Dowsing are ready.", Notice(600, watts: 12).Detail);
        Assert.False(Notice(600, watts: 2).Alert);
    }

    [Fact]
    public void The_notice_changes_every_few_minutes_or_at_once_on_a_milestone()
    {
        var shown = Notice(1200, watts: 2);
        Assert.True(WalkerBackground.ShouldUpdate(null, null, shown, Noon));
        // A few more steps a minute later: it waits.
        Assert.False(WalkerBackground.ShouldUpdate(shown, Noon, Notice(1300, watts: 2), Noon.AddMinutes(1)));
        // Three minutes on, it changes.
        Assert.True(WalkerBackground.ShouldUpdate(shown, Noon, Notice(1300, watts: 2), Noon.AddMinutes(3)));
        // Nothing new: never, however long.
        Assert.False(WalkerBackground.ShouldUpdate(shown, Noon, Notice(1200, watts: 2), Noon.AddHours(2)));
        // Milestones, at once: another thousand steps, a search affordable.
        Assert.True(WalkerBackground.ShouldUpdate(shown, Noon, Notice(2000, watts: 2), Noon.AddSeconds(10)));
        Assert.True(WalkerBackground.ShouldUpdate(shown, Noon, Notice(1210, watts: 3), Noon.AddSeconds(10)));
    }

    private static WalkerGoal Goal(int steps, long lifetime, bool nationalDex = false)
    {
        var state = Walking() with { LifetimeWatts = lifetime, NationalDex = nationalDex };
        return WalkerGoal.For(state with { Walk = state.Walk! with { Steps = steps } })!;
    }

    [Fact]
    public void The_notice_bar_runs_to_the_next_thousand_steps_or_the_next_course_whichever_is_nearer()
    {
        // 900 steps to 1,000; Rugged Road (50 W) is 1,000 steps away: the thousand first.
        Assert.Equal(new WalkerGoal("NEXT: 1,000 STEPS", "900 TO GO", 100, 1000), Goal(100, 0));
        Assert.Equal(new WalkerGoal("NEXT: 3,000 STEPS", "1,000 TO GO", 0, 1000), Goal(2000, 0));
        // 5 W (100 steps) to Rugged Road, 600 to the thousand: the course, from 0 W to its 50.
        var road = Goal(400, 45);
        Assert.Equal(new WalkerGoal("NEXT: RUGGED ROAD", "5 W TO GO", 45, 50), road);
        Assert.Equal(0.9, road.Fraction, 3);
        // Hoenn Field needs the National Dex: without it, watts never open it.
        Assert.Equal("NEXT: 1,000 STEPS", Goal(100, 4990).Label);
        Assert.Equal(new WalkerGoal("NEXT: HOENN FIELD", "10 W TO GO", 1990, 2000), Goal(100, 4990, nationalDex: true));
        Assert.Null(WalkerGoal.For(new WalkerState()));
        Assert.Equal(Goal(100, 0), Notice(100).Goal);
    }

    [Fact]
    public void Opening_a_course_is_a_milestone()
    {
        var before = Notice(100, watts: 2);
        var rich = Walking() with { LifetimeWatts = 50, Watts = 2 };
        var after = WalkerNotice.For(rich with { Walk = rich.Walk! with { Steps = 120 } }, 0)!;
        Assert.Equal(before.OpenCourses + 1, after.OpenCourses);
        Assert.True(WalkerBackground.Milestone(before, after));
        Assert.True(WalkerBackground.ShouldUpdate(before, Noon, after, Noon.AddSeconds(1)));
    }
}
