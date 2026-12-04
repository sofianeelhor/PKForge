using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The park's legends: who settles a legendary fight, when the gatherings happen, and that
/// each one plays, is announced once a day and is written down.</summary>
public sealed class ParkLegendTests
{
    private static readonly ParkMap Park = ParkMap.Park;

    private static ParkLifeResident Mon(string name, int species, params int[] types) =>
        new(name.ToLowerInvariant(), name, species, types, ParkPersonality.Bold, BaseSpeed: 90);

    private static readonly ParkLifeResident Groudon = Mon("Groudon", 383, ParkType.Ground);
    private static readonly ParkLifeResident Kyogre = Mon("Kyogre", 382, ParkType.Water);
    private static readonly ParkLifeResident Rayquaza = Mon("Rayquaza", 384, ParkType.Dragon, ParkType.Flying);

    private static ParkLife Life(ParkLifeResident[] residents, ParkDayPhase phase = ParkDayPhase.Day, ParkWeather weather = ParkWeather.Sunny, int seed = 5) =>
        new(Park, residents, seed) { Today = new DateOnly(2026, 11, 15), Phase = phase, Weather = weather };

    // Runs the park, checking everyone stands somewhere it can, and keeps the journal and the events.
    private static (List<string> Journal, List<ParkHighlight> Events) Run(ParkLife life, long from, long until)
    {
        var journal = new List<string>();
        var events = new List<ParkHighlight>();
        for (var t = from; t <= until; t += 200)
        {
            life.Advance(t);
            foreach (var actor in life.Actors)
                Assert.True(actor.InFlight || actor.Riding || Park.CanOccupy(actor.X, actor.Y, actor.Resident.Traversal, ParkNavigator.Radius - .5f),
                    $"{actor.Resident.Name} at {actor.X},{actor.Y} ({actor.Activity})");
            journal.AddRange(life.TakeMoments().Where(m => m.Text is not null).Select(m => m.Text!));
            events.AddRange(life.TakeHighlights());
        }
        return (journal, events);
    }

    private static (List<string> Journal, List<ParkHighlight> Events) Run(ParkLifeResident[] residents, double hours,
        ParkDayPhase phase = ParkDayPhase.Day, ParkWeather weather = ParkWeather.Sunny) =>
        Run(Life(residents, phase, weather), 0, (long)(hours * 3_600_000));

    // ── The rules ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(382, 383, 384)]   // Kyogre, Groudon: Rayquaza
    [InlineData(383, 382, 384)]
    [InlineData(483, 484, 487)]   // Dialga, Palkia: Giratina
    [InlineData(644, 643, 646)]   // Zekrom, Reshiram: Kyurem
    public void A_third_settles_the_legendary_fights(int a, int b, int settler) => Assert.Equal(settler, ParkLegends.Settler(a, b));

    [Theory]
    [InlineData(150, 151)]        // Mew and Mewtwo: nobody stops them
    [InlineData(335, 336)]        // Zangoose and Seviper
    [InlineData(716, 717)]        // Xerneas and Yveltal
    public void Other_fights_have_no_one_to_settle_them(int a, int b) => Assert.Null(ParkLegends.Settler(a, b));

    [Fact]
    public void Rayquaza_settles_the_fight_only_when_it_is_in_the_park()
    {
        Assert.True(ParkLegends.SettledBy(383, 382, [383, 382, 384, 25], out var settler));
        Assert.Equal(384, settler);
        Assert.False(ParkLegends.SettledBy(383, 382, [383, 382, 25], out _));
    }

    [Fact]
    public void Gatherings_need_their_whole_cast()
    {
        Assert.True(ParkLegends.CanGather(ParkLegend.RegiAwakening, [486, 377, 378, 379]));
        Assert.False(ParkLegends.CanGather(ParkLegend.RegiAwakening, [486, 377, 378]));
        Assert.False(ParkLegends.CanGather(ParkLegend.RegiAwakening, [377, 378, 379]));
        Assert.True(ParkLegends.CanGather(ParkLegend.BurnedTower, [250, 245]));
        Assert.False(ParkLegends.CanGather(ParkLegend.BurnedTower, [250]));
        Assert.True(ParkLegends.CanGather(ParkLegend.LakeSpirits, [480, 481, 482]));
        Assert.False(ParkLegends.CanGather(ParkLegend.LakeSpirits, [480, 481]));
    }

    [Fact]
    public void Gatherings_keep_to_their_time_and_sky()
    {
        Assert.True(ParkLegends.InSeason(ParkLegend.LakeSpirits, ParkDayPhase.Evening, ParkWeather.Rain));
        Assert.False(ParkLegends.InSeason(ParkLegend.LakeSpirits, ParkDayPhase.Day, ParkWeather.Sunny));
        Assert.True(ParkLegends.InSeason(ParkLegend.BurnedTower, ParkDayPhase.Morning, ParkWeather.Sunny));
        Assert.False(ParkLegends.InSeason(ParkLegend.BurnedTower, ParkDayPhase.Day, ParkWeather.Rain));
        Assert.False(ParkLegends.InSeason(ParkLegend.RegiAwakening, ParkDayPhase.Night, ParkWeather.Sunny));
    }

    // ── Groudon and Kyogre ───────────────────────────────────────────────────

    [Fact]
    public void With_Rayquaza_in_the_park_it_comes_down_and_beats_Groudon_and_Kyogre()
    {
        var life = Life([Groudon, Kyogre, Rayquaza]);
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.WeatherClash));
        var (journal, events) = Run(life, 0, 4 * 60_000);
        Assert.Contains(journal, line => line.Contains("Rayquaza came straight down out of the sky") && line.Contains("beat them both"));
        Assert.DoesNotContain(journal, line => line.Contains("won this round"));
        var announced = Assert.Single(events, h => h.Event is not null);
        Assert.Equal("Rayquaza Descends", announced.Event);
        Assert.True(announced.Secret);
        Assert.Equal(1, life.LegendCount(ParkLegend.WeatherClash));
    }

    [Fact]
    public void Without_Rayquaza_Groudon_and_Kyogre_simply_fight_and_one_wins()
    {
        var life = Life([Groudon, Kyogre]);
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.WeatherClash));
        var (journal, events) = Run(life, 0, 4 * 60_000);
        Assert.Contains(journal, line => line.Contains("land against sea") && line.Contains("won this round"));
        Assert.DoesNotContain(journal, line => line.Contains("out of the sky"));
        Assert.DoesNotContain(events, h => h.Event is not null);
    }

    [Fact]
    public void Groudon_and_Kyogre_find_each_other_at_the_shore_on_their_own()
    {
        var (settled, _) = Run([Groudon, Kyogre, Rayquaza], 3);
        Assert.Contains(settled, line => line.Contains("came straight down out of the sky"));
        Assert.DoesNotContain(settled, line => line.Contains("won this round"));
        var (plain, _) = Run([Groudon, Kyogre], 3);
        Assert.Contains(plain, line => line.Contains("won this round"));
    }

    [Fact]
    public void The_secret_is_announced_once_a_day_and_written_down_every_time()
    {
        var life = Life([Groudon, Kyogre, Rayquaza]);
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.WeatherClash));
        var (first, firstEvents) = Run(life, 0, 4 * 60_000);
        Assert.True(life.StartLegend(ParkLegend.WeatherClash));
        var (second, secondEvents) = Run(life, 4 * 60_000 + 200, 8 * 60_000);
        Assert.Contains(firstEvents, h => h.Event == "Rayquaza Descends");
        Assert.DoesNotContain(secondEvents, h => h.Event is not null);
        Assert.Contains(secondEvents, h => h.Text.Contains("came down from the sky"));
        Assert.Contains(second, line => line.Contains("out of the sky"));
        Assert.Equal(2, life.LegendCount(ParkLegend.WeatherClash));
        // The chronicle keeps it across visits.
        Assert.Equal(2, ParkChronicle.Load(life.SaveChronicle()).Count("legend:WeatherClash"));
    }

    [Fact]
    public void The_same_seed_plays_the_same_legend()
    {
        string[] Once()
        {
            var life = Life([Groudon, Kyogre, Rayquaza], seed: 11);
            life.Advance(0);
            life.StartLegend(ParkLegend.WeatherClash);
            return [.. Run(life, 0, 3 * 60_000).Journal];
        }
        Assert.Equal(Once(), Once());
    }

    // ── The other fights ─────────────────────────────────────────────────────

    [Fact]
    public void Giratina_comes_out_of_the_Distortion_World_when_Dialga_and_Palkia_fight()
    {
        ParkLifeResident dialga = Mon("Dialga", 483, ParkType.Steel, ParkType.Dragon), palkia = Mon("Palkia", 484, ParkType.Water, ParkType.Dragon);
        var (settled, events) = Run([dialga, palkia, Mon("Giratina", 487, ParkType.Ghost, ParkType.Dragon)], 2);
        Assert.Contains(settled, line => line.Contains("Giratina came out through the tear"));
        Assert.Contains(events, h => h.Event == "The Distortion World" && h.Secret);
        var (plain, _) = Run([dialga, palkia], 2);
        Assert.Contains(plain, line => line.Contains("fought again") || line.Contains("picked a fight"));
        Assert.DoesNotContain(plain, line => line.Contains("tear"));
    }

    [Fact]
    public void Kyurem_freezes_Reshiram_and_Zekrom_and_the_three_dragons_stand_together()
    {
        ParkLifeResident reshiram = Mon("Reshiram", 643, ParkType.Dragon, ParkType.Fire), zekrom = Mon("Zekrom", 644, ParkType.Dragon, ParkType.Electric);
        var life = Life([reshiram, zekrom, Mon("Kyurem", 646, ParkType.Dragon, ParkType.Ice)]);
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.TaoClash));
        var (journal, events) = Run(life, 0, 4 * 60_000);
        Assert.Contains(journal, line => line.Contains("Kyurem came out of a sudden cold") && line.Contains("three dragons"));
        Assert.Contains(events, h => h.Event == "The Three Dragons");
    }

    [Fact]
    public void Mew_and_Mewtwo_fight_and_neither_can_win()
    {
        var life = Life([Mon("Mewtwo", 150, ParkType.Psychic), Mon("Mew", 151, ParkType.Psychic)]);
        life.Advance(0);
        Assert.True(life.StartLegend(ParkLegend.MewAndMewtwo));
        var (journal, events) = Run(life, 0, 3 * 60_000);
        Assert.Contains(journal, line => line.Contains("Neither won"));
        Assert.DoesNotContain(journal, line => line.Contains("won this round") || line.Contains("picked a fight"));
        Assert.Contains(events, h => h.Event == "Neither Can Win");
    }

    // ── Gatherings ───────────────────────────────────────────────────────────

    private static readonly ParkLifeResident[] Regis =
    [
        Mon("Regigigas", 486, ParkType.Normal), Mon("Regirock", 377, ParkType.Rock), Mon("Regice", 378, ParkType.Ice), Mon("Registeel", 379, ParkType.Steel)
    ];

    [Fact]
    public void The_three_Regis_wake_Regigigas_once_a_day()
    {
        var (journal, events) = Run(Regis, 4);
        Assert.Equal(1, journal.Count(line => line.Contains("woke it from its long sleep")));
        Assert.Contains(events, h => h.Event == "Regigigas Awakens");
    }

    [Fact]
    public void Two_Regis_are_not_enough_and_nothing_happens_at_night()
    {
        var (missing, _) = Run(Regis[..3], 3);
        Assert.DoesNotContain(missing, line => line.Contains("long sleep"));
        var (night, _) = Run(Regis, 2, ParkDayPhase.Night);
        Assert.DoesNotContain(night, line => line.Contains("long sleep"));
    }

    [Fact]
    public void Ho_Oh_comes_down_among_the_beasts_on_a_clear_day_but_not_in_the_rain()
    {
        ParkLifeResident[] cast = [Mon("Ho-Oh", 250, ParkType.Fire, ParkType.Flying), Mon("Suicune", 245, ParkType.Water), Mon("Entei", 244, ParkType.Fire)];
        var (clear, events) = Run(cast, 3);
        Assert.Contains(clear, line => line.Contains("Burned Tower"));
        Assert.Contains(events, h => h.Event == "The Burned Tower");
        var (rain, _) = Run(cast, 2, weather: ParkWeather.Rain);
        Assert.DoesNotContain(rain, line => line.Contains("Burned Tower"));
    }

    [Fact]
    public void The_Lake_spirits_meet_at_dusk_only()
    {
        ParkLifeResident[] trio = [Mon("Uxie", 480, ParkType.Psychic), Mon("Mesprit", 481, ParkType.Psychic), Mon("Azelf", 482, ParkType.Psychic)];
        var (dusk, _) = Run(trio, 3, ParkDayPhase.Evening);
        Assert.Contains(dusk, line => line.Contains("knowledge, emotion and willpower"));
        var (day, _) = Run(trio, 2);
        Assert.DoesNotContain(day, line => line.Contains("knowledge, emotion and willpower"));
    }
}
