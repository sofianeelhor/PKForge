namespace PKForge.Domain;

/// <summary>The park's secret legends: rare moments from the games' own stories, each played once
/// in a while when the right Pokémon are in the park.</summary>
public enum ParkLegend
{
    /// <summary>Groudon and Kyogre clash at the shore; if Rayquaza is in the park, it comes down
    /// from the sky and beats them both (Emerald's Sootopolis).</summary>
    WeatherClash,
    /// <summary>Dialga and Palkia fight; if Giratina is in the park, it comes out of the
    /// Distortion World and throws them both down (Platinum's Spear Pillar).</summary>
    CreationClash,
    /// <summary>Reshiram and Zekrom fight; if Kyurem is in the park, it freezes them both, and the
    /// three dragons that were once one stand together for a moment.</summary>
    TaoClash,
    /// <summary>Mew and Mewtwo fight as equals, and neither can win (the first film).</summary>
    MewAndMewtwo,
    /// <summary>Regirock, Regice and Registeel gather round Regigigas and wake it (Snowpoint Temple).</summary>
    RegiAwakening,
    /// <summary>The legendary beasts lie down and Ho-Oh comes down among them, as when it brought
    /// them back from the fire of the Burned Tower.</summary>
    BurnedTower,
    /// <summary>Uxie, Mesprit and Azelf meet by the water at dusk.</summary>
    LakeSpirits,
}

/// <summary>The rules of the legends, by National Pokédex number: who steps in when two sworn
/// rivals fight, and who must be in the park for the gatherings.</summary>
public static class ParkLegends
{
    public const int Kyogre = 382, Groudon = 383, Rayquaza = 384, Dialga = 483, Palkia = 484, Giratina = 487,
        Reshiram = 643, Zekrom = 644, Kyurem = 646, Mewtwo = 150, Mew = 151, Regigigas = 486, HoOh = 250;

    /// <summary>The three who wake Regigigas; Regieleki and Regidrago come along when they are there.</summary>
    public static readonly IReadOnlyList<int> Regis = [377, 378, 379];
    public static readonly IReadOnlyList<int> NewRegis = [894, 895];
    /// <summary>Raikou, Entei and Suicune.</summary>
    public static readonly IReadOnlyList<int> Beasts = [243, 244, 245];
    /// <summary>Uxie, Mesprit and Azelf.</summary>
    public static readonly IReadOnlyList<int> LakeTrio = [480, 481, 482];

    /// <summary>The one who steps in when these two sworn rivals fight (when it is in the park), or null.</summary>
    public static int? Settler(int a, int b) => (Math.Min(a, b), Math.Max(a, b)) switch
    {
        (Kyogre, Groudon) => Rayquaza,
        (Dialga, Palkia) => Giratina,
        (Reshiram, Zekrom) => Kyurem,
        _ => null
    };

    /// <summary>The legend a fight between these two plays, if any.</summary>
    public static ParkLegend? FightOf(int a, int b) => (Math.Min(a, b), Math.Max(a, b)) switch
    {
        (Kyogre, Groudon) => ParkLegend.WeatherClash,
        (Dialga, Palkia) => ParkLegend.CreationClash,
        (Reshiram, Zekrom) => ParkLegend.TaoClash,
        (Mewtwo, Mew) => ParkLegend.MewAndMewtwo,
        _ => null
    };

    /// <summary>Whether a fight between these two is settled by a third, given who is in the park.</summary>
    public static bool SettledBy(int a, int b, IEnumerable<int> present, out int settler)
    {
        settler = Settler(a, b) ?? 0;
        return settler != 0 && present.Contains(settler);
    }

    /// <summary>Whether a gathering can happen with these species in the park.</summary>
    public static bool CanGather(ParkLegend legend, IReadOnlyCollection<int> present) => legend switch
    {
        ParkLegend.RegiAwakening => present.Contains(Regigigas) && Regis.All(present.Contains),
        ParkLegend.BurnedTower => present.Contains(HoOh) && Beasts.Any(present.Contains),
        ParkLegend.LakeSpirits => LakeTrio.All(present.Contains),
        _ => false
    };

    /// <summary>When a gathering may happen on its own: the part of the day and the sky it wants.</summary>
    public static bool InSeason(ParkLegend legend, ParkDayPhase phase, ParkWeather weather) => legend switch
    {
        ParkLegend.RegiAwakening => phase is ParkDayPhase.Morning or ParkDayPhase.Day,
        // Ho-Oh flies in the light of day, never through rain.
        ParkLegend.BurnedTower => phase is ParkDayPhase.Morning or ParkDayPhase.Day && weather is ParkWeather.Sunny or ParkWeather.Cloudy,
        ParkLegend.LakeSpirits => phase == ParkDayPhase.Evening,
        _ => phase != ParkDayPhase.Night
    };

    /// <summary>Its page in the notebook, once settled.</summary>
    public static string SceneOf(ParkLegend legend) => legend switch
    {
        ParkLegend.WeatherClash => "rayquaza",
        ParkLegend.CreationClash => "distortion",
        ParkLegend.TaoClash => "three-dragons",
        ParkLegend.MewAndMewtwo => "mew-mewtwo",
        ParkLegend.RegiAwakening => "regigigas",
        ParkLegend.BurnedTower => "burned-tower",
        _ => "lake-spirits"
    };

    /// <summary>The event's name, as announced.</summary>
    public static string Title(ParkLegend legend, bool settled = true) => legend switch
    {
        ParkLegend.WeatherClash => settled ? "Rayquaza Descends" : "Land Against Sea",
        ParkLegend.CreationClash => "The Distortion World",
        ParkLegend.TaoClash => "The Three Dragons",
        ParkLegend.MewAndMewtwo => "Neither Can Win",
        ParkLegend.RegiAwakening => "Regigigas Awakens",
        ParkLegend.BurnedTower => "The Burned Tower",
        _ => "The Lake Spirits"
    };
}

/// <summary>
/// The legends (see <see cref="ParkLegend"/>). Groudon and Kyogre meet at the shore, land against
/// sea, and fight; if Rayquaza is in the park it rises out of sight, comes straight down between
/// them, the ground shaking, and beats them both, then goes back up to its height. Giratina comes out
/// of a tear in the air when Dialga and Palkia fight, Kyurem out of a sudden cold when Reshiram and
/// Zekrom do. Mew and Mewtwo always end their fights in a draw. The Regis wake Regigigas, the
/// beasts lie down and Ho-Oh comes down among them, the Lake spirits meet at dusk. Each is
/// announced as a secret event the first time it plays in a day, and written in the journal and
/// the chronicle every time; the gatherings play at most once a day.
/// </summary>
public sealed partial class ParkLife
{
    /// <summary>Up and out of sight, straight up from where it stands.</summary>
    internal sealed record Ascend(int Milliseconds, float Height = SkyHigh) : Step;
    /// <summary>Straight down out of the sky onto that point, the ground shaking where it lands.</summary>
    internal sealed record Descend(ParkPoint At, int Milliseconds, float Height = SkyHigh, ParkEffectKind? Trail = null) : Step;
    /// <summary>The legend has played: counted in the chronicle, and today's is done.</summary>
    internal sealed record Legendary(ParkLegend Legend) : Step;

    private const float SkyHigh = 170;

    /// <summary>How many times the park has seen a legend (the chronicle keeps it).</summary>
    public int LegendCount(ParkLegend legend) { lock (_gate) return Chronicle.Count(LegendKey(legend)); }

    private static string LegendKey(ParkLegend legend) => $"legend:{legend}";
    private static string LegendDayKey(ParkLegend legend) => $"legend-day:{legend}";

    // Played today already: no fanfare the second time, and a gathering waits for tomorrow.
    private bool PlayedToday(ParkLegend legend) => Chronicle.Counts.TryGetValue(LegendDayKey(legend), out var day) && day == Today.DayNumber;

    // Free to take part: in the park, not playing with the player, not mid-evolution. A sleeper wakes,
    // a flyer comes down, a diver comes up.
    private static bool CanAnswer(ParkActor actor) =>
        !actor.Indoors && !actor.InGame && !actor.Hidden && !IsKeeper(actor.Resident.Id) && actor.Activity != Evolving;

    // One of that kind who can take part, the nearest; strict: not already with someone else.
    private ParkActor? Present(int species, ParkActor? near = null, bool strict = true) => _actors.Values
        .Where(a => a.Resident.Species == species && CanAnswer(a) &&
            (!strict || a.Troupe is null && a.PartnerId is null && a.RidingOn is null && a.Carrying is null))
        .OrderBy(a => near is null ? 0 : Distance(a.X, a.Y, near.X, near.Y)).FirstOrDefault();

    // The one who settles these two's fight, if it is here and can come.
    private ParkActor? Judge(ParkActor a, ParkActor b) =>
        ParkLegends.Settler(a.Resident.Species, b.Resident.Species) is { } species ? Present(species, a, strict: false) is { } judge && judge != a && judge != b ? judge : null : null;

    /// <summary>Told (under the park's lock: keep it short) each time a legend plays; <c>credit</c> is false
    /// for one staged by <see cref="StartLegend"/>, which never counts as witnessed.</summary>
    public Action<ParkLegend, bool>? LegendPlayed { get; set; }

    // Legends started by StartLegend and not played yet: their next play is not credited.
    private readonly HashSet<ParkLegend> _staged = [];

    private bool RunLegendStep(ParkActor actor, Step step)
    {
        if (step is not Legendary legendary) return false;
        Chronicle.Add(LegendKey(legendary.Legend));
        Chronicle.Counts[LegendDayKey(legendary.Legend)] = Today.DayNumber;
        LegendPlayed?.Invoke(legendary.Legend, !_staged.Remove(legendary.Legend));
        return true;
    }

    private void StartSky(ParkActor actor, Step step, long now)
    {
        switch (step)
        {
            case Ascend ascend:
                actor.StepUntil = now + ascend.Milliseconds;
                actor.Flight = null;
                actor.InFlight = true;
                actor.SetPose(ParkPose.Fly, now);
                _effects.Add(new(ParkEffectKind.Gust, actor.X, actor.Y, now));
                break;
            case Descend descend:
                actor.StepUntil = now + descend.Milliseconds;
                if (actor.Navigator.CanStand(descend.At.X, descend.At.Y)) { actor.X = descend.At.X; actor.Y = descend.At.Y; }
                actor.Flight = null;
                actor.InFlight = true;
                actor.Altitude = descend.Height;
                actor.FadeFrom = actor.FadeTo = 1; actor.FadeMs = 0;
                actor.SetPose(ParkPose.Fly, now);
                if (descend.Trail is { } trail) _effects.Add(new(trail, actor.X, actor.Y - 10, now));
                break;
        }
    }

    // In whole pixels: it rises slowly then fast, and falls fast then settles.
    private bool RunSky(ParkActor actor, Step step, long now)
    {
        switch (step)
        {
            case Ascend ascend:
            {
                var t = 1 - Math.Clamp((actor.StepUntil - now) / (float)ascend.Milliseconds, 0, 1);
                actor.Altitude = MathF.Round(ascend.Height * t * t);
                if (t < 1) return false;
                // Gone, high above the park: unseen until it comes down again.
                actor.FadeFrom = actor.FadeTo = 0; actor.FadeMs = 0;
                return true;
            }
            case Descend descend:
            {
                var t = 1 - Math.Clamp((actor.StepUntil - now) / (float)descend.Milliseconds, 0, 1);
                actor.Altitude = MathF.Round(descend.Height * (1 - t) * (1 - t));
                if (t < 1) return false;
                actor.Altitude = 0;
                actor.InFlight = false;
                actor.SetPose(ParkPose.Hop, now);
                _effects.Add(new(ParkEffectKind.Quake, actor.X, actor.Y, now));
                _effects.Add(new(ParkEffectKind.Gust, actor.X, actor.Y, now));
                return true;
            }
        }
        return true;
    }

    // ── When they happen ─────────────────────────────────────────────────────

    // Which legends this one could start right now, the clash first.
    private IEnumerable<ParkLegend> LegendsFor(ParkActor actor)
    {
        var species = actor.Resident.Species;
        if (species == ParkLegends.Groudon && Present(ParkLegends.Kyogre, actor) is { } kyogre &&
            Now - _foughtAt.GetValueOrDefault(PairKey(actor, kyogre), long.MinValue / 2) >= FightAgain)
            yield return ParkLegend.WeatherClash;
        foreach (var legend in new[] { ParkLegend.RegiAwakening, ParkLegend.BurnedTower, ParkLegend.LakeSpirits })
        {
            IReadOnlyList<int> leads = legend switch
            {
                ParkLegend.RegiAwakening => ParkLegends.Regis,
                ParkLegend.BurnedTower => [ParkLegends.HoOh],
                _ => ParkLegends.LakeTrio
            };
            if (!leads.Contains(species) || PlayedToday(legend) || !ParkLegends.InSeason(legend, Phase, Weather)) continue;
            var here = _actors.Values.Where(CanAnswer).Select(a => a.Resident.Species).ToHashSet();
            if (ParkLegends.CanGather(legend, here)) yield return legend;
        }
    }

    private void LegendWeights(ParkActor actor, Dictionary<Activity, float> weights)
    {
        if (Phase == ParkDayPhase.Night || !IsLegendary(actor.Resident.Species)) return;
        // Checked now and then: a legend is rare.
        if (actor.Random.Next(3) > 0 || !LegendsFor(actor).Any()) return;
        weights[Activity.Legend] = 5;
    }

    private static bool IsLegendary(int species) => species is ParkLegends.Groudon or ParkLegends.HoOh ||
        ParkLegends.Regis.Contains(species) || ParkLegends.LakeTrio.Contains(species);

    private bool PlanLegend(ParkActor actor, long now)
    {
        foreach (var legend in LegendsFor(actor).ToArray())
            if (PlanLegend(actor, legend, now)) return true;
        return false;
    }

    private bool PlanLegend(ParkActor lead, ParkLegend legend, long now)
    {
        switch (legend)
        {
            case ParkLegend.WeatherClash:
                return Present(ParkLegends.Kyogre, lead) is { } kyogre && PlanWeatherClash(lead, kyogre, now);
            case ParkLegend.RegiAwakening:
                return PlanRegis(lead, now);
            case ParkLegend.BurnedTower:
                return PlanBurnedTower(lead, now);
            case ParkLegend.LakeSpirits:
                return PlanLakeSpirits(lead, now);
            default:
            {
                // A fight between two sworn rivals on land: the same as when they meet.
                var (first, second) = legend switch
                {
                    ParkLegend.CreationClash => (ParkLegends.Dialga, ParkLegends.Palkia),
                    ParkLegend.TaoClash => (ParkLegends.Reshiram, ParkLegends.Zekrom),
                    _ => (ParkLegends.Mewtwo, ParkLegends.Mew)
                };
                var other = lead.Resident.Species == first ? second : first;
                if (Present(other, lead) is not { } rival || Beside(lead, rival) is not { } meet) return false;
                _foughtAt[PairKey(lead, rival)] = now;
                if (Judge(lead, rival) is { } judge && PlanSettled(lead, rival, judge, now)) return true;
                Interrupt(rival);
                lead.PartnerId = rival.Resident.Id; rival.PartnerId = lead.Resident.Id;
                Add(rival, new Face(lead.Resident.Id), new Act(ParkPose.Idle, 20000, Emote: ParkEmote.Anger), new Release());
                PlanPair(lead, rival, ParkPairKind.Rivals, meet);
                return true;
            }
        }
    }

    /// <summary>Plays a legend now if the Pokémon it needs are in the park, whatever the time,
    /// the sky or the day (a gathering still needs its whole cast): for tests and diagnostics.</summary>
    /// <returns>False when the cast is not all there, or there is no room for it.</returns>
    public bool StartLegend(ParkLegend legend) { lock (_gate) return StartLegendCore(legend); }

    private bool StartLegendCore(ParkLegend legend)
    {
        IReadOnlyList<int> leads = legend switch
        {
            ParkLegend.WeatherClash => [ParkLegends.Groudon],
            ParkLegend.CreationClash => [ParkLegends.Dialga, ParkLegends.Palkia],
            ParkLegend.TaoClash => [ParkLegends.Reshiram, ParkLegends.Zekrom],
            ParkLegend.MewAndMewtwo => [ParkLegends.Mewtwo, ParkLegends.Mew],
            ParkLegend.RegiAwakening => ParkLegends.Regis,
            ParkLegend.BurnedTower => [ParkLegends.HoOh],
            _ => ParkLegends.LakeTrio
        };
        foreach (var lead in _actors.Values.Where(a => leads.Contains(a.Resident.Species) && CanAnswer(a)).ToArray())
        {
            if (legend is ParkLegend.RegiAwakening or ParkLegend.BurnedTower or ParkLegend.LakeSpirits &&
                !ParkLegends.CanGather(legend, _actors.Values.Where(CanAnswer).Select(a => a.Resident.Species).ToHashSet())) return false;
            Interrupt(lead);
            lead.RoutinePlan = false;
            if (!PlanLegend(lead, legend, Now)) continue;
            _staged.Add(legend);
            return true;
        }
        return false;
    }

    // The fanfare: a secret event the first time today, a moment worth a look after that.
    // The first time today the page announces it over the park: the cast holds still that long, a
    // standoff, so the player sees the whole thing once the announcement is over.
    private const int AnnouncedFor = 9000;

    private int Standoff(ParkLegend legend) => PlayedToday(legend) ? 0 : AnnouncedFor;

    private Spotlight Fanfare(ParkLegend legend, string text, bool settled = true) => PlayedToday(legend)
        ? new Spotlight(text, 3, 40_000, Scene: ParkLegends.SceneOf(legend))
        : new Spotlight(text, 3, 40_000, ParkLegends.Title(legend, settled), Secret: true, Scene: ParkLegends.SceneOf(legend));

    // Where a flyer can come down near a point: the first place it can stand, round about.
    private static ParkPoint? LandingNear(ParkActor flyer, ParkPoint near, params (float Dx, float Dy)[] around)
    {
        foreach (var (dx, dy) in around)
            if (flyer.Navigator.CanStand(near.X + dx, near.Y + dy)) return new(near.X + dx, near.Y + dy);
        return null;
    }

    // Back to its height when it is done: a place to land at home, or where it rose from.
    private ParkPoint HomeLanding(ParkActor actor) =>
        FreePoint(actor.Navigator, actor.Random, actor, land: true, place: HomePlace(actor.Resident)) ?? new ParkPoint(actor.X, actor.Y);

    // ── Groudon and Kyogre ───────────────────────────────────────────────────

    // Groudon on the shore, Kyogre in the water in front of it; Rayquaza, if it is here, from the sky.
    private bool PlanWeatherClash(ParkActor groudon, ParkActor kyogre, long now)
    {
        var shores = _map.Spots.Where(s => s.Kind == ParkSpotKind.Shore && groudon.Navigator.CanStand(s.X, s.Y) &&
                groudon.Navigator.Connected(new(groudon.X, groudon.Y), new(s.X, s.Y)))
            .OrderBy(s => Distance(s.X, s.Y, groudon.X, groudon.Y) + groudon.Random.Next(120)).ToArray();
        // Where Kyogre has open water in front first.
        bool Clear(ParkSpot s) => (WaterBy(kyogre, s) ?? SeaFront(kyogre, s)) is { } e && OpenWater(kyogre, new(s.X, s.Y), e) != e;
        foreach (var shore in shores.Where(Clear).Concat(shores.Where(s => !Clear(s))))
        {
            if ((WaterBy(kyogre, shore) ?? SeaFront(kyogre, shore)) is not { } edge) continue;
            var land = new ParkPoint(shore.X, shore.Y);
            // Out in open water facing the shore, clear of the jetty and the boats: a giant needs room.
            var front = OpenWater(kyogre, land, edge);
            if (!kyogre.Navigator.Connected(new(kyogre.X, kyogre.Y), front)) continue;
            var judge = Judge(groudon, kyogre);
            ParkPoint? sky = null;
            if (judge is not null)
            {
                // To one side of Groudon along the shore, never on top of it.
                var length = MathF.Max(1, Distance(land.X, land.Y, front.X, front.Y));
                float wx = (front.X - land.X) / length, wy = (front.Y - land.Y) / length, sx = -wy, sy = wx;
                sky = LandingNear(judge, land, (sx * 40 - wx * 6, sy * 40 - wy * 6), (-sx * 40 - wx * 6, -sy * 40 - wy * 6),
                    (sx * 34 - wx * 18, sy * 34 - wy * 18), (-sx * 34 - wx * 18, -sy * 34 - wy * 18), (sx * 48, sy * 48), (-sx * 48, -sy * 48));
                if (sky is null) judge = null;
            }
            _foughtAt[PairKey(groudon, kyogre)] = now;
            Interrupt(kyogre);
            if (judge is not null) Interrupt(judge);
            ParkActor[] cast = judge is null ? [groudon, kyogre] : [groudon, kyogre, judge];
            var middle = new ParkPoint((land.X + front.X) / 2, (land.Y + front.Y) / 2);
            var script = new Script(cast, a => a == groudon ? Toward(land, front) : a == kyogre ? Toward(front, land) : Toward(sky!.Value, middle));
            if (judge is not null && Standoff(ParkLegend.WeatherClash) is > 0 and var hold)
                script.Beat(hold, a => a == groudon ? (ParkPose.Idle, ParkEmote.Anger) : a == kyogre ? (ParkPose.Float, ParkEmote.Anger) : null);
            string g = groudon.Resident.Name, k = kyogre.Resident.Name;
            // Squaring up: the ground smoulders under one, the sea heaves round the other.
            script.Then(groudon, new Spark(ParkEffectKind.Burn));
            script.Then(kyogre, new Spark(ParkEffectKind.Wave));
            script.Beat(1400, a => a == groudon ? (ParkPose.Charge, ParkEmote.Anger) : a == kyogre ? (ParkPose.Float, ParkEmote.Anger) : null);
            script.Then(groudon, new Spark(ParkEffectKind.Quake));
            script.Then(kyogre, new Spark(ParkEffectKind.Burn));
            script.Beat(900, a => a == groudon ? (ParkPose.Attack, ParkEmote.None) : a == kyogre ? (ParkPose.Hurt, ParkEmote.None) : null);
            script.Then(groudon, new Spark(ParkEffectKind.Splash));
            script.Then(kyogre, new Spark(ParkEffectKind.Wave));
            script.Beat(900, a => a == kyogre ? (ParkPose.Attack, ParkEmote.None) : a == groudon ? (ParkPose.Hurt, ParkEmote.None) : null);
            string journal;
            ParkSocialEventKind kind;
            if (judge is { } rayquaza && sky is { } down)
            {
                var r = rayquaza.Resident.Name;
                // A shadow over them both: they look up, and it comes straight down between them.
                script.Beat(1100, a => a == rayquaza ? null : (ParkPose.LookUp, ParkEmote.Exclaim));
                script.Replace(rayquaza, new Descend(down, 1100, Trail: ParkEffectKind.Streak));
                script.Beat(1300, a => a == rayquaza ? (ParkPose.Pose, ParkEmote.Anger) : (ParkPose.Cringe, ParkEmote.Sweat));
                script.Then(groudon, new Spark(ParkEffectKind.Zap));
                script.Beat(900, a => a == rayquaza ? (ParkPose.Attack, ParkEmote.None) : a == groudon ? (ParkPose.Hurt, ParkEmote.Exclaim) : (ParkPose.Cringe, ParkEmote.None));
                script.Then(kyogre, new Spark(ParkEffectKind.Zap));
                script.Then(rayquaza, new Spark(ParkEffectKind.Quake));
                script.Beat(900, a => a == rayquaza ? (ParkPose.Attack, ParkEmote.None) : a == kyogre ? (ParkPose.Hurt, ParkEmote.Exclaim) : (ParkPose.Hurt, ParkEmote.None));
                script.Beat(1600, a => a == rayquaza ? (ParkPose.Pose, ParkEmote.None) : a == groudon ? (ParkPose.Tumble, ParkEmote.Sweat) : (ParkPose.Hurt, ParkEmote.Sweat));
                script.Then(groudon, new Label($"Beaten by {r}", "Embarrassed"), new Act(ParkPose.Idle, 2400, (Toward(land, front) + 4) % 8, ParkEmote.Ellipsis));
                script.Then(kyogre, new Label($"Beaten by {r}", "Embarrassed"), new Submerge(true), new Act(ParkPose.Float, 8000), new Submerge(false));
                script.Then(rayquaza, new Label("Going back up to the sky", "Calm"), new Act(ParkPose.Idle, 900), new Ascend(1300),
                    new Act(ParkPose.Idle, 1500), new Descend(HomeLanding(rayquaza), 1500), new Label("Back on its height", "Calm"), new Act(ParkPose.Idle, 2000));
                journal = $"{g} and {k} met at the shore and fought, land against sea, until {r} came straight down out of the sky between them " +
                    $"and beat them both. {r} went back up without a word. {g} and {k} have been very quiet since.";
                kind = ParkSocialEventKind.Deescalation;
                script.Then(rayquaza, new Journal(journal, groudon.Resident.Id, kind));
            }
            else
            {
                var groudonWins = groudon.Random.Next(2) == 0;
                var (winner, loser) = groudonWins ? (groudon, kyogre) : (kyogre, groudon);
                script.Then(winner, new Spark(winner == groudon ? ParkEffectKind.Quake : ParkEffectKind.Wave));
                script.Beat(900, a => a == winner ? (ParkPose.Attack, ParkEmote.None) : (ParkPose.Hurt, ParkEmote.Exclaim));
                script.Then(loser, new Spark(winner == groudon ? ParkEffectKind.Burn : ParkEffectKind.Splash));
                script.Beat(1600, a => a == winner ? (a == kyogre ? ParkPose.Float : ParkPose.Pose, ParkEmote.Sparkle)
                    : (a == kyogre ? ParkPose.Hurt : ParkPose.Tumble, ParkEmote.Sweat));
                if (loser == kyogre) script.Then(kyogre, new Submerge(true), new Act(ParkPose.Float, 6000), new Submerge(false));
                else script.Then(groudon, new Act(ParkPose.Idle, 2000, Emote: ParkEmote.Anger));
                journal = groudonWins
                    ? $"{g} and {k} met at the shore and fought, land against sea. {g} won this round, and the shore is still steaming."
                    : $"{g} and {k} met at the shore and fought, land against sea. {k} won this round, and {g} went home soaked.";
                kind = ParkSocialEventKind.Conflict;
                script.Then(groudon, new Journal(journal, kyogre.Resident.Id, kind));
            }
            var places = new Dictionary<ParkActor, ParkPoint> { [groudon] = land, [kyogre] = front };
            var legend = ParkLegend.WeatherClash;
            var fanfare = judge is null
                ? new Spotlight($"{g} and {k} are fighting at the shore!", 2, 30_000, Scene: "land-sea")
                : Fanfare(legend, $"{judge.Resident.Name} came down from the sky to stop {g} and {k}!");
            Cast(groudon, cast, cast.Length, now, (member, _, troupe) => member == judge
                ?
                [
                    new Label($"Hearing {g} and {k} from far away", "Determined"), new Act(ParkPose.LookUp, 900, 4, ParkEmote.Exclaim),
                    new Ascend(1300), new Label($"High above {g} and {k}", "Determined"), new Muster(troupe), .. script.For(member)
                ]
                :
                [
                    new Label(member == groudon ? $"Marching down to the sea to face {k}" : $"Rising out of the sea to face {g}", "Furious"),
                    new GoTo(places[member], member == kyogre ? .9f : 1.2f), new Muster(troupe),
                    .. member == groudon ? new Step[] { fanfare, new Legendary(legend) } : [],
                    new Label(member == groudon ? $"Fighting {k}" : $"Fighting {g}", "Furious"), .. script.For(member)
                ]);
            return true;
        }
        return false;
    }

    // Further out from the water's edge, the same way, as far as open water goes (up to 64 px out):
    // water all round, so it is not tucked under a jetty or a boat. The edge itself if none is.
    private ParkPoint OpenWater(ParkActor swimmer, ParkPoint land, ParkPoint edge)
    {
        var length = MathF.Max(1, Distance(land.X, land.Y, edge.X, edge.Y));
        float wx = (edge.X - land.X) / length, wy = (edge.Y - land.Y) / length;
        bool Open(float x, float y) => swimmer.Navigator.CanStand(x, y) &&
            new[] { (-16f, 0f), (16f, 0f), (0f, -14f), (0f, 14f) }.All(d => _map.TerrainAt(x + d.Item1, y + d.Item2) == ParkTerrain.Water);
        for (var d = 64f; d >= 36; d -= 6)
        {
            var x = land.X + wx * d; var y = land.Y + wy * d;
            if (x < 16 || y < 16 || x > _map.Width - 16 || y > _map.Height - 16 || !Open(x, y)) continue;
            return new(x, y);
        }
        return edge;
    }

    // The sea in front of a coast spot, for a giant that cannot come close in (a little further out).
    private ParkPoint? SeaFront(ParkActor swimmer, ParkSpot shore)
    {
        var cell = swimmer.Navigator.CellNear(shore.X, shore.Y + 30);
        if (cell < 0) return null;
        var water = swimmer.Navigator.Center(cell);
        return Distance(water.X, water.Y, shore.X, shore.Y) <= 64 ? water : null;
    }

    // ── Two sworn rivals, and the third who stops them ───────────────────────

    // Dialga and Palkia (Giratina), Reshiram and Zekrom (Kyurem): they square up, the third appears
    // between them, and that is the end of the fight.
    private bool PlanSettled(ParkActor a, ParkActor b, ParkActor judge, long now)
    {
        ParkActor[] pair = [a, b];
        ParkPoint Place(ParkPoint middle, int i) => new(middle.X + (i == 0 ? -17 : 17), middle.Y);
        if (Stage(a, pair, Place) is not { } stage) return false;
        if (LandingNear(judge, stage, (0, 28), (0, -28), (0, 22), (-44, 0), (44, 0)) is not { } at) return false;
        var legend = ParkLegends.FightOf(a.Resident.Species, b.Resident.Species) ?? ParkLegend.CreationClash;
        var giratina = legend == ParkLegend.CreationClash;
        if (a.PartnerId is not null) Interrupt(a);
        a.PartnerId = null;
        Interrupt(b);
        Interrupt(judge);
        ParkActor[] cast = [a, b, judge];
        var places = new[] { Place(stage, 0), Place(stage, 1) };
        var script = new Script(cast, m => m == a ? 2 : m == b ? 6 : Toward(at, stage));
        if (Standoff(legend) is > 0 and var hold) script.Beat(hold, m => m == judge ? null : (ParkPose.Idle, ParkEmote.Anger));
        string me = a.Resident.Name, them = b.Resident.Name, j = judge.Resident.Name;
        var (myBlow, theirBlow) = legend == ParkLegend.TaoClash
            ? (a.Resident.Species == ParkLegends.Reshiram ? ParkEffectKind.Burn : ParkEffectKind.Zap, a.Resident.Species == ParkLegends.Reshiram ? ParkEffectKind.Zap : ParkEffectKind.Burn)
            : (ParkEffectKind.Psychic, ParkEffectKind.Psychic);
        var arrival = giratina ? ParkEffectKind.Rift : ParkEffectKind.Glaciate;
        script.Beat(1200, m => m == judge ? null : (ParkPose.Idle, ParkEmote.Anger));
        script.Then(b, new Spark(myBlow));
        script.Beat(900, m => m == a ? (ParkPose.Attack, ParkEmote.None) : m == b ? (ParkPose.Hurt, ParkEmote.None) : null);
        script.Then(a, new Spark(theirBlow));
        script.Beat(900, m => m == b ? (ParkPose.Attack, ParkEmote.None) : m == a ? (ParkPose.Hurt, ParkEmote.None) : null);
        script.Then(a, new Spark(myBlow));
        script.Then(b, new Spark(theirBlow));
        script.Beat(900, m => m == judge ? null : (ParkPose.Attack, ParkEmote.Anger));
        // The third comes out of nowhere between them.
        script.Then(judge, new Spark(arrival), new Fade(1, 800));
        script.Beat(1300, m => m == judge ? (ParkPose.Pose, ParkEmote.Anger) : (ParkPose.Cringe, ParkEmote.Exclaim));
        string journal;
        if (giratina)
        {
            script.Then(a, new Spark(ParkEffectKind.Ghost));
            script.Beat(900, m => m == judge ? (ParkPose.Attack, ParkEmote.None) : m == a ? (ParkPose.Hurt, ParkEmote.Exclaim) : (ParkPose.Cringe, ParkEmote.None));
            script.Then(b, new Spark(ParkEffectKind.Ghost));
            script.Then(judge, new Spark(ParkEffectKind.Quake));
            script.Beat(900, m => m == judge ? (ParkPose.Attack, ParkEmote.None) : m == b ? (ParkPose.Hurt, ParkEmote.Exclaim) : (ParkPose.Hurt, ParkEmote.None));
            script.Beat(1600, m => m == judge ? (ParkPose.Pose, ParkEmote.None) : (ParkPose.Tumble, ParkEmote.Sweat));
            script.Then(judge, new Spark(ParkEffectKind.Rift), new Fade(0, 700), new Act(ParkPose.Idle, 800), new Blink(new(judge.X, judge.Y)), new Fade(1, 700),
                new Act(ParkPose.Idle, 1200, Emote: ParkEmote.Ellipsis));
            journal = $"{me} and {them} fought until the air between them began to tear. {j} came out through the tear, threw them both to the ground " +
                "and went back the way it came. Time and space have behaved themselves since.";
        }
        else
        {
            // Frozen where they stand, then the three of them together, as they once were one.
            script.Then(a, new Spark(ParkEffectKind.Frost));
            script.Then(b, new Spark(ParkEffectKind.Frost));
            script.Beat(1600, m => m == judge ? (ParkPose.Charge, ParkEmote.None) : (ParkPose.Cringe, ParkEmote.None));
            script.Beat(2400, m => m == judge ? (ParkPose.Idle, ParkEmote.None) : (ParkPose.Cringe, ParkEmote.Ellipsis));
            script.Then(a, new Spark(ParkEffectKind.Frost));
            script.Then(b, new Spark(ParkEffectKind.Frost));
            script.Beat(1000, m => m == judge ? (ParkPose.Idle, ParkEmote.None) : (ParkPose.Hop, ParkEmote.Exclaim));
            script.Then(a, new Face(judge.Resident.Id));
            script.Then(b, new Face(judge.Resident.Id));
            script.Then(judge, new Act(ParkPose.Nod, 1800, Emote: ParkEmote.Ellipsis), new Spark(ParkEffectKind.Glaciate), new Fade(0, 700),
                new Act(ParkPose.Idle, 800), new Blink(new(judge.X, judge.Y)), new Fade(1, 700));
            script.Then(a, new Act(ParkPose.Nod, 1800, Emote: ParkEmote.Ellipsis));
            script.Then(b, new Act(ParkPose.Nod, 1800, Emote: ParkEmote.Ellipsis));
            journal = $"{me} and {them} were fighting when {j} came out of a sudden cold and froze them both where they stood. " +
                "For a moment the three dragons stood together, as they did long ago, when they were one.";
        }
        script.Then(a, new Label($"Stopped by {j}", "Embarrassed"), new Act(ParkPose.Idle, 2000, 6, ParkEmote.Ellipsis));
        script.Then(b, new Label($"Stopped by {j}", "Embarrassed"), new Act(ParkPose.Idle, 2000, 2, ParkEmote.Ellipsis));
        script.Then(judge, new Journal(journal, a.Resident.Id, ParkSocialEventKind.Deescalation));
        var text = giratina ? $"{j} tore through the air to stop {me} and {them}!" : $"{j} froze {me} and {them} where they stood!";
        var fanfare = Fanfare(legend, text);
        Cast(a, cast, 3, now, (member, i, troupe) => member == judge
            ?
            [
                new Label(giratina ? "Stirring in the Distortion World" : "Feeling a pull it cannot explain", "Determined"),
                new Spark(arrival), new Fade(0, 600), new Act(ParkPose.Idle, 700), new Blink(at), new Label($"Watching {me} and {them}", "Determined"),
                new Muster(troupe), .. script.For(member)
            ]
            :
            [
                new Label(member == a ? $"Squaring up to {them}" : $"Squaring up to {me}", "Furious"), new GoTo(places[i], 1.4f), new Muster(troupe),
                .. member == a ? new Step[] { fanfare, new Legendary(legend) } : [],
                new Label(member == a ? $"Fighting {them}" : $"Fighting {me}", "Furious"), .. script.For(member)
            ]);
        return true;
    }

    // ── Gatherings ───────────────────────────────────────────────────────────

    // Regirock, Regice and Registeel round Regigigas, each in turn, and it wakes.
    private bool PlanRegis(ParkActor lead, long now)
    {
        if (Present(ParkLegends.Regigigas, lead) is not { } gigas) return false;
        var regis = ParkLegends.Regis.Concat(ParkLegends.NewRegis).Select(s => s == lead.Resident.Species ? lead : Present(s, lead)).OfType<ParkActor>()
            .Where(r => r != gigas).ToArray();
        if (regis.Length < ParkLegends.Regis.Count) return false;
        ParkActor[] cast = [gigas, .. regis];
        (float Dx, float Dy)[] ring = [(0, 0), (-28, 4), (28, 4), (0, -24), (-24, 22), (24, 22)];
        ParkPoint Place(ParkPoint middle, int i) => new(middle.X + ring[i].Dx, middle.Y + ring[i].Dy);
        if (Stage(gigas, cast, Place) is not { } stage) return false;
        var places = cast.Select((m, i) => (m, Place(stage, i))).ToDictionary(p => p.m, p => p.Item2);
        var script = new Script(cast, m => m == gigas ? 0 : Toward(places[m], stage));
        if (Standoff(ParkLegend.RegiAwakening) is > 0 and var hold) script.Beat(hold, m => m == gigas ? (ParkPose.Sleep, ParkEmote.None) : (ParkPose.Idle, ParkEmote.None));
        script.Beat(1600, m => m == gigas ? (ParkPose.Sleep, ParkEmote.None) : (ParkPose.LookUp, ParkEmote.None));
        foreach (var regi in regis)
        {
            var spark = regi.Resident.Species switch { 377 => ParkEffectKind.Dirt, 378 => ParkEffectKind.Frost, 379 => ParkEffectKind.Shine, 894 => ParkEffectKind.Zap, _ => ParkEffectKind.Burn };
            script.Then(regi, new Spark(spark));
            script.Beat(900, m => m == regi ? (ParkPose.Charge, ParkEmote.None) : m == gigas ? (ParkPose.Sleep, ParkEmote.None) : null);
        }
        script.Then(gigas, new Spark(ParkEffectKind.Sparkle));
        script.Beat(1400, m => m == gigas ? (ParkPose.Wake, ParkEmote.Exclaim) : (ParkPose.Idle, ParkEmote.Exclaim));
        script.Then(gigas, new Spark(ParkEffectKind.Quake));
        script.Beat(1600, m => m == gigas ? (ParkPose.Pose, ParkEmote.None) : (ParkPose.Cringe, ParkEmote.None));
        script.Then(gigas, new Spark(ParkEffectKind.Quake));
        script.Beat(1400, m => m == gigas ? (ParkPose.Attack, ParkEmote.None) : (ParkPose.Nod, ParkEmote.Sparkle));
        string g = gigas.Resident.Name;
        var names = Names(regis);
        script.Then(gigas, new Label("Awake after a very long sleep", "Determined"), new Act(ParkPose.Idle, 1800, Emote: ParkEmote.Ellipsis),
            new Journal($"{names} gathered round {g} and woke it from its long sleep. When it took its first step, the whole park shook.", regis[0].Resident.Id, ParkSocialEventKind.Bond));
        foreach (var regi in regis) script.Then(regi, new Gain(ParkNeed.Social, 12));
        var legend = ParkLegend.RegiAwakening;
        var fanfare = Fanfare(legend, $"{names} are waking {g}!");
        Cast(lead, cast, cast.Length, now, (member, _, troupe) =>
        [
            new Label(member == gigas ? "Standing very still" : $"Going to wake {g}", member == gigas ? "Calm" : "Determined"),
            new GoTo(places[member], .9f), new Muster(troupe),
            .. member == gigas ? new Step[] { fanfare, new Legendary(legend) } : [],
            .. script.For(member)
        ]);
        return true;
    }

    // The beasts lie down in a ring; Ho-Oh comes down among them in a burst of color and they rise.
    private bool PlanBurnedTower(ParkActor hoOh, long now)
    {
        var beasts = ParkLegends.Beasts.Select(s => Present(s, hoOh)).OfType<ParkActor>().Where(b => Free(b)).ToArray();
        if (beasts.Length == 0) return false;
        (float Dx, float Dy)[] ring = [(-30, 6), (30, 6), (0, 26)];
        ParkPoint Place(ParkPoint middle, int i) => new(middle.X + ring[i].Dx, middle.Y + ring[i].Dy);
        if (Stage(beasts[0], beasts, Place) is not { } stage || !hoOh.Navigator.CanStand(stage.X, stage.Y)) return false;
        Interrupt(hoOh);
        ParkActor[] cast = [hoOh, .. beasts];
        var places = beasts.Select((m, i) => (m, Place(stage, i))).ToDictionary(p => p.m, p => p.Item2);
        var script = new Script(cast, m => m == hoOh ? 0 : Toward(places[m], stage));
        if (Standoff(ParkLegend.BurnedTower) is > 0 and var hold) script.Beat(hold, m => m == hoOh ? null : (ParkPose.Sleep, ParkEmote.None));
        // Lying as if in the ashes, until it comes.
        script.Beat(2200, m => m == hoOh ? null : (ParkPose.Sleep, ParkEmote.None));
        script.Beat(1500, m => m == hoOh ? null : (ParkPose.Sleep, ParkEmote.None));
        script.Replace(hoOh, new Descend(stage, 1500, Trail: ParkEffectKind.Rainbow));
        script.Then(hoOh, new Spark(ParkEffectKind.Burn));
        script.Beat(1400, m => m == hoOh ? (ParkPose.Pose, ParkEmote.None) : (ParkPose.Wake, ParkEmote.Exclaim));
        foreach (var beast in beasts)
        {
            var spark = beast.Resident.Species switch { 243 => ParkEffectKind.Zap, 244 => ParkEffectKind.Burn, _ => ParkEffectKind.Splash };
            script.Then(beast, new Spark(spark));
        }
        script.Beat(1600, m => m == hoOh ? (ParkPose.Idle, ParkEmote.None) : (ParkPose.Pose, ParkEmote.Sparkle));
        script.Beat(1400, m => m == hoOh ? (ParkPose.Nod, ParkEmote.None) : (ParkPose.Nod, ParkEmote.Heart));
        string h = hoOh.Resident.Name;
        var names = Names(beasts);
        script.Then(hoOh, new Spark(ParkEffectKind.Rainbow), new Ascend(1500), new Act(ParkPose.Idle, 1200), new Descend(HomeLanding(hoOh), 1500),
            new Journal(beasts.Length == 1
                ? $"{names} lay down as if in the ashes of the Burned Tower. {h} came down beside it in a burst of color, and it rose again."
                : $"{names} lay down as if in the ashes of the Burned Tower. {h} came down among them in a burst of color, and they rose again, as they did long ago.",
                beasts[0].Resident.Id, ParkSocialEventKind.Bond));
        var legend = ParkLegend.BurnedTower;
        var fanfare = Fanfare(legend, $"{h} came down among {names}!");
        Cast(hoOh, cast, cast.Length, now, (member, _, troupe) => member == hoOh
            ?
            [
                new Label("Looking down from far above", "Calm"), new Act(ParkPose.LookUp, 900, 4), new Ascend(1300), new Muster(troupe),
                fanfare, new Legendary(legend), .. script.For(member)
            ]
            :
            [
                new Label("Called by something it remembers", "Calm"), new GoTo(places[member]), new Muster(troupe),
                new Label("Lying down, as long ago", "Calm"), .. script.For(member)
            ]);
        return true;
    }

    // Knowledge, emotion and willpower meet at dusk, and the whole park feels it.
    private bool PlanLakeSpirits(ParkActor lead, long now)
    {
        var trio = ParkLegends.LakeTrio.Select(s => s == lead.Resident.Species ? lead : Present(s, lead)).OfType<ParkActor>().ToArray();
        if (trio.Length < 3 || trio.Any(m => m != lead && !Free(m))) return false;
        (float Dx, float Dy)[] ring = [(0, -16), (-18, 10), (18, 10)];
        ParkPoint Place(ParkPoint middle, int i) => new(middle.X + ring[i].Dx, middle.Y + ring[i].Dy);
        // By the water if they can, else where they are.
        ParkPoint? stage = null;
        foreach (var shore in _map.Spots.Where(s => s.Kind == ParkSpotKind.Shore).OrderBy(s => Distance(s.X, s.Y, lead.X, lead.Y)).Take(4))
        {
            var middle = new ParkPoint(shore.X, shore.Y - 14);
            if (trio.Select((m, i) => (m, Place(middle, i))).All(p => p.m.Navigator.CanStand(p.Item2.X, p.Item2.Y) &&
                    p.m.Navigator.Connected(new(p.m.X, p.m.Y), p.Item2) && !Crowded(null, p.Item2.X, p.Item2.Y, 6)))
            { stage = middle; break; }
        }
        stage ??= Stage(lead, trio, Place);
        if (stage is not { } at) return false;
        var places = trio.Select((m, i) => (m, Place(at, i))).ToDictionary(p => p.m, p => p.Item2);
        var script = new Script(trio, m => Toward(places[m], at));
        if (Standoff(ParkLegend.LakeSpirits) is > 0 and var hold) script.Beat(hold, _ => (ParkPose.Idle, ParkEmote.Ellipsis));
        var (uxie, mesprit, azelf) = (trio[0], trio[1], trio[2]);
        script.Beat(1200, m => (ParkPose.Idle, ParkEmote.None));
        script.Then(uxie, new Spark(ParkEffectKind.Psychic));
        script.Beat(1000, m => m == uxie ? (ParkPose.LookUp, ParkEmote.Ellipsis) : null);
        script.Then(mesprit, new Spark(ParkEffectKind.Hearts));
        script.Beat(1000, m => m == mesprit ? (ParkPose.Hop, ParkEmote.Heart) : null);
        script.Then(azelf, new Spark(ParkEffectKind.Aura));
        script.Beat(1000, m => m == azelf ? (ParkPose.Pose, ParkEmote.Exclaim) : null);
        script.Then(lead, new Spark(ParkEffectKind.Mind), new Startle(90));
        script.Beat(1800, _ => (ParkPose.Charge, ParkEmote.None));
        script.Beat(1400, _ => (ParkPose.Nod, ParkEmote.Sparkle));
        foreach (var m in trio) script.Then(m, new Gain(ParkNeed.Social, 14), new Gain(ParkNeed.Fun, 8));
        script.Then(lead, new Journal($"{uxie.Resident.Name}, {mesprit.Resident.Name} and {azelf.Resident.Name} met by the water at dusk: knowledge, emotion " +
            "and willpower, together for once. For a moment everyone in the park felt something they could not put a name to.",
            trio.First(m => m != lead).Resident.Id, ParkSocialEventKind.Bond));
        var legend = ParkLegend.LakeSpirits;
        var fanfare = Fanfare(legend, $"{uxie.Resident.Name}, {mesprit.Resident.Name} and {azelf.Resident.Name} have met by the water!");
        Cast(lead, trio, 3, now, (member, _, troupe) =>
        [
            new Label("Drawn to the water", "Calm"), new GoTo(places[member], .8f), new Muster(troupe),
            .. member == lead ? new Step[] { fanfare, new Legendary(legend) } : [],
            new Label("Meeting the other two", "Calm"), .. script.For(member)
        ]);
        return true;
    }
}
