using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>
/// The pure half of the three new home-screen widgets: the Pokéwalker's steps counted in memory
/// (never saved), today's pedometer steps, the partner's mood, and how close an egg is.
/// </summary>
public sealed class HomeWidgetsTests
{
    private static readonly DateTimeOffset Morning = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);

    private static WalkerState Walking(int steps = 0, int watts = 0, long? sensor = null)
    {
        var state = WalkerRules.Start(new WalkerState(Watts: watts), WalkerCourses.All[0], "id", "Pikachu", 25, 0, false, null, [13], 7u, Morning);
        state = state with { SensorLast = sensor };
        return steps > 0 ? state with { Walk = state.Walk! with { Steps = steps } } : state;
    }

    [Fact]
    public void Pedometer_steps_are_counted_without_touching_the_anchor_the_walker_keeps()
    {
        var state = Walking(sensor: 1000);
        var projected = WalkerWidget.Project(state, 1400);
        Assert.Equal(400, projected.Walk!.Steps);
        Assert.Equal(20, projected.Watts);
        // The widget never saves: the walk it read keeps its anchor, so the Pokéwalker counts the same steps for real later.
        Assert.Equal(1000, state.SensorLast);
        // Same counting code as the Pokéwalker screen.
        Assert.Equal(WalkerRules.Count(state, 1400), projected);
    }

    [Fact]
    public void Without_a_reading_the_pedometer_walk_stays_as_saved()
    {
        var state = Walking(sensor: 1000);
        Assert.Same(state, WalkerWidget.Project(state, null));
    }

    [Fact]
    public void Time_alone_never_adds_steps()
    {
        var state = Walking();
        Assert.Same(state, WalkerWidget.Project(state, null));
        Assert.Equal(0, WalkerWidget.View(state, 0, WalkerStepSource.NoSensor).WalkSteps);
    }

    [Fact]
    public void The_widget_says_why_steps_do_not_count()
    {
        Assert.Null(WalkerWidget.View(Walking(), 0, WalkerStepSource.Pedometer).StepProblem);
        Assert.Equal("No step counter", WalkerWidget.View(Walking(), 0, WalkerStepSource.NoSensor).StepProblem);
        Assert.NotNull(WalkerWidget.View(Walking(), 0, WalkerStepSource.NeedsPermission).StepProblem);
        Assert.Equal(WalkerStepSource.NeedsPermission, WalkerWidget.View(new WalkerState(), 0, WalkerStepSource.NeedsPermission).Steps);
    }

    [Fact]
    public void Today_starts_at_the_first_reading_of_the_day_and_survives_a_restart()
    {
        var day = new DateOnly(2026, 11, 12);
        var (count, today) = WalkerWidget.Today(null, 5000, day, boot: 7);
        Assert.Equal(0, today);
        (count, today) = WalkerWidget.Today(count, 5600, day, boot: 7);
        Assert.Equal(600, today);
        // The phone restarted (a new boot): the counter starts again from zero, the morning's 600 are kept.
        (count, today) = WalkerWidget.Today(count, 150, day, boot: 8);
        Assert.Equal(750, today);
        (count, today) = WalkerWidget.Today(count, 400, day, boot: 8);
        Assert.Equal(1000, today);
        (_, today) = WalkerWidget.Today(count, 9000, day.AddDays(1), boot: 8);
        Assert.Equal(0, today);
    }

    [Fact]
    public void Today_never_counts_the_counters_history_from_before_the_day()
    {
        // A phone up for weeks: the counter holds ~1.2 million steps since boot.
        var day = new DateOnly(2026, 11, 17);
        var (count, today) = WalkerWidget.Today(null, 1_203_600, day, boot: 41);
        Assert.Equal(0, today);
        (count, today) = WalkerWidget.Today(count, 1_204_700, day, boot: 41);
        Assert.Equal(1_100, today);
        // A stale lower reading in the same boot (Android's replay on registration, or a reader
        // that lost a race on the file) is not a restart: nothing changes, the history stays out.
        (count, today) = WalkerWidget.Today(count, 1_203_650, day, boot: 41);
        Assert.Equal(1_100, today);
        Assert.Equal(1_204_700, count.Last);
        (count, today) = WalkerWidget.Today(count, 1_205_000, day, boot: 41);
        Assert.Equal(1_400, today);
        // Midnight: the next day anchors on its first reading, whatever the counter holds.
        (count, today) = WalkerWidget.Today(count, 1_209_000, day.AddDays(1), boot: 41);
        Assert.Equal(0, today);
        (_, today) = WalkerWidget.Today(count, 1_209_250, day.AddDays(1), boot: 41);
        Assert.Equal(250, today);
    }

    [Fact]
    public void Today_was_inflated_by_the_whole_counter_on_a_lower_reading_and_no_longer_is()
    {
        // The file that showed "TODAY 111,540": an earlier lower reading had been taken for a restart
        // and anchored at 0, so today counted the counter's whole history since boot.
        var day = new DateOnly(2026, 11, 17);
        var (count, _) = WalkerWidget.Today(null, 104_000, day, boot: 3);
        (count, var today) = WalkerWidget.Today(count, 105_000, day, boot: 3);
        Assert.Equal(1_000, today);
        (count, _) = WalkerWidget.Today(count, 103_640, day, boot: 3);
        (_, today) = WalkerWidget.Today(count, 106_540, day, boot: 3);
        Assert.Equal(2_540, today);
    }

    [Fact]
    public void Today_with_the_boot_unknown_takes_a_lower_reading_as_a_restart_anchored_on_itself()
    {
        // An older file (no boot kept) or Android before 7: a lower reading may be a restart, but it is
        // anchored on itself, so the counter's history is never added; at worst a few steps are missed.
        var day = new DateOnly(2026, 11, 17);
        var old = new WalkerDayCount(day, 1_000_000, 1_000_600);
        var (count, today) = WalkerWidget.Today(old, 999_900, day, boot: null);
        Assert.Equal(600, today);
        (count, today) = WalkerWidget.Today(count, 1_000_200, day, boot: 12);
        Assert.Equal(900, today);
        Assert.Equal(12, count.Boot);
        Assert.Equal(900, count.StepsOn(day));
        Assert.Equal(0, count.StepsOn(day.AddDays(1)));
    }

    [Fact]
    public void The_alert_follows_what_the_Pokewalker_would_accept()
    {
        Assert.False(WalkerWidget.CanRadar(Walking(steps: 5000, watts: 9)));
        Assert.True(WalkerWidget.CanRadar(Walking(steps: 5000, watts: 10)));
        Assert.True(WalkerWidget.CanDowse(Walking(steps: 5000, watts: 3)));
        Assert.False(WalkerWidget.CanDowse(new WalkerState(Watts: 99)));
        Assert.False(WalkerWidget.View(new WalkerState(Watts: 99), 0, WalkerStepSource.Pedometer).Alert);
    }

    [Theory]
    [InlineData(23, 80, false, PartnerMood.Asleep)]
    [InlineData(3, 5, false, PartnerMood.Asleep)]
    [InlineData(13, 10, false, PartnerMood.Tired)]
    [InlineData(13, 10, true, PartnerMood.Happy)]
    [InlineData(7, 90, false, PartnerMood.Sleepy)]
    [InlineData(16, null, false, PartnerMood.Awake)]
    public void The_partner_sleeps_at_night_and_tires_on_a_low_battery(int hour, int? battery, bool charging, PartnerMood mood) =>
        Assert.Equal(mood, PartnerWidget.MoodAt(new DateTime(2026, 11, 12, hour, 0, 0), battery, charging));

    private static EggWidgetSnapshot Save(params EggWidgetEgg[] eggs) => new("doc", "HeartGold · LYRA", true, false, [], eggs, Morning);

    [Theory]
    [InlineData(0, EggStage.Ready)]
    [InlineData(4, EggStage.Soon)]
    [InlineData(9, EggStage.Moving)]
    [InlineData(20, EggStage.Slow)]
    [InlineData(80, EggStage.Long)]
    public void Eggs_take_the_games_stages(int cycles, EggStage stage) =>
        Assert.Equal(stage, EggWidget.StageOf(new EggWidgetEgg("Togepi", 175, cycles, 0, 80, cycles * 256)));

    [Fact]
    public void The_egg_nearest_hatching_is_shown_and_wobbles_faster()
    {
        var view = EggWidget.View(Save(new("Eevee", 133, 30, 0, 35, 7680), new("Togepi", 175, 3, 0, 10, 1024)));
        Assert.Equal(EggStage.Soon, view.Stage);
        Assert.Equal("Togepi egg (2 eggs)", view.Title);
        Assert.Contains("1,024", view.Detail);
        Assert.True(EggWidget.Motion(EggStage.Soon).IntervalMs < EggWidget.Motion(EggStage.Slow).IntervalMs);
        Assert.Equal("crack-mid", EggWidget.Motion(EggStage.Ready).Frames[0]);
    }

    [Fact]
    public void Gen2_style_eggs_are_ready_at_their_lowest_counter()
    {
        var egg = new EggWidgetEgg("Togepi", 175, 1, 1, 10, 256);
        Assert.Equal(EggStage.Ready, EggWidget.StageOf(egg));
        Assert.Equal(1f, EggWidget.Progress(egg));
    }

    [Fact]
    public void Every_empty_state_has_words()
    {
        Assert.Equal(EggStage.None, EggWidget.View(null).Stage);
        Assert.False(string.IsNullOrWhiteSpace(EggWidget.View(null).Detail));
        var waiting = EggWidget.View(new EggWidgetSnapshot("d", "Emerald", true, true, ["Togekiss", "Ditto"], [], Morning));
        Assert.Equal(EggStage.Waiting, waiting.Stage);
        Assert.Contains("Togekiss", waiting.Detail);
        Assert.Equal(EggStage.None, EggWidget.View(Save()).Stage);
    }

    [Theory]
    [InlineData(110, 110, HomeWidgetSizeHint.Small)]
    [InlineData(250, 110, HomeWidgetSizeHint.Wide)]
    [InlineData(250, 250, HomeWidgetSizeHint.Large)]
    public void Sizes_follow_the_Pokepark_widget(int width, int height, HomeWidgetSizeHint size)
    {
        Assert.Equal(size, HomeWidgetSizes.For(width, height));
        var (w, h) = HomeWidgetSizes.Dp(size);
        Assert.Equal(size, HomeWidgetSizes.For(w, h));
    }
}
