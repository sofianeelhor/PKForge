using PKForge.Domain.Achievements;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The activity ledger: real steps capped by elapsed realtime, a walk and a park day
/// counted once, a staged legend ignored, bonds that only rise, and the park's 3-minute guard.</summary>
public sealed class ActivityLedgerTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    // ── StepCredit ───────────────────────────────────────────────────────────

    [Fact]
    public void Steps_are_capped_at_four_a_second_of_elapsed_realtime()
    {
        var last = new StepClock(7, 60_000);
        Assert.Equal(400, StepCredit.Allowed(400, last, new StepClock(7, 160_000)));   // 100 s: up to 400
        Assert.Equal(400, StepCredit.Allowed(10_000, last, new StepClock(7, 160_000)));
        Assert.Equal(2, StepCredit.Allowed(5, last, new StepClock(7, 60_500)));        // half a second: 2
        Assert.Equal(0, StepCredit.Allowed(5, last, new StepClock(7, 60_000)));        // no time, no steps
    }

    [Fact]
    public void Without_a_count_before_or_after_a_restart_the_cap_is_the_time_since_boot()
    {
        Assert.Equal(1_200, StepCredit.Allowed(5_000, null, new StepClock(7, 300_000)));
        // Another boot: the old anchor means nothing, the steps were walked since this boot.
        Assert.Equal(40, StepCredit.Allowed(5_000, new StepClock(6, 9_000_000), new StepClock(7, 10_000)));
        // A clock that went back in the same boot (unknown boot): treated as since boot.
        Assert.Equal(40, StepCredit.Allowed(5_000, new StepClock(null, 9_000_000), new StepClock(null, 10_000)));
    }

    [Fact]
    public void Time_alone_never_credits_a_step()
    {
        Assert.Equal(0, StepCredit.Allowed(0, new StepClock(1, 0), new StepClock(1, long.MaxValue / 2)));
        Assert.Equal(0, StepCredit.Allowed(-50, null, new StepClock(1, 3_600_000)));
        Assert.Equal(0, StepCredit.Allowed(100, null, new StepClock(1, 0)));
    }

    [Fact]
    public void A_walk_counts_no_more_steps_than_its_duration_allows()
    {
        var started = new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(9_000, StepCredit.WalkSteps(9_000, started, started.AddHours(1)));
        Assert.Equal(14_400, StepCredit.WalkSteps(50_000, started, started.AddHours(1)));
        Assert.Equal(0, StepCredit.WalkSteps(5_000, started, started.AddHours(-1)));
    }

    [Fact]
    public void Credited_steps_add_up_per_device()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.CreditSteps(book, "phone", 300));
        Assert.True(AchievementRules.CreditSteps(book, "phone", 200));
        Assert.False(AchievementRules.CreditSteps(book, "phone", 0));
        Assert.False(AchievementRules.CreditSteps(book, "", 50));
        Assert.Equal(500, AchievementRules.TotalSteps(book));
    }

    // ── Walks, days, legends, befriends, bonds ───────────────────────────────

    [Fact]
    public void A_walk_key_counts_once()
    {
        var book = new AchievementBook();
        var walk = new AchievementWalk { Course = 3, Steps = 6_000, Catches = 2, Finds = 1, At = 50 };
        Assert.True(AchievementRules.RecordWalk(book, "walk:1:2:pikachu", walk));
        Assert.False(AchievementRules.RecordWalk(book, "walk:1:2:pikachu", walk));
        Assert.False(AchievementRules.RecordWalk(book, "walk:1:2:pikachu", new AchievementWalk { Course = 3, Steps = 10, At = 90 }));
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);
        Assert.Equal((1, 6_000, 2), (facts.Walks, facts.LongestWalk, facts.RadarCatches));
    }

    [Fact]
    public void Courses_count_once_they_hold_a_thousand_steps_in_all()
    {
        var book = new AchievementBook();
        AchievementRules.RecordWalk(book, "a", new AchievementWalk { Course = 4, Steps = 600 });
        AchievementRules.RecordWalk(book, "b", new AchievementWalk { Course = 4, Steps = 400 });
        AchievementRules.RecordWalk(book, "c", new AchievementWalk { Course = 9, Steps = 999 });
        Assert.Equal([4], AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).CoursesWalked);
    }

    [Fact]
    public void A_park_day_counts_once_and_Hardcore_sticks()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordParkDay(book, Today, hardcore: false));
        Assert.False(AchievementRules.RecordParkDay(book, Today, hardcore: false));
        Assert.True(AchievementRules.RecordParkDay(book, Today, hardcore: true));
        Assert.False(AchievementRules.RecordParkDay(book, Today, hardcore: false));
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);
        Assert.Equal((1, 1), (facts.ParkDays, facts.HardcoreParkDays));
        Assert.Equal("2026-11-17", AchievementRules.DayKey(Today));
    }

    [Fact]
    public void A_staged_legend_is_ignored_and_a_legend_counts_once()
    {
        var book = new AchievementBook();
        Assert.False(AchievementRules.RecordLegend(book, ParkLegend.TaoClash, credit: false));
        Assert.Empty(book.Ledger.Legends);
        Assert.True(AchievementRules.RecordLegend(book, ParkLegend.TaoClash));
        Assert.False(AchievementRules.RecordLegend(book, ParkLegend.TaoClash));
        Assert.Equal([ParkLegend.TaoClash], AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).Legends);
    }

    private static ParkLifeResident Mon(string name, int species, params int[] types) =>
        new(name.ToLowerInvariant(), name, species, types, ParkPersonality.Bold, BaseSpeed: 90);

    private static ParkLife Park(params ParkLifeResident[] residents) =>
        new(ParkMap.Park, residents, 5) { Today = new DateOnly(2026, 11, 15), Phase = ParkDayPhase.Day, Weather = ParkWeather.Sunny };

    [Fact]
    public void The_park_says_a_staged_legend_is_not_to_be_credited()
    {
        var life = Park(Mon("Groudon", 383, ParkType.Ground), Mon("Kyogre", 382, ParkType.Water));
        var played = new List<(ParkLegend, bool)>();
        life.LegendPlayed = (legend, credit) => played.Add((legend, credit));
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.WeatherClash));
        for (var t = 0L; t <= 4 * 60_000 && played.Count == 0; t += 200) life.Advance(t);

        Assert.Equal([(ParkLegend.WeatherClash, false)], played);
        var book = new AchievementBook();
        foreach (var (legend, credit) in played) AchievementRules.RecordLegend(book, legend, credit);
        Assert.Empty(book.Ledger.Legends);
    }

    [Fact]
    public void A_legend_that_starts_on_its_own_is_credited()
    {
        var life = Park(Mon("Groudon", 383, ParkType.Ground), Mon("Kyogre", 382, ParkType.Water));
        var played = new List<(ParkLegend, bool)>();
        life.LegendPlayed = (legend, credit) => played.Add((legend, credit));
        for (var t = 0L; t <= 3 * 3_600_000 && played.Count == 0; t += 200) life.Advance(t);

        Assert.Contains((ParkLegend.WeatherClash, true), played);
    }

    [Fact]
    public void Befriends_count_per_device_and_shiny_ones_twice_over()
    {
        var book = new AchievementBook();
        AchievementRules.RecordBefriend(book, "phone", shiny: false);
        AchievementRules.RecordBefriend(book, "phone", shiny: true);
        AchievementRules.RecordBefriend(book, "thor", shiny: false);
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);
        Assert.Equal((3, 1), (facts.Befriended, facts.ShinyBefriended));
    }

    [Fact]
    public void A_bond_only_rises()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordBond(book, "eevee", 2));
        Assert.True(AchievementRules.RecordBond(book, "eevee", 5));
        Assert.False(AchievementRules.RecordBond(book, "eevee", 3));
        Assert.False(AchievementRules.RecordBond(book, "eevee", 9)); // five hearts is the most there is
        Assert.False(AchievementRules.RecordBond(book, "pidgey", 0));
        Assert.Equal(5, book.Ledger.BondHigh["eevee"]);
        var facts = AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger);
        Assert.Equal((5, 1), (facts.BestBond, facts.FiveHeartResidents));
    }

    [Fact]
    public void A_playthrough_keeps_the_best_of_every_reading()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordPlaythrough(book, new("g3|May|7", "Emerald", 3, 8, true, 42)));
        Assert.False(AchievementRules.RecordPlaythrough(book, new("g3|May|7", "Emerald", 3, 4, false, 10)));
        Assert.True(AchievementRules.RecordPlaythrough(book, new("g3|May|7", "Emerald", 3, 8, true, 56)));
        var run = book.Ledger.Playthroughs["g3|May|7"];
        Assert.Equal((8, true, 56), (run.Badges, run.Champion, run.BestStreak));
    }

    [Fact]
    public void A_museum_reading_becomes_a_playthrough()
    {
        var badges = Enumerable.Range(0, 16).Select(i => new TrainerBadge(i, $"Badge {i}", i < 8 ? "Johto" : "Kanto", i < 12)).ToList();
        var reading = new MuseumReading(4, null, 3, null, null, badges, 120, 5,
            [new("Battle Tower", "Wins", 400), new("Battle Tower", "Best streak", 49), new("Pokéathlon", "Hurdle Dash", 300)]);
        var run = AchievementRules.Playthrough("g4|Lyra|1", "Pokémon HeartGold", 4, reading);

        Assert.Equal(new AchievementPlaythrough("g4|Lyra|1", "HeartGold", 4, 12, true, 49), run);
        var never = AchievementRules.Playthrough("k", "Red", 1, new MuseumReading(1, null, 0, null, null, [], 1, 0, []));
        Assert.False(never.Champion);
    }

    // ── The park's 3 minutes ─────────────────────────────────────────────────

    [Fact]
    public void A_park_day_needs_three_minutes_in_front_that_day()
    {
        var park = new ParkForeground(Today, 0, null).Shown(Today, 1_000);
        Assert.False(park.Enough(Today, 1_000 + 179_000));
        Assert.True(park.Enough(Today, 1_000 + 180_000));

        // Two visits add up; time in the background does not count.
        var visits = new ParkForeground(Today, 0, null).Shown(Today, 0).Hidden(Today, 100_000).Shown(Today, 900_000);
        Assert.False(visits.Enough(Today, 979_000));
        Assert.True(visits.Enough(Today, 980_000));
        Assert.Equal(100_000, visits.Hidden(Today, 900_000).Milliseconds);
    }

    [Fact]
    public void Yesterdays_park_time_does_not_count_today()
    {
        var yesterday = new ParkForeground(Today.AddDays(-1), 600_000, null);
        Assert.False(yesterday.Enough(Today, 0));
        var shown = yesterday.Shown(Today, 5_000);
        Assert.Equal((Today, 0L), (shown.Day, shown.Milliseconds));
        Assert.Equal(Today, yesterday.Hidden(Today, 0).Day);
    }

    // ── The Night Owl ────────────────────────────────────────────────────────

    private static DateTime At(int hour, int minute, int second = 0, int day = 17) => new(2026, 11, day, hour, minute, second, DateTimeKind.Local);

    [Theory]
    [InlineData(1, 0, 180_000, 180_000)]        // 00:57 to 01:00: all of it
    [InlineData(0, 2, 180_000, 120_000)]        // 23:59 to 00:02: the minutes after midnight
    [InlineData(4, 1, 180_000, 120_000)]        // 03:58 to 04:01: the minutes before four
    [InlineData(4, 30, 600_000, 0)]             // 04:20 to 04:30: past the night
    [InlineData(23, 50, 3_600_000, 0)]          // an evening: not yet the night
    [InlineData(12, 0, 0, 0)]                   // no time in front
    public void Only_time_in_front_between_midnight_and_four_counts(int hour, int minute, long elapsed, long expected)
    {
        var night = new ParkNight(Today, 0).Add(At(hour, minute), elapsed);
        Assert.Equal((Today, expected), (night.Day, night.Milliseconds));
    }

    [Fact]
    public void A_night_needs_three_minutes_and_spans_add_up()
    {
        var night = new ParkNight(Today, 0).Add(At(2, 1), 60_000).Add(At(2, 30), 60_000);
        Assert.False(night.Enough);
        night = night.Add(At(3, 10), 59_999);
        Assert.False(night.Enough);
        Assert.True(night.Add(At(3, 11), 1).Enough);
    }

    [Fact]
    public void A_new_night_starts_from_nothing()
    {
        var last = new ParkNight(Today.AddDays(-1), 170_000);
        var tonight = last.Add(At(1, 0), 30_000);
        Assert.Equal((Today, 30_000L), (tonight.Day, tonight.Milliseconds));
        Assert.False(tonight.Enough);
    }

    [Fact]
    public void A_night_counts_once_in_the_ledger()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordNight(book, Today));
        Assert.False(AchievementRules.RecordNight(book, Today));
        Assert.True(AchievementRules.RecordNight(book, Today.AddDays(1)));
        Assert.Equal(2, AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).NightOwlDays);
    }

    // ── The Weather Watcher ──────────────────────────────────────────────────

    private static readonly DateTimeOffset Noon = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private static ParkWeatherReading Reading(ParkWeather weather, bool snow = false, double hoursOld = 0.5) =>
        new("Lyon", 45.76, 4.84, weather, Noon.AddHours(-hoursOld), snow);

    public static TheoryData<ParkWeather?, ParkWeatherReading?, RealSky?> Skies => new()
    {
        { null, Reading(ParkWeather.Sunny), RealSky.Sun },
        { null, Reading(ParkWeather.Rain), RealSky.Rain },
        { null, Reading(ParkWeather.Rain, snow: true), RealSky.Snow },
        { null, Reading(ParkWeather.Storm), RealSky.Storm },
        { null, Reading(ParkWeather.Cloudy), null },                          // cloudy is none of the four
        { ParkWeather.Storm, Reading(ParkWeather.Storm), null },              // a sky the player picked never counts
        { ParkWeather.Sunny, null, null },
        { null, null, null },                                                 // real weather off: the park's own sky
        { null, Reading(ParkWeather.Storm, hoursOld: 3.5), null },            // too old: the park shows its own sky
        { null, Reading(ParkWeather.Sunny, hoursOld: -1), null },             // a reading from the future
    };

    [Theory]
    [MemberData(nameof(Skies))]
    public void Only_a_live_real_sky_counts(ParkWeather? picked, ParkWeatherReading? reading, RealSky? expected)
    {
        Assert.Equal(expected, ParkRealWeather.RealSkyShown(picked, reading, Noon));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(61, false)]
    [InlineData(71, true)]
    [InlineData(75, true)]
    [InlineData(77, true)]
    [InlineData(85, true)]
    [InlineData(86, true)]
    [InlineData(95, false)]
    public void Snow_is_read_from_the_weather_code(int code, bool snow)
    {
        Assert.Equal(snow, ParkRealWeather.IsSnow(code));
        Assert.Equal(code, ParkRealWeather.ParseCurrentCode("{\"current\":{\"weather_code\":" + code + "}}"));
    }

    [Fact]
    public void Each_real_sky_counts_once()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordRealSky(book, RealSky.Snow));
        Assert.False(AchievementRules.RecordRealSky(book, RealSky.Snow));
        Assert.False(AchievementRules.RecordRealSky(book, (RealSky)42));
        book.Ledger.RealSkies.Add("Hail");
        Assert.Equal([RealSky.Snow], AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).RealSkies);
    }

    // ── The purses ───────────────────────────────────────────────────────────

    [Fact]
    public void A_purse_keeps_the_most_money_read()
    {
        var book = new AchievementBook();
        Assert.True(AchievementRules.RecordPurse(book, "g5|Hilda|1", "Black", 5, 50_000));
        Assert.True(AchievementRules.RecordPurse(book, "g5|Hilda|1", "Black", 5, 900_000));
        Assert.False(AchievementRules.RecordPurse(book, "g5|Hilda|1", "Black", 5, 10_000));
        Assert.False(AchievementRules.RecordPurse(book, "g5|Hilda|1", "Black", 5, 0));
        Assert.Equal(900_000, book.Ledger.Playthroughs["g5|Hilda|1"].Money);
    }

    [Theory]
    [InlineData(1, 999_999, true)]
    [InlineData(1, 1_000_000, false)]       // a Game Boy purse stops at six digits
    [InlineData(2, 1_500_000, false)]
    [InlineData(3, 9_999_999, true)]        // Colosseum, XD and hacks such as Elite Redux
    [InlineData(5, 9_999_999, true)]
    [InlineData(9, 10_000_000, false)]      // no game's purse holds this much
    [InlineData(8, 77_777_777, false)]
    public void Money_above_every_game_s_purse_is_no_game_s_own(int generation, long money, bool counts)
    {
        var book = new AchievementBook();
        Assert.Equal(counts, AchievementRules.RecordPurse(book, "k", "Game", generation, money));
    }

    [Fact]
    public void Once_PKForge_wrote_a_playthrough_its_purse_stays_as_it_was()
    {
        var book = new AchievementBook();
        AchievementRules.RecordPurse(book, "g6|Serena|2", "X", 6, 120_000);
        Assert.True(AchievementRules.MarkEdited(book, "g6|Serena|2", "X", 6));
        Assert.False(AchievementRules.MarkEdited(book, "g6|Serena|2", "X", 6));
        Assert.False(AchievementRules.RecordPurse(book, "g6|Serena|2", "X", 6, 9_999_999));
        Assert.Equal(120_000, AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).BestPurse);

        // Written before any money was read: nothing to count, ever.
        Assert.True(AchievementRules.MarkEdited(book, "g7|Moon|3", "Moon", 7));
        Assert.False(AchievementRules.RecordPurse(book, "g7|Moon|3", "Moon", 7, 5_000_000));
        Assert.Equal(0, book.Ledger.Playthroughs["g7|Moon|3"].Money);
    }

    [Fact]
    public void A_museum_reading_leaves_the_purse_alone()
    {
        var book = new AchievementBook();
        AchievementRules.RecordPurse(book, "g4|Lyra|1", "HeartGold", 4, 300_000);
        AchievementRules.RecordPlaythrough(book, new("g4|Lyra|1", "HeartGold", 4, 16, true, 0));
        var run = book.Ledger.Playthroughs["g4|Lyra|1"];
        Assert.Equal((300_000L, false, 16), (run.Money, run.Edited, run.Badges));
    }

    [Fact]
    public void A_purse_beyond_its_game_s_cap_in_a_hand_edited_book_counts_only_up_to_the_cap()
    {
        var book = new AchievementBook();
        book.Ledger.Playthroughs["g1|Red|1"] = new AchievementPlaythroughRecord { Game = "Red", Generation = 1, Money = 50_000_000 };
        Assert.Equal(999_999, AchievementRules.WithLedger(AchievementFacts.Empty, book.Ledger).BestPurse);
    }
}
