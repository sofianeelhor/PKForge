using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The Pokéwalker's rules: steps to watts, course unlocks, the stroll pace, the Poké
/// Radar and Dowsing, and what a walk is worth on return, all reproducible from the seed.</summary>
public sealed class WalkerRulesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 12, 12, 0, 0, TimeSpan.Zero);

    private static WalkerState Walking(WalkerState? state = null, int course = 0, uint seed = 42, int[]? types = null) =>
        WalkerRules.Start(state ?? new WalkerState(), WalkerCourses.All[course], "bank:x", "Pikachu", 25, 0, false, "fp",
            types ?? [ParkType.Electric], seed, Noon);

    [Fact]
    public void Twenty_steps_make_a_watt_and_the_rest_carries_over()
    {
        var state = WalkerRules.AddSteps(new WalkerState(), 39);
        Assert.Equal(1, state.Watts);
        Assert.Equal(19, state.StepRemainder);
        state = WalkerRules.AddSteps(state, 1);
        Assert.Equal(2, state.Watts);
        Assert.Equal(2, state.LifetimeWatts);
        Assert.Equal(40, state.UnsyncedSteps);
    }

    [Fact]
    public void Courses_open_by_lifetime_watts_and_the_national_dex()
    {
        var fresh = new WalkerState();
        Assert.Equal(["Refreshing Field", "Noisy Forest"], WalkerRules.Unlocked(fresh).Select(c => c.Name));
        var rich = fresh with { LifetimeWatts = 100_000 };
        Assert.Equal(8, WalkerRules.Unlocked(rich).Count);
        Assert.Equal(20, WalkerRules.Unlocked(rich with { NationalDex = true }).Count);
        Assert.Equal("Rugged Road", WalkerRules.NextLocked(fresh)!.Name);
        // A course the save has open (an event one too) is open here.
        Assert.Contains(WalkerRules.Unlocked(fresh with { SyncedCourses = [5] }), c => c.Index == 5);
    }

    [Fact]
    public void Every_course_matches_the_device()
    {
        Assert.Equal(20, WalkerCourses.All.Count);
        Assert.All(WalkerCourses.All, c =>
        {
            Assert.Equal(6, c.SlotSteps.Count);
            Assert.Equal(3, c.Advantage.Count);
            Assert.InRange(c.Items.Count, 9, 10);
            Assert.Contains(c.Items, i => i.Steps == 0);
            Assert.Equal(0, c.SlotSteps[4]);
            Assert.Equal(0, c.SlotSteps[5]);
        });
        Assert.Equal([0, 0, 50, 200, 500, 1000, 2000, 3000, 5000, 7500, 10000, 15000, 20000, 25000, 30000, 40000, 50000, 65000, 80000, 100000],
            WalkerCourses.All.Select(c => c.Watts));
    }

    [Fact]
    public void A_walk_draws_one_pokemon_of_each_pair_and_replays_from_its_seed()
    {
        var a = Walking(seed: 7).Walk!;
        var b = Walking(seed: 7).Walk!;
        Assert.Equal(a.Slots, b.Slots);
        Assert.InRange(a.Slots[0], 0, 1);
        Assert.InRange(a.Slots[1], 2, 3);
        Assert.InRange(a.Slots[2], 4, 5);
        Assert.Throws<InvalidOperationException>(() => Walking(Walking()));
        Assert.Throws<InvalidOperationException>(() => Walking(course: 2));
    }

    [Fact]
    public void The_advantage_cuts_steps_by_a_quarter()
    {
        var field = WalkerCourses.All[0];
        Assert.True(WalkerRules.HasAdvantage(field, [ParkType.Fire]));
        Assert.False(WalkerRules.HasAdvantage(field, [ParkType.Water]));
        Assert.Equal(2250, WalkerRules.StepsFor(field, 0, true));
        Assert.Equal(3000, WalkerRules.StepsFor(field, 0, false));
    }

    [Fact]
    public void The_sensor_counts_from_the_last_reading_and_survives_a_reboot()
    {
        Assert.Equal(0, WalkerRules.SensorDelta(null, 5000));
        Assert.Equal(120, WalkerRules.SensorDelta(1000, 1120));
        // Lower: a stale value within the boot, never a restart (restarts are told by the boot).
        Assert.Equal(0, WalkerRules.SensorDelta(1000, 300));
        Assert.Equal(0, WalkerRules.SensorDelta(1_204_700, 1_150_000));
    }

    /// <summary>Feeds a walk a sequence of step counter readings, as the Pokéwalker screen would.</summary>
    private static WalkerState Feed(WalkerState state, params long?[] readings)
    {
        foreach (var reading in readings) state = WalkerRules.Count(state, reading);
        return state;
    }

    [Fact]
    public void A_new_walk_is_anchored_by_its_first_reading_and_counts_every_reading_after()
    {
        var state = Feed(Walking(), 10_000);
        Assert.Equal(0, state.Walk!.Steps);
        Assert.Equal(10_000, state.SensorLast);
        // Steps walked with the app closed show up in the next reading: the counter is cumulative.
        state = Feed(state, 10_250, 10_600, 12_000);
        Assert.Equal(2000, state.Walk!.Steps);
        Assert.Equal(100, state.Watts);
        Assert.Equal(12_000, state.SensorLast);
        Assert.Equal(2000, state.UnsyncedSteps);
    }

    [Fact]
    public void The_same_reading_delivered_again_counts_nothing_and_changes_nothing()
    {
        var state = Feed(Walking(), 500, 800);
        Assert.Same(state, WalkerRules.Count(state, 800));
        Assert.Equal(300, Feed(state, 800, 800, 800).Walk!.Steps);
    }

    [Fact]
    public void A_reading_that_never_came_keeps_the_anchor_and_is_never_taken_as_zero()
    {
        var state = Feed(Walking(), 5000, 5100);
        // Timeouts: no reading. Nothing is counted, the anchor stays, no reboot is assumed.
        Assert.Same(state, WalkerRules.Count(state, null));
        state = Feed(state, null, null, 5400);
        Assert.Equal(400, state.Walk!.Steps);
        Assert.Equal(5400, state.SensorLast);
    }

    [Fact]
    public void A_late_reading_counts_everything_since_the_last_one_that_came()
    {
        // The 2 s window closed before the event: the next look's reading covers both.
        var state = Feed(Walking(), 1000, null, 1300);
        Assert.Equal(300, state.Walk!.Steps);
    }

    /// <summary>Feeds readings taken in one <paramref name="boot"/>.</summary>
    private static WalkerState FeedIn(WalkerState state, long boot, params long[] readings)
    {
        foreach (var reading in readings) state = WalkerRules.Count(state, reading, boot);
        return state;
    }

    [Fact]
    public void A_reboot_counts_the_steps_since_it_and_anchors_again()
    {
        // A phone up for weeks: its counter is past a million when the walk starts.
        var state = FeedIn(Walking(), boot: 5, 1_250_000, 1_250_400);
        Assert.Equal(400, state.Walk!.Steps);
        Assert.Equal(5, state.SensorBoot);
        // The phone restarted (boot 6): the counter starts again from 0, and has 120 steps since.
        state = FeedIn(state, boot: 6, 120);
        Assert.Equal(520, state.Walk!.Steps);
        Assert.Equal(120, state.SensorLast);
        Assert.Equal(6, state.SensorBoot);
        state = FeedIn(state, boot: 6, 200);
        Assert.Equal(600, state.Walk!.Steps);
    }

    [Fact]
    public void A_stale_lower_reading_in_the_same_boot_adds_nothing()
    {
        var state = FeedIn(Walking(), boot: 9, 1_203_600, 1_204_700);
        Assert.Equal(1_100, state.Walk!.Steps);
        // Android replays an old value when a listener registers (a read that timed out returns it).
        Assert.Same(state, WalkerRules.Count(state, 1_150_000, 9));
        Assert.Same(state, WalkerRules.Count(state, 0, 9));
        state = FeedIn(state, boot: 9, 1_205_000);
        Assert.Equal(1_400, state.Walk!.Steps);
        Assert.Equal(1_205_000, state.SensorLast);
    }

    [Fact]
    public void The_sequence_that_handed_out_a_hundred_thousand_steps_now_adds_none()
    {
        // The walk is at 107,540 when the screen's read times out on a replayed 106,000. Taken as a
        // reboot, the whole 106,000 would be added: 5,300 watts from nowhere.
        var state = FeedIn(Walking(), boot: 2, 103_640, 107_540);
        Assert.Equal(3_900, state.Walk!.Steps);
        var watts = state.Watts;
        state = FeedIn(state, boot: 2, 106_000, 108_000);
        Assert.Equal(4_360, state.Walk!.Steps);
        Assert.Equal(watts + 23, state.Watts);
        Assert.Equal(4_360, state.LifetimeSteps);
    }

    [Fact]
    public void With_the_boot_unknown_a_lower_reading_anchors_and_adds_nothing()
    {
        // An old walk.json (no boot kept): a lower reading may be a restart or a replay. Either way
        // it becomes the anchor and adds nothing; the boot is learnt from then on.
        var old = Feed(Walking(), 1_000_000, 1_000_600) with { SensorBoot = null };
        Assert.Equal(600, old.Walk!.Steps);
        var state = WalkerRules.Count(old, 120, 4);
        Assert.Equal(600, state.Walk!.Steps);
        Assert.Equal(120, state.SensorLast);
        Assert.Equal(4, state.SensorBoot);
        state = FeedIn(state, boot: 4, 300);
        Assert.Equal(780, state.Walk!.Steps);
        // Android before 7: no boot ever; a lower reading still adds nothing.
        var legacy = WalkerRules.Count(old, 999_000, null);
        Assert.Equal(600, legacy.Walk!.Steps);
        Assert.Equal(999_000, legacy.SensorLast);
        Assert.Null(legacy.SensorBoot);
        // A higher reading of an old file counts as before and learns the boot.
        var learnt = WalkerRules.Count(old, 1_000_900, 4);
        Assert.Equal(900, learnt.Walk!.Steps);
        Assert.Equal(4, learnt.SensorBoot);
    }

    [Fact]
    public void An_old_walk_file_without_a_boot_reads_as_unknown()
    {
        var json = """{"Walk":null,"Watts":5,"LifetimeWatts":5,"StepRemainder":0,"LifetimeSteps":100,"SyncedCourses":null,"NationalDex":false,"SensorLast":1000,"UnsyncedSteps":0,"Homecoming":null}""";
        var state = System.Text.Json.JsonSerializer.Deserialize<WalkerState>(json)!;
        Assert.Equal(1000, state.SensorLast);
        Assert.Null(state.SensorBoot);
    }

    [Fact]
    public void Permission_granted_mid_walk_starts_counting_from_then()
    {
        // No permission: no reading, the walk waits without an anchor and gains nothing.
        var state = Feed(Walking(), null, null);
        Assert.Null(state.SensorLast);
        Assert.Equal(0, state.Walk!.Steps);
        // Granted: the first reading anchors (what was walked before is unknown), then it counts.
        state = Feed(state, 8000, 8300);
        Assert.Equal(300, state.Walk!.Steps);
    }

    [Fact]
    public void A_new_walk_never_counts_from_the_last_walks_anchor()
    {
        var home = new WalkerState(SensorLast: 1000, Watts: 5);
        var state = WalkerRules.Start(home, WalkerCourses.All[0], "id", "Pikachu", 25, 0, false, null, [13], 7u, Noon);
        Assert.Null(state.SensorLast);
        Assert.Equal(0, Feed(state, 9000).Walk!.Steps);
    }

    [Fact]
    public void Without_a_walk_nothing_is_counted()
    {
        var idle = new WalkerState(SensorLast: 100);
        Assert.Same(idle, WalkerRules.Count(idle, 5000));
    }

    [Fact]
    public void A_walk_saved_by_the_old_stroll_mode_keeps_its_steps_and_watts_and_moves_to_the_pedometer()
    {
        // 3.2.0 kept stroll walks with no sensor anchor and its own clock fields.
        const string json = """
            {"Walk":{"ResidentId":"id","Name":"Pikachu","Species":25,"Form":0,"Shiny":false,"Fingerprint":null,"Course":0,
             "Advantaged":false,"Started":"2026-11-12T09:00:00+00:00","Steps":1234,"Seed":7,"Draws":3,"Slots":[0,2,4],"Catches":[],"Items":[]},
             "Watts":61,"LifetimeWatts":61,"StepRemainder":14,"LifetimeSteps":1234,"SyncedCourses":null,"NationalDex":false,
             "SensorLast":null,"StrollLast":"2026-11-12T11:00:00+00:00","UnsyncedSteps":1234,"StrollDay":"2026-11-12","StrollToday":1234,"Homecoming":null}
            """;
        var state = System.Text.Json.JsonSerializer.Deserialize<WalkerState>(json)!;
        Assert.Equal(1234, state.Walk!.Steps);
        Assert.Equal(61, state.Watts);
        // Hours pass: nothing comes from the clock any more.
        Assert.Same(state, WalkerRules.Count(state, null));
        // A pedometer anchors it and counts on from there.
        state = Feed(state, 40_000, 40_100);
        Assert.Equal(1334, state.Walk!.Steps);
        Assert.Equal(66, state.Watts);
    }

    [Fact]
    public void Problems_have_a_clear_message()
    {
        Assert.Null(WalkerRules.StepSourceProblem(WalkerStepSource.Pedometer));
        Assert.Contains("no step counter", WalkerRules.StepSourceProblem(WalkerStepSource.NoSensor));
        Assert.Contains("Allow physical activity", WalkerRules.StepSourceProblem(WalkerStepSource.NeedsPermission));
    }

    [Fact]
    public void The_radar_costs_ten_watts_and_meets_only_slots_the_steps_reached()
    {
        var state = WalkerRules.AddSteps(Walking(), 200);
        Assert.Equal(10, state.Watts);
        var (after, round) = WalkerRules.Radar(state)!.Value;
        Assert.Equal(0, after.Watts);
        Assert.Null(WalkerRules.Radar(after));
        // 200 steps on Refreshing Field reach only group C.
        Assert.Equal(2, WalkerCourse.GroupOf(round.Slot));
        Assert.Equal(1, round.Marks);
        Assert.InRange(round.Bush, 0, WalkerRules.Bushes - 1);
    }

    [Fact]
    public void Picking_the_wrong_bush_loses_it_and_the_right_one_may_catch_it()
    {
        var state = WalkerRules.AddSteps(Walking(), 20_000);
        var caught = 0;
        for (var i = 0; i < 40; i++)
        {
            var (spent, round) = WalkerRules.Radar(state)!.Value;
            var (_, wrong) = WalkerRules.Search(spent, round, (round.Bush + 1) % WalkerRules.Bushes);
            Assert.Equal(WalkerRadarOutcome.WrongBush, wrong);
            var (next, outcome) = WalkerRules.Search(spent, round, round.Bush);
            Assert.True(outcome is WalkerRadarOutcome.Caught or WalkerRadarOutcome.Fled);
            if (outcome == WalkerRadarOutcome.Caught)
            {
                caught++;
                Assert.Contains(round.Slot, next.Walk!.Slots);
                if (next.Walk.Catches.Count == WalkerRules.MaxHeld) { Assert.Null(WalkerRules.Radar(next)); break; }
            }
            state = next;
        }
        Assert.True(caught > 0);
    }

    [Fact]
    public void Dowsing_hints_close_or_far_and_finds_items_the_steps_reached()
    {
        var state = WalkerRules.AddSteps(Walking(), 60);
        var (spent, round) = WalkerRules.Dowse(state)!.Value;
        Assert.Equal(0, spent.Watts);
        // 60 steps on Refreshing Field reach only the Potion.
        Assert.Equal("Potion", round.Item);
        var miss = round.Patch == 0 ? 2 : 0;
        var (_, hinted, outcome) = WalkerRules.Dig(spent, round, miss);
        Assert.Equal(Math.Abs(miss - round.Patch) == 1 ? WalkerDowsingOutcome.Close : WalkerDowsingOutcome.Far, outcome);
        Assert.Equal(1, hinted.TriesLeft);
        var (found, _, last) = WalkerRules.Dig(spent, hinted, round.Patch);
        Assert.Equal(WalkerDowsingOutcome.Found, last);
        Assert.Equal(["Potion"], found.Walk!.Items);
        var (_, _, missedTwice) = WalkerRules.Dig(spent, hinted, miss);
        Assert.Equal(WalkerDowsingOutcome.Missed, missedTwice);
    }

    [Fact]
    public void Returning_gives_a_step_of_exp_each_and_friendship_by_256_steps()
    {
        var state = WalkerRules.AddSteps(Walking(), 1000);
        var (home, back) = WalkerRules.Return(state);
        Assert.Null(home.Walk);
        Assert.Equal(50, home.Watts);
        Assert.Equal(1000u, back.Exp);
        Assert.Equal(3, back.Friendship);
        Assert.Throws<InvalidOperationException>(() => WalkerRules.Return(home));
    }

    [Fact]
    public void A_sync_sends_one_course_at_a_time()
    {
        var state = new WalkerState(LifetimeWatts: 600);
        var open = new HashSet<int> { 0, 1 };
        Assert.Equal(2, WalkerRules.CourseToSend(state, open.Contains, _ => true));
        open.Add(2);
        Assert.Equal(3, WalkerRules.CourseToSend(state, open.Contains, _ => true));
        Assert.Null(WalkerRules.CourseToSend(state, _ => true, _ => true));
        Assert.Null(WalkerRules.CourseToSend(state, open.Contains, _ => false));
    }
}
